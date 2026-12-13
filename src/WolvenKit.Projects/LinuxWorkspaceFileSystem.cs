using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace WolvenKit.Projects;

/// <summary>Standard .NET filesystem backend for Linux (x64 and arm64), matching upstream WolvenKit file operations.</summary>
internal sealed class LinuxWorkspaceFileSystem : IDisposable
{
    private const int RegularFile = 0x8000;
    private const int DirectoryKind = 0x4000;
    private static readonly ConditionalWeakTable<SafeFileHandle, string> HandlePaths = new();

    internal string RootPath { get; }
    internal SafeFileHandle Handle { get; }

    private LinuxWorkspaceFileSystem(string rootPath)
    {
        RootPath = rootPath;
        Handle = CreateHandle(rootPath);
    }

    internal static LinuxWorkspaceFileSystem Open(string root)
    {
        var rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (rootPath == Path.GetPathRoot(rootPath))
            throw new UnauthorizedAccessException("A filesystem root cannot be used as a writable project.");
        if (!Directory.Exists(rootPath))
            throw new DirectoryNotFoundException($"Project root '{rootPath}' does not exist.");
        return new LinuxWorkspaceFileSystem(rootPath);
    }

    internal void ValidateRoot()
    {
        if (!Directory.Exists(RootPath))
            throw new WorkspaceConflictException("The project root is no longer available. Reopen the project.");
    }

    internal void CreateEmpty(string relative, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ValidateRoot();
        var fullPath = ResolveInside(relative);
        if (File.Exists(fullPath) || Directory.Exists(fullPath))
            throw new WorkspaceConflictException($"'{relative}' already exists.");
        using var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Flush(flushToDisk: true);
    }

    internal ProjectFileSystem.WorkspaceEntry CreateDirectory(string relative, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ValidateRoot();
        var fullPath = ResolveInside(relative);
        if (File.Exists(fullPath) || Directory.Exists(fullPath))
            throw new WorkspaceConflictException($"'{relative}' already exists.");
        Directory.CreateDirectory(fullPath);
        return Inspect(relative) ?? throw new IOException($"Could not inspect created directory '{relative}'.");
    }

    internal T PublishProject<T>(string name, Action<SafeFileHandle, string> prepare, Func<string, T> reopen,
        CancellationToken token, Action? beforePublish)
    {
        if (name.Contains('/'))
            throw new InvalidDataException("Use a single project directory name.");
        ValidateRoot();
        var destination = Path.Combine(RootPath, name);
        if (File.Exists(destination) || Directory.Exists(destination))
            throw new WorkspaceConflictException($"A file, directory or link already occupies '{destination}'.");

        token.ThrowIfCancellationRequested();
        var stagingPath = Path.Combine(RootPath, $".wk-new-{Guid.NewGuid():N}");
        var candidatePath = Path.Combine(stagingPath, "candidate");
        var stage = "creating staging";
        try
        {
            Directory.CreateDirectory(candidatePath);
            using var candidateHandle = CreateHandle(candidatePath);
            stage = "preparing the project";
            prepare(candidateHandle, candidatePath);
            beforePublish?.Invoke();

            stage = "publishing the project";
            token.ThrowIfCancellationRequested();
            Directory.Move(candidatePath, destination);

            stage = "reopening the published project";
            var result = reopen(destination);

            stage = "removing empty staging";
            Directory.Delete(stagingPath, recursive: false);
            return result;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            PlatformNotSupportedException or OperationCanceledException or InvalidDataException)
        {
            var recovery = new List<string>();
            if (Directory.Exists(candidatePath)) recovery.Add(candidatePath);
            if (Directory.Exists(stagingPath)) recovery.Add(stagingPath);
            throw new NewProjectCreationException(stage, recovery, error);
        }
    }

    internal static SafeFileHandle CreateProjectDirectory(SafeFileHandle parent, string name)
    {
        var parentPath = GetHandlePath(parent);
        var target = Path.Combine(parentPath, name);
        Directory.CreateDirectory(target);
        return CreateHandle(target);
    }

    internal static void WriteProjectFile(SafeFileHandle directory, string name, byte[] bytes)
    {
        var dirPath = GetHandlePath(directory);
        var target = Path.Combine(dirPath, name);
        using var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    internal bool NamesAreCaseSensitive() => true;

    internal ProjectFileSystem.WorkspaceEntry? Inspect(string relative)
    {
        ValidateRoot();
        var fullPath = relative.Length == 0 ? RootPath : ResolveInside(relative);
        if (Directory.Exists(fullPath))
            return new ProjectFileSystem.WorkspaceEntry(0, HashPath(fullPath), IsDirectory: true);
        if (File.Exists(fullPath))
            return new ProjectFileSystem.WorkspaceEntry(0, HashPath(fullPath), IsDirectory: false);
        return null;
    }

    internal ProjectFileSystem.Snapshot Capture(string path, CancellationToken token, bool external)
    {
        token.ThrowIfCancellationRequested();
        ValidateRoot();
        var fullPath = external ? Path.GetFullPath(path) : ResolveInside(path);
        if (Directory.Exists(fullPath))
        {
            var info = new DirectoryInfo(fullPath);
            var ticks = info.LastWriteTimeUtc.Ticks;
            return new ProjectFileSystem.Snapshot(0, HashPath(fullPath), DirectoryKind, 0, ticks, 0, ticks, 0, null);
        }
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Workspace entry '{path}' was not found.", fullPath);

        var fileInfo = new FileInfo(fullPath);
        string hash;
        using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            hash = Convert.ToHexString(SHA256.HashData(stream));
        }
        var mtime = fileInfo.LastWriteTimeUtc.Ticks;
        return new ProjectFileSystem.Snapshot(0, HashPath(fullPath), RegularFile, fileInfo.Length, mtime, 0, mtime, 0, hash);
    }

