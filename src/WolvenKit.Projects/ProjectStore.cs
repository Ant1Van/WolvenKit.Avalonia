using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.Services;
using WolvenKit.Common;
using OriginalMetadata = WolvenKit.App.Services.ProjectManager.CP77Mod;

namespace WolvenKit.Projects;

/// <summary>Provides project file operations and the Explorer's filesystem view.</summary>
public sealed class ProjectStore(IEnumerable<string> protectedRoots, IProjectManager? projectManager = null,
    IArchiveManager? archiveManager = null)
{
    internal const int MaxMetadataBytes = 1024 * 1024;
    private readonly List<string> readOnlyRoots = protectedRoots.Select(Path.GetFullPath).ToList();
    private static readonly XmlSerializer Serializer = new(typeof(OriginalMetadata));
    private readonly SemaphoreSlim ioGate = new(1, 1);
    public ProjectSession? Current { get; private set; }

    public static ProjectStore CreateDefault() => CreateDefault(AppContext.BaseDirectory);

    public static ProjectStore CreateDefault(string applicationBaseDirectory, IProjectManager? projectManager = null,
        IArchiveManager? archiveManager = null)
    {
        var store = new ProjectStore([Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library/Application Support/Steam/steamapps/common/Cyberpunk 2077")], projectManager, archiveManager);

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

    public void ProtectDirectory(string path)
    {
        lock (readOnlyRoots)
            readOnlyRoots.Add(Path.GetFullPath(path));
    }

    public void ProtectArchive(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        lock (readOnlyRoots)
        {
            readOnlyRoots.Add(directory);
            for (var parent = new DirectoryInfo(directory); parent is not null; parent = parent.Parent)
                if (parent.Name.Equals("archive", StringComparison.OrdinalIgnoreCase) && parent.Parent is not null)
                { readOnlyRoots.Add(parent.Parent.FullName); break; }
        }
    }

    private static readonly string[] SourceFolders = ["archive", "raw", "resources"];
    private static readonly byte[] InitialTreeState = System.Text.Encoding.UTF8.GetBytes("{}" + Environment.NewLine);

    public static string PreviewNewProjectPath(string parent, string name)
    {
        name = name.Trim();
        ProjectPaths.ValidateName(name);
        if (!Path.IsPathFullyQualified(parent))
            throw new InvalidDataException("Select an absolute parent directory.");
        parent = Path.GetFullPath(parent);
        ProjectPaths.RejectLinks(parent);
        if (!Directory.Exists(parent))
            throw new DirectoryNotFoundException("Select an existing parent directory.");
        return Path.Combine(parent, name, name + ".cpmodproj");
    }

    public Task<ProjectSession> CreateNewAsync(string parent, ProjectMetadata metadata, CancellationToken token = default) =>
        CreateNewAsync(parent, metadata, token, beforePublish: null);

    internal async Task<ProjectSession> CreateNewAsync(string parent, ProjectMetadata metadata, CancellationToken token,
        Action? beforePublish)
    {
        await ioGate.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested();
            metadata = metadata with { Name = metadata.Name.Trim(), ModName = metadata.ModName.Trim() };
            Validate(metadata);
            var file = PreviewNewProjectPath(parent, metadata.Name);
            var root = Path.GetDirectoryName(file)!;
            ValidateWorkspacePath(root, protectsDescendants: true);
            var bytes = Serialize(metadata, null);
            var fileName = Path.GetFileName(file);
            using var fileSystem = ProjectFileSystem.Open(Path.GetDirectoryName(root)!, 0);
            ValidateWorkspacePath(Path.Combine(fileSystem.RootPath, metadata.Name), protectsDescendants: true);

            var created = await Task.Run(() => fileSystem.PublishProject(metadata.Name, (candidate, path) =>
            {
                ProjectFileSystem.WriteProjectFile(candidate, fileName, bytes);
                using var source = ProjectFileSystem.CreateProjectDirectory(candidate, "source");
                foreach (var folder in SourceFolders)
                {
                    token.ThrowIfCancellationRequested();
                    using var child = ProjectFileSystem.CreateProjectDirectory(source, folder);
                }
                using var state = ProjectFileSystem.CreateProjectDirectory(candidate, ".projectFiles");
                ProjectFileSystem.WriteProjectFile(state, "fileTreeState.json", InitialTreeState);
                VerifyScaffold(Read(Path.Combine(path, fileName)), path, fileName, bytes);
            }, published =>
            {
                var publishedFile = ValidateFile(Path.Combine(published, fileName));
                return VerifyScaffold(Read(publishedFile), published, fileName, bytes);
            }, token, beforePublish), token);
            return Current = projectManager is null ? created : await OpenWithProjectManagerAsync(created.FilePath);
        }
        finally { ioGate.Release(); }
    }

    private static ProjectSession VerifyScaffold(ProjectSession session, string root, string fileName, byte[] bytes)
    {
        var source = Path.Combine(root, "source");
        var state = Path.Combine(root, ".projectFiles");
        if (session.FilePath != Path.Combine(root, fileName) || session.RootPath != root ||
            session.SourcePath != source || session.Fingerprint != Fingerprint(bytes) ||
            !HasExactEntries(root, [".projectFiles", fileName, "source"]) ||
            !HasExactEntries(source, SourceFolders) ||
            SourceFolders.Any(folder => !HasExactEntries(Path.Combine(source, folder), [])) ||
            !HasExactEntries(state, ["fileTreeState.json"]) ||
            !ReadBounded(Path.Combine(state, "fileTreeState.json")).AsSpan().SequenceEqual(InitialTreeState))
            throw new IOException("The new project does not match its expected XML or file structure.");
        return session;
    }

    private static bool HasExactEntries(string folder, string[] names)
    {
        ProjectPaths.RejectLinks(folder);
        var entries = new DirectoryInfo(folder).EnumerateFileSystemInfos().Take(names.Length + 1).ToArray();
        return entries.All(entry => (entry.Attributes & FileAttributes.ReparsePoint) == 0) &&
            entries.Select(entry => entry.Name).Order(StringComparer.Ordinal).SequenceEqual(names.Order(StringComparer.Ordinal));
    }

    public async Task<ProjectSession> OpenAsync(string file, CancellationToken token = default)
    {
        await ioGate.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested();
            file = ValidateFile(file);
            if (projectManager is not null)
                return Current = await OpenWithProjectManagerAsync(file);

            var result = await Task.Run(() => Read(file), token);
            token.ThrowIfCancellationRequested();
            return Current = result;
        }
        finally { ioGate.Release(); }
    }

    private async Task<ProjectSession> OpenWithProjectManagerAsync(string file)
    {
        var previous = projectManager!.ActiveProject;
        var opened = await projectManager.LoadAsync(file);
        if (opened is null || ReferenceEquals(opened, previous) || opened.Location != file)
            throw new InvalidDataException("The project could not be opened.");

        return ReadProjectView(opened);
    }

    private static ProjectSession ReadProjectView(Cp77Project project)
    {
        var metadata = new ProjectMetadata(project.Name, project.ModName, project.Author, project.Email,
            project.Description, project.Version, project.ModIoId, project.ModIoLogo,
            project.OpenProjectFiles.OrderBy(entry => entry.Key).Select(entry => entry.Value).ToArray());
        using var stream = new FileStream(project.Location, FileMode.Open, FileAccess.Read, FileShare.Read);
        return new(project.Location, project.ProjectDirectory, project.FileDirectory, metadata,
            Fingerprint(ReadBounded(stream)), [])
        {
            WindowsIdentity = OperatingSystem.IsWindows()
                ? WindowsProjectFileAccess.TryReadIdentity(stream.SafeFileHandle)
                : null
        };
    }

    public Task<ProjectSession> SaveAsync(ProjectSession project, ProjectMetadata metadata, CancellationToken token = default) =>
        SaveCoreAsync(project, metadata, null, token);

    // Diagnostic hooks inject faults into the same writer exercised by SaveAsync.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal Task<ProjectSession> SaveWindowsDiagnosticAsync(ProjectSession project, ProjectMetadata metadata,
        Action<string>? beforeWrite = null, CancellationToken token = default, Action? afterFirstWrite = null) =>
        SaveCoreAsync(project, metadata, new WindowsProjectFileSave(beforeWrite, afterFirstWrite), token);

    private async Task<ProjectSession> SaveCoreAsync(ProjectSession project, ProjectMetadata metadata,
        WindowsProjectFileSave? diagnosticWriter, CancellationToken token)
    {
        await ioGate.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested(); var file = ValidateFile(project.FilePath); Validate(metadata);
            if (projectManager is not null && diagnosticWriter is null)
            {
                var active = projectManager.ActiveProject;
                if (active is null || active.Location != file || !ReferenceEquals(Current, project))
                    throw new InvalidOperationException("The project changed. Open Project Settings again.");

                active.Name = metadata.Name;
                active.ModName = metadata.ModName;
                active.Author = metadata.Author;
                active.Email = metadata.Email;
                active.Description = metadata.Description;
                active.Version = metadata.Version;
                active.ModIoId = metadata.ModIoId;
                active.ModIoLogo = metadata.ModIoLogo;
                if (!await projectManager.SaveAsync())
                    throw new IOException("The project could not be saved.");

                return Current = ReadProjectView(active);
            }
            if (!File.Exists(file)) throw new FileNotFoundException("The project file is missing.", file);
            if (!OperatingSystem.IsWindows() && Fingerprint(ReadBounded(file)) != project.Fingerprint) throw new IOException("Another process changed the metadata. Reopen the project before saving.");
            if (project.RootPath != Path.GetDirectoryName(file) && metadata.Name != project.Metadata.Name)
                throw new InvalidDataException("Renaming a legacy project requires a separate directory migration.");
            var bytes = Serialize(metadata, project.OriginalXml, project.Metadata.OpenFiles);
            if (OperatingSystem.IsWindows())
            {
                // Run the same parser and project validation before touching the current XML.
                var prepared = Read(file, bytes) with { WindowsIdentity = project.WindowsIdentity };
                var writer = diagnosticWriter ?? new WindowsProjectFileSave(null, null);
                writer.Save(file, project.WindowsIdentity, project.Fingerprint, bytes, token);
                return Current = prepared;
            }
            await WriteAtomicAsync(file, bytes, true, token);
            return Current = Read(file);
        }
        finally { ioGate.Release(); }
    }

    public ProjectDirectoryPage ListDirectory(ProjectSession project, string relative, int offset = 0, int limit = 100,
        Func<string, bool, bool>? visible = null, string? revealName = null)
    {
        if (offset < 0 || limit is < 1 or > 200) throw new ArgumentOutOfRangeException(nameof(limit));
        var directory = ProjectPaths.ResolveRelative(project.RootPath, relative);
        if (!Directory.Exists(directory)) return new([], 0, offset);
        var children = new DirectoryInfo(directory).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint })
            .Take(10001).ToArray();
        if (children.Length > 10000) throw new InvalidDataException("The directory contains more than 10,000 items. Listing stopped.");
        if (visible is not null) children = children.Where(entry => visible(entry.Name, entry is DirectoryInfo)).ToArray();
        var sorted = children.OrderByDescending(p => p is DirectoryInfo).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Name, StringComparer.Ordinal).ToArray();
        if (revealName is not null)
        {
            var index = Array.FindIndex(sorted, entry => entry.Name == revealName);
            if (index < 0) return new([], sorted.Length, offset);
            offset = index / limit * limit;
        }
        var page = sorted.Skip(offset).Take(limit).Select(p => new ProjectEntry(p.Name, Path.GetRelativePath(project.RootPath, p.FullName).Replace('\\', '/'), p is DirectoryInfo, p is FileInfo f ? f.Length : 0)).ToArray();
        return new(page, children.Length, offset);
    }

    public ProjectFileOperations OpenFileOperations()
    {
        var project = Current ?? throw new InvalidOperationException("Open a project before planning workspace changes.");
        return new ProjectFileOperations(project, () => ReferenceEquals(Current, project), ValidateWorkspacePath);
    }

    public ProjectWorkspaceStateStore OpenWorkspaceState(ProjectSession project)
    {
        if (!ReferenceEquals(Current, project)) throw new InvalidOperationException("The project session changed.");
        return new ProjectWorkspaceStateStore(project, ValidateWorkspacePath);
    }

    public ProjectLegacyMigration OpenLegacyMigration()
    {
        var project = Current ?? throw new InvalidOperationException("Open a project before previewing migration.");
        ValidateWorkspacePath(project.RootPath, false);
        return new ProjectLegacyMigration(project, () => ReferenceEquals(Current, project), ValidateWorkspacePath);
    }

    private void ValidateWorkspacePath(string path, bool protectsDescendants)
    {
        lock (readOnlyRoots)
        {
            if (readOnlyRoots.Any(root => ProjectPaths.IsWithin(path, root) ||
                (protectsDescendants && ProjectPaths.IsWithin(root, path))))
                throw new UnauthorizedAccessException("The workspace operation would touch a protected game or source directory.");
        }
    }

    public void Close()
    {
        if (projectManager is not null)
            projectManager.ActiveProject = null;
        if (archiveManager is not null)
            archiveManager.ProjectArchive = null;
        Current = null;
    }

    private string ValidateFile(string file)
    {
        file = Path.GetFullPath(file); ProjectPaths.RejectLinks(file);
        if (!Path.GetExtension(file).Equals(".cpmodproj", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Select a .cpmodproj file.");
        if (readOnlyRoots.Any(root => ProjectPaths.IsWithin(file, root))) throw new UnauthorizedAccessException("Keep projects outside the game installation, archive directories, and protected source directories.");
        return file;
    }

    private ProjectSession Read(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        var bytes = ReadBounded(stream);
        return Read(file, bytes) with
        {
            WindowsIdentity = OperatingSystem.IsWindows() ? WindowsProjectFileAccess.TryReadIdentity(stream.SafeFileHandle) : null
        };
    }

    private ProjectSession Read(string file, byte[] bytes)
    {
        try
        {
            using var memory = new MemoryStream(bytes);
            using var reader = XmlReader.Create(memory, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxMetadataBytes });
            var xml = XDocument.Load(reader);
            using var xmlReader = xml.CreateReader(); var dto = Serializer.Deserialize(xmlReader) as OriginalMetadata ?? throw new InvalidDataException("The project format is invalid.");
            if (string.IsNullOrWhiteSpace(dto.Name)) throw new InvalidDataException("The project is missing its Name field.");
            var metadata = new ProjectMetadata(dto.Name, dto.ModName ?? dto.Name, dto.Author, dto.Email, dto.Description, dto.Version, dto.ModIoId, dto.ModIoLogo,
                dto.OpenProjectFiles?.Where(path => path is not null).ToArray() ?? []);
            Validate(metadata);
            var (root, source) = ProjectLegacyLayout.ResolveRoots(file, dto.Name);
            if (readOnlyRoots.Any(protectedRoot => ProjectPaths.IsWithin(root, protectedRoot)))
                throw new UnauthorizedAccessException("The project root points inside a protected game or source directory.");
            var warnings = new List<string>();
            if (!Directory.Exists(source))
                warnings.Add("The source directory is missing. Opening the project leaves it unchanged.");
            if (metadata.OpenFiles!.Any(path => !IsRelativeDocumentPath(path)))
                warnings.Add("This project contains unsupported document history paths. The entries are preserved without opening them.");
            return new(file, root, source, metadata, Fingerprint(bytes), warnings) { OriginalXml = xml };
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException) { throw new InvalidDataException("Could not read the project metadata XML.", ex); }
    }

    private static byte[] ReadBounded(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ReadBounded(stream);
    }

    private static byte[] ReadBounded(FileStream stream)
    {
        if (stream.Length > MaxMetadataBytes) throw new InvalidDataException("Project metadata exceeds 1 MiB.");
        var bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes); return bytes;
    }

    private static void Validate(ProjectMetadata metadata)
    {
        ProjectPaths.ValidateName(metadata.Name);
        if (string.IsNullOrWhiteSpace(metadata.ModName))
            throw new InvalidDataException("Enter a mod name.");
    }

    // OpenProjectFiles are inert metadata. Any future document opener must validate
    // containment again when ultimately resolving a supported local document.
    private static bool IsRelativeDocumentPath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && !Path.IsPathRooted(path) && !path.StartsWith('\\') &&
        path.IndexOf('\0') < 0 && !path.Replace('\\', '/').Split('/').Any(p => p is "." or ".." || p.Contains(':'));

    private static byte[] Serialize(ProjectMetadata metadata, XDocument? previous,
        IReadOnlyList<string>? previousHistory = null)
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
            var history = old.Elements(nameof(OriginalMetadata.OpenProjectFiles)).ToArray();
            var newHistory = xml.Root!.Elements(nameof(OriginalMetadata.OpenProjectFiles));
            // Preserve duplicate, nil and annotated upstream entries on metadata-only edits.
            if (previousHistory is not null && previousHistory.SequenceEqual(metadata.OpenFiles ?? []))
            {
                newHistory.Remove();
                xml.Root.Add(history.Select(item => new XElement(item)));
            }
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
