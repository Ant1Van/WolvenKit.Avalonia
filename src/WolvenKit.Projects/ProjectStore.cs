using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using WolvenKit.App.Models.ProjectManagement.Project;
using OriginalMetadata = WolvenKit.App.Services.ProjectManager.CP77Mod;

namespace WolvenKit.Projects;

/// <summary>Only explicit metadata saves and new-project scaffolding write files; open/enumeration never do.</summary>
public sealed class ProjectStore(IEnumerable<string> protectedRoots)
{
    private const int MaxMetadataBytes = 1024 * 1024;
    private readonly List<string> readOnlyRoots = protectedRoots.Select(Path.GetFullPath).ToList();
    private static readonly XmlSerializer Serializer = new(typeof(OriginalMetadata));
    private readonly SemaphoreSlim ioGate = new(1, 1);
    public ProjectSession? Current { get; private set; }

    public static ProjectStore CreateDefault() => CreateDefault(AppContext.BaseDirectory);

    public static ProjectStore CreateDefault(string applicationBaseDirectory)
    {
        var store = new ProjectStore([Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library/Application Support/Steam/steamapps/common/Cyberpunk 2077")]);

        for (var directory = new DirectoryInfo(applicationBaseDirectory); directory?.Parent is { } workspace; directory = workspace)
        {
            if (!File.Exists(Path.Combine(directory.FullName, "WolvenKit.Avalonia.slnx")))
                continue;

            store.ProtectDirectory(Path.Combine(workspace.FullName, "upstream"));
            store.ProtectDirectory(Path.Combine(workspace.FullName, "native-audit"));
            break;
        }

        return store;
    }

    public void ProtectDirectory(string path) => readOnlyRoots.Add(Path.GetFullPath(path));

    public void ProtectArchive(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        readOnlyRoots.Add(directory);
        for (var parent = new DirectoryInfo(directory); parent is not null; parent = parent.Parent)
            if (parent.Name.Equals("archive", StringComparison.OrdinalIgnoreCase) && parent.Parent is not null)
            { readOnlyRoots.Add(parent.Parent.FullName); break; }
    }

    public async Task<ProjectSession> CreateAsync(string file, ProjectMetadata metadata, CancellationToken token = default)
    {
        await ioGate.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested(); file = ValidateFile(file); Validate(metadata);
            if (File.Exists(file)) throw new IOException("The project already exists. Choose a new filename to create a project.");
            var root = Path.GetDirectoryName(file)!;
            if (Directory.Exists(Path.Combine(root, metadata.Name)))
                throw new InvalidDataException("A legacy directory with this project name already exists. Choose a separate folder for the new project.");
            foreach (var child in new[] { "archive", "raw", "resources" })
                ProjectPaths.RejectLinks(Path.Combine(root, "source", child));
            Directory.CreateDirectory(root);
            foreach (var child in new[] { "archive", "raw", "resources" })
                Directory.CreateDirectory(Path.Combine(root, "source", child));
            var bytes = Serialize(metadata, null);
            await WriteAtomicAsync(file, bytes, false, token);
            return Current = Read(file);
        }
        finally { ioGate.Release(); }
    }

    public async Task<ProjectSession> OpenAsync(string file, CancellationToken token = default)
    {
        await ioGate.WaitAsync(token);
        try { token.ThrowIfCancellationRequested(); var result = await Task.Run(() => Read(ValidateFile(file)), token); token.ThrowIfCancellationRequested(); return Current = result; }
        finally { ioGate.Release(); }
    }

    public async Task<ProjectSession> SaveAsync(ProjectSession project, ProjectMetadata metadata, CancellationToken token = default)
    {
        await ioGate.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested(); var file = ValidateFile(project.FilePath); Validate(metadata);
            if (!File.Exists(file)) throw new FileNotFoundException("The project file is missing.", file);
            if (Fingerprint(ReadBounded(file)) != project.Fingerprint) throw new IOException("Another process changed the metadata. Reopen the project before saving.");
            if (project.RootPath != Path.GetDirectoryName(file) && metadata.Name != project.Metadata.Name)
                throw new InvalidDataException("Renaming a legacy project requires a separate directory migration.");
            await WriteAtomicAsync(file, Serialize(metadata, project.OriginalXml), true, token);
            return Current = Read(file);
        }
        finally { ioGate.Release(); }
    }