    internal string Trash(string source, ProjectFileSystem.Snapshot expected, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ValidateRoot();
        var fullPath = ResolveInside(source);
        var actual = Capture(source, token, external: false);
        if (actual != expected)
            throw new WorkspaceConflictException("The source changed. Preview moving it to Trash again.");

        var trashRoot = ResolveLinuxTrashRoot();
        var filesDir = Path.Combine(trashRoot, "files");
        var infoDir = Path.Combine(trashRoot, "info");
        Directory.CreateDirectory(filesDir);
        Directory.CreateDirectory(infoDir);

        var basename = Path.GetFileName(fullPath);
        var name = basename;
        var destination = Path.Combine(filesDir, name);
        if (File.Exists(destination) || Directory.Exists(destination))
        {
            name = $"wk-{Guid.NewGuid():N}-{basename}";
            destination = Path.Combine(filesDir, name);
        }

        var trashInfoPath = Path.Combine(infoDir, name + ".trashinfo");
        var deletionDate = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
        File.WriteAllText(trashInfoPath, $"[Trash Info]\nPath={Uri.EscapeDataString(fullPath).Replace("%2F", "/")}\nDeletionDate={deletionDate}\n");

        if (Directory.Exists(fullPath))
            Directory.Move(fullPath, destination);
        else
            File.Move(fullPath, destination);

        return destination;
    }

    internal void Rename(string source, string destination, ProjectFileSystem.Snapshot expected, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ValidateRoot();
        var actual = Capture(source, token, external: false);
        if (actual != expected)
            throw new WorkspaceConflictException("The source changed. Review the operation again.");

        var sourceFull = ResolveInside(source);
        var destFull = ResolveInside(destination);
        if ((File.Exists(destFull) || Directory.Exists(destFull)) && !string.Equals(sourceFull, destFull, StringComparison.Ordinal))
            throw new WorkspaceConflictException($"'{destination}' already exists.");

        if (Directory.Exists(sourceFull))
            Directory.Move(sourceFull, destFull);
        else
            File.Move(sourceFull, destFull);
    }

    internal void Copy(string source, string destination, ProjectFileSystem.Snapshot expected, CancellationToken token, bool external)
    {
        token.ThrowIfCancellationRequested();
        ValidateRoot();
        var actual = Capture(source, token, external);
        if (actual != expected)
            throw new WorkspaceConflictException("The source changed. Review the copy again.");

        var sourceFull = external ? Path.GetFullPath(source) : ResolveInside(source);
        var destFull = ResolveInside(destination);
        if (File.Exists(destFull) || Directory.Exists(destFull))
            throw new WorkspaceConflictException($"'{destination}' already exists.");

        if (Directory.Exists(sourceFull))
            CopyDirectoryRecursive(sourceFull, destFull, token);
        else
            File.Copy(sourceFull, destFull, overwrite: false);
    }

    internal byte[]? ReadWorkspaceSidecar(string relative)
    {
        ValidateRoot();
        var fullPath = ResolveInside(relative);
        if (!File.Exists(fullPath))
            return null;
        var bytes = File.ReadAllBytes(fullPath);
        if (bytes.Length > ProjectWorkspaceStateStore.MaxBytes)
            throw new IOException("Workspace state exceeds its storage limit.");
        return bytes;
    }

    internal void SaveWorkspaceSidecar(string name, byte[]? expected, byte[] bytes)
    {
        if (name is not (ProjectWorkspaceStateStore.ExpansionName or ProjectWorkspaceStateStore.SelectionName))
            throw new UnauthorizedAccessException("Unknown project workspace sidecar.");
        ValidateRoot();
        var dir = Path.Combine(RootPath, ProjectWorkspaceStateStore.DirectoryName);
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, name);
        if (expected is not null && File.Exists(target) && !File.ReadAllBytes(target).AsSpan().SequenceEqual(expected))
            throw new WorkspaceConflictException("Workspace state changed on disk. Reopen the project before saving.");
        var temp = Path.Combine(dir, $".wk-state-{Guid.NewGuid():N}.tmp");
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, target, overwrite: true);
    }

    public void Dispose() => Handle.Dispose();

    private string ResolveInside(string relative)
    {
        var combined = Path.GetFullPath(Path.Combine(RootPath, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!ProjectPaths.IsWithin(combined, RootPath))
            throw new UnauthorizedAccessException("Path escapes the open project root.");
        return combined;
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir, CancellationToken token)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            token.ThrowIfCancellationRequested();
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: false);
        }
        foreach (var subDir in Directory.EnumerateDirectories(sourceDir))
        {
            token.ThrowIfCancellationRequested();
            CopyDirectoryRecursive(subDir, Path.Combine(destDir, Path.GetFileName(subDir)), token);
        }
    }

    private static string ResolveLinuxTrashRoot()
    {
        var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var baseDir = !string.IsNullOrWhiteSpace(xdgData)
            ? xdgData
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(baseDir, "Trash");
    }

    private static SafeFileHandle CreateHandle(string path)
    {
        var handle = new SafeFileHandle(new nint(1), ownsHandle: false);
        HandlePaths.Add(handle, path);
        return handle;
    }

    private static string GetHandlePath(SafeFileHandle handle) =>
        HandlePaths.TryGetValue(handle, out var path)
            ? path
            : throw new InvalidOperationException("Invalid Linux workspace handle.");

    private static ulong HashPath(string path)
    {
        var hash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path));
        return BitConverter.ToUInt64(hash, 0);
    }
}