    public ProjectDirectoryPage ListDirectory(ProjectSession project, string relative, int offset = 0, int limit = 100)
    {
        if (offset < 0 || limit is < 1 or > 200) throw new ArgumentOutOfRangeException(nameof(limit));
        var directory = ProjectPaths.ResolveRelative(project.RootPath, relative);
        if (!Directory.Exists(directory)) return new([], 0, offset);
        var children = new DirectoryInfo(directory).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint })
            .Take(10001).ToArray();
        if (children.Length > 10000) throw new InvalidDataException("The directory contains more than 10,000 items. Listing stopped.");
        var page = children.OrderByDescending(p => p is DirectoryInfo).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Skip(offset).Take(limit).Select(p => new ProjectEntry(p.Name, Path.GetRelativePath(project.RootPath, p.FullName).Replace('\\', '/'), p is DirectoryInfo, p is FileInfo f ? f.Length : 0)).ToArray();
        return new(page, children.Length, offset);
    }

    public void Close() => Current = null;

    private string ValidateFile(string file)
    {
        file = Path.GetFullPath(file); ProjectPaths.RejectLinks(file);
        if (!Path.GetExtension(file).Equals(".cpmodproj", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Select a .cpmodproj file.");
        if (readOnlyRoots.Any(root => ProjectPaths.IsWithin(file, root))) throw new UnauthorizedAccessException("Keep projects outside the game installation, archive directories, and protected source directories.");
        return file;
    }

    private ProjectSession Read(string file)
    {
        var bytes = ReadBounded(file);
        try
        {
            using var memory = new MemoryStream(bytes);
            using var reader = XmlReader.Create(memory, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxMetadataBytes });
            var xml = XDocument.Load(reader);
            using var xmlReader = xml.CreateReader(); var dto = Serializer.Deserialize(xmlReader) as OriginalMetadata ?? throw new InvalidDataException("The project format is invalid.");
            if (string.IsNullOrWhiteSpace(dto.Name)) throw new InvalidDataException("The project is missing its Name field.");
            var metadata = new ProjectMetadata(dto.Name, dto.ModName ?? dto.Name, dto.Author, dto.Email, dto.Description, dto.Version, dto.ModIoId, dto.ModIoLogo,
                dto.OpenProjectFiles?.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray() ?? []);
            Validate(metadata);
            var folder = Path.GetDirectoryName(file)!; var legacy = Path.Combine(folder, dto.Name);
            var root = Directory.Exists(legacy) ? legacy : folder; ProjectPaths.RejectLinks(root);
            if (readOnlyRoots.Any(protectedRoot => ProjectPaths.IsWithin(root, protectedRoot)))
                throw new UnauthorizedAccessException("The project root points inside a protected game or source directory.");
            var source = Directory.Exists(Path.Combine(root, "files")) ? Path.Combine(root, "files") : Path.Combine(root, "source");
            ProjectPaths.RejectLinks(source);
            return new(file, root, source, metadata, Fingerprint(bytes), Directory.Exists(source) ? [] : ["The source directory is missing. Opening the project leaves it unchanged."]) { OriginalXml = xml };
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException) { throw new InvalidDataException("Could not read the project metadata XML.", ex); }
    }

    private static byte[] ReadBounded(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxMetadataBytes) throw new InvalidDataException("Project metadata exceeds 1 MiB.");
        var bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes); return bytes;
    }

    private static void Validate(ProjectMetadata metadata)
    {
        ProjectPaths.ValidateName(metadata.Name); ProjectPaths.ValidateName(metadata.ModName);
        foreach (var path in metadata.OpenFiles ?? [])
            if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.StartsWith('\\') || path.Replace('\\', '/').Split('/').Any(p => p is "." or ".." || p.Contains(':')))
                throw new InvalidDataException("OpenProjectFiles can contain only paths relative to the project.");
    }

    private static byte[] Serialize(ProjectMetadata metadata, XDocument? previous)
    {
        var state = new Cp77Project("", metadata.Name, metadata.ModName)
        {
            Author = metadata.Author,
            Email = metadata.Email,
            Description = metadata.Description,
            Version = metadata.Version,
            ModIoId = metadata.ModIoId,
            ModIoLogo = metadata.ModIoLogo
        };
        var index = 0; foreach (var file in metadata.OpenFiles ?? []) state.OpenProjectFiles[DateTime.UnixEpoch.AddTicks(index++)] = file;
        using var stream = new MemoryStream(); Serializer.Serialize(stream, new OriginalMetadata(state)); stream.Position = 0;
        var xml = XDocument.Load(stream);
        if (previous?.Root is { } old)
        {
            var names = typeof(OriginalMetadata).GetProperties().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var element in old.Elements().Where(e => e.Name.NamespaceName != "" || !names.Contains(e.Name.LocalName))) xml.Root!.Add(new XElement(element));
            foreach (var attribute in old.Attributes().Where(a => !a.IsNamespaceDeclaration && xml.Root!.Attribute(a.Name) is null)) xml.Root!.SetAttributeValue(attribute.Name, attribute.Value);
        }
        using var output = new MemoryStream(); xml.Save(output); if (output.Length > MaxMetadataBytes) throw new InvalidDataException("Project metadata exceeds 1 MiB."); return output.ToArray();
    }

    private static async Task WriteAtomicAsync(string file, byte[] bytes, bool overwrite, CancellationToken token)
    {
        var temp = Path.Combine(Path.GetDirectoryName(file)!, ".wk-" + Guid.NewGuid() + ".tmp");
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { await stream.WriteAsync(bytes, token); await stream.FlushAsync(token); stream.Flush(true); }
            token.ThrowIfCancellationRequested(); File.Move(temp, file, overwrite);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static string Fingerprint(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
