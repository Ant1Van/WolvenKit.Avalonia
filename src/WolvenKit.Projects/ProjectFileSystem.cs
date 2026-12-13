using System.Buffers;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WolvenKit.Projects;

internal sealed class WorkspaceConflictException(string message, Exception? cause = null) : IOException(message, cause);

internal sealed class WorkspaceMutationException(string source, string destination, Exception cause)
    : IOException($"The workspace changed after publishing '{source}' to '{destination}'. Rescan before making further changes.", cause)
{
    internal string SourcePath { get; } = source;
    internal string DestinationPath { get; } = destination;
}

internal sealed class WorkspaceScratchException(string? recoveryPath, Exception cause)
    : IOException(recoveryPath is null
        ? "The temporary workspace changed. Rescan before making further changes."
        : $"The temporary workspace could not be cleaned. Inspect the verified staging directory '{recoveryPath}'.", cause)
{
    internal string? RecoveryPath { get; } = recoveryPath;
}

/// <summary>A retained local project root for workspace mutations. This is separate from the CP77Mod writer.</summary>
internal sealed partial class ProjectFileSystem : IDisposable
{
    private const int ReadOnly = 0;
    private const int WriteOnly = 1;
    private const int NonBlocking = 4;
    private const uint ExclusiveRename = 0x34;
    private const uint ConstrainedClone = 0x1a; // NOOWNERCOPY | NOFOLLOW_ANY | RESOLVE_BENEATH
    private const int CreateExclusive = 0x0a00;
    private const int DirectoryOnly = 0x00100000;
    private const int SearchDirectory = 0x40000000 | DirectoryOnly;
    private const int CloseOnExec = 0x01000000;
    private const int NoFollowAny = 0x20000000;
    private const int ResolveBeneath = 0x1000;
    private const int FromWorkingDirectory = -2;
    private const int FileType = 0xf000;
    private const int RegularFile = 0x8000;
    private const int Directory = 0x4000;

    private readonly SafeFileHandle rootHandle;
    private readonly EntryIdentity rootIdentity;
    private bool invalidated;
    private readonly WindowsWorkspaceFileSystem? windows;
    private readonly LinuxWorkspaceFileSystem? linux;

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private ProjectFileSystem(WindowsWorkspaceFileSystem backend, long generation)
        : this(backend.RootPath, generation, backend.Handle, default)
    {
        windows = backend;
    }

    private ProjectFileSystem(LinuxWorkspaceFileSystem backend, long generation)
        : this(backend.RootPath, generation, backend.Handle, default)
    {
        linux = backend;
    }

    private ProjectFileSystem(string rootPath, long generation, SafeFileHandle handle, EntryIdentity identity)
    {
        RootPath = rootPath;
        Generation = generation;
        rootHandle = handle;
        rootIdentity = identity;
    }

    internal string RootPath { get; }
    internal long Generation { get; }

    internal static ProjectFileSystem Open(string root, long generation)
    {
        if (OperatingSystem.IsWindows()) return new ProjectFileSystem(WindowsWorkspaceFileSystem.Open(root), generation);
        if (OperatingSystem.IsLinux()) return new ProjectFileSystem(LinuxWorkspaceFileSystem.Open(root), generation);
        if (!OperatingSystem.IsMacOSVersionAtLeast(27) || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
            throw new PlatformNotSupportedException("Workspace mutations require a verified filesystem backend.");

        var rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (rootPath == Path.GetPathRoot(rootPath))
            throw new UnauthorizedAccessException("A filesystem root cannot be used as a writable project.");

        var handle = OpenAt(null, rootPath, ReadOnly | DirectoryOnly | NoFollowAny);
        try
        {
            if (GetFileSystem(handle) != "apfs")
                throw new PlatformNotSupportedException("Workspace mutations on this filesystem have not been verified.");
            var canonical = GetCanonicalPath(handle);
            var identity = ReadIdentity(handle).Identity;
            using var named = OpenAt(null, rootPath, ReadOnly | DirectoryOnly | NoFollowAny);
            if (ReadIdentity(named).Identity != identity)
                throw new WorkspaceConflictException("The project root moved while it was being opened.");
            var session = new ProjectFileSystem(canonical, generation, handle, identity);
            session.ValidateRoot();
            return session;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal void CreateEmpty(string path, WorkspaceEntry? expectedParent = null, CancellationToken token = default)
    {
        ValidateRelative(path);
        if (OperatingSystem.IsWindows())
        {
            windows!.Create(path, directory: false, expectedParent, token);
            return;
        }
        if (OperatingSystem.IsLinux())
        {
            linux!.CreateEmpty(path, token);
            return;
        }
        ValidateRoot();
        ValidateParentVolume(path);
        ValidateRoot();
        using var entry = OpenAt(rootHandle, path, WriteOnly | CreateExclusive | NoFollowAny | ResolveBeneath, 0x1a4);
        CheckPublishedIdentity(path, ReadIdentity(entry).Identity, "");
    }

    internal WorkspaceEntry CreateDirectory(string path, CancellationToken token, WorkspaceEntry? expectedParent = null)
    {
        ValidateRelative(path);
        if (OperatingSystem.IsWindows())
        {
            token.ThrowIfCancellationRequested();
            return windows!.Create(path, directory: true, expectedParent, token);
        }
        if (OperatingSystem.IsLinux())
            return linux!.CreateDirectory(path, token);
        ValidateRoot();
        ValidateParentVolume(path, requirePlainPermissions: true);
        token.ThrowIfCancellationRequested();
        using var scratch = new ScratchDirectory("wk-mkdir-");
        var stagePath = Path.Combine(scratch.Path, "candidate");
        var stage = scratch.Handle;
        if (ReadIdentity(stage).Device != rootIdentity.Device)
            throw new PlatformNotSupportedException("A directory staging location on the project APFS volume is required.");
        System.IO.Directory.CreateDirectory(stagePath);
        using var candidate = OpenAt(stage, "candidate", ReadOnly | DirectoryOnly | NoFollowAny | ResolveBeneath);
        scratch.Track(candidate, directory: true);
        var identity = ReadIdentity(candidate).Identity;
        token.ThrowIfCancellationRequested();
        ValidateRoot();
        ValidateParentVolume(path, requirePlainPermissions: true);
        if (RenameAt(stage, "candidate", rootHandle, path, ExclusiveRename) != 0)
            throw Error("Could not publish the new directory", path);
        scratch.ForgetCandidate();
        CheckPublishedIdentity(path, identity, "");
        return new WorkspaceEntry(identity.Device, identity.Inode, IsDirectory: true);
    }

    internal T PublishProject<T>(string name, Action<SafeFileHandle, string> prepare, Func<string, T> reopen,
        CancellationToken token, Action? beforePublish)
    {
        ValidateRelative(name);
        if (OperatingSystem.IsWindows()) return windows!.PublishProject(name, prepare, reopen, token, beforePublish);
        if (OperatingSystem.IsLinux()) return linux!.PublishProject(name, prepare, reopen, token, beforePublish);
        if (name.Contains('/')) throw new InvalidDataException("Use a single project directory name.");
        ValidateRoot();
        var destination = Path.Combine(RootPath, name);
        var named = new FileInfo(destination);
        if (named.Exists || System.IO.Directory.Exists(destination) || named.LinkTarget is not null)
            throw new WorkspaceConflictException($"A file, directory or link already occupies '{destination}'.");

        ValidateNewProjectParent();
        token.ThrowIfCancellationRequested();
        var stagingName = $".wk-new-{Guid.NewGuid():N}";
        var stagingPath = Path.Combine(RootPath, stagingName);
        const string candidateName = "candidate";
        SafeFileHandle? staging = null;
        SafeFileHandle? candidate = null;
        var stage = "creating private staging";
        try
        {
            if (MkdirAt(rootHandle, stagingName, 0x1c0) != 0) // 0700
                throw Error("Could not create private staging", stagingPath);
            staging = OpenEntry(stagingName);
            var stagingStat = ReadIdentity(staging);
            if (stagingStat.Device != rootIdentity.Device || stagingStat.Owner != EffectiveUserId() ||
                (stagingStat.Mode & 0xf1ff) != (Directory | 0x1c0))
                throw new IOException("The staging directory does not have the required private permissions.");
            RequirePlainPermissions(staging);
            if (MkdirAt(staging, candidateName, 0x1ed) != 0) // 0755, subject to umask
                throw Error("Could not create the project candidate", stagingPath);
            candidate = OpenAt(staging, candidateName, ReadOnly | DirectoryOnly | NoFollowAny | ResolveBeneath);
            RequirePlainPermissions(candidate);
            var identity = ReadIdentity(candidate).Identity;

            stage = "preparing the project";
            ValidateRoot();
            var candidatePath = Path.Combine(stagingPath, candidateName);
            if (VerifiedPath(candidate) != candidatePath)
                throw new WorkspaceConflictException("The staged project moved before preparation.");
            prepare(candidate, candidatePath);
            beforePublish?.Invoke();

            stage = "publishing the project";
            token.ThrowIfCancellationRequested();
            ValidateRoot();
            ValidateNewProjectParent();
            using (var current = OpenAt(staging, candidateName, ReadOnly | DirectoryOnly | NoFollowAny | ResolveBeneath))
                if (ReadIdentity(current).Identity != identity)
                    throw new WorkspaceConflictException("The staged project changed before publication.");
            if (RenameAt(staging, candidateName, rootHandle, name, ExclusiveRename) != 0)
                throw Error("Could not publish the new project", destination);

            stage = "reopening the published project";
            CheckPublishedIdentity(name, identity, candidatePath);
            var result = reopen(destination);
            CheckPublishedIdentity(name, identity, candidatePath);

            stage = "removing empty staging";
            ValidateRoot();
            using var namedStaging = OpenEntry(stagingName);
            if (ReadIdentity(namedStaging).Identity != stagingStat.Identity)
                throw new WorkspaceConflictException("The staging directory was replaced.");
            if (UnlinkAt(rootHandle, stagingName, 0x80) != 0)
                throw Error("Could not remove the empty staging directory", stagingPath);
            return result;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            PlatformNotSupportedException or OperationCanceledException or InvalidDataException)
        {
            var projectPath = VerifiedPath(candidate);
            var scratchPath = VerifiedPath(staging);
            var recovery = new List<string>();
            if (projectPath is not null) recovery.Add(projectPath);
            if (scratchPath is not null && (projectPath is null ||
                Path.GetDirectoryName(projectPath) != scratchPath))
                recovery.Add(scratchPath);
            throw new NewProjectCreationException(stage, recovery, error);
        }
        finally
        {
            candidate?.Dispose();
            staging?.Dispose();
        }
    }

    private void ValidateNewProjectParent()
    {
        if ((ReadIdentity(rootHandle).Mode & 0xe00) != 0)
            throw new PlatformNotSupportedException("New Project in a folder with special permission bits is unsupported.");
        const int extendedAcl = 0x100;
        const int noEntry = 2;
        var acl = GetAcl(rootHandle, extendedAcl);
        if (acl == 0)
        {
            if (Marshal.GetLastPInvokeError() != noEntry)
                throw Error("Could not read the project parent's ACL", RootPath);
            return;
        }
        try
        {
            // A non-inheriting ACL such as the default Documents deny-delete entry
            // stays on the parent and is still enforced by mkdirat and renameatx_np.
            const int firstEntry = 0, nextEntry = -1, invalidArgument = 22;
            const uint fileInherit = 1 << 5, directoryInherit = 1 << 6;
            var entryId = firstEntry;
            while (GetAclEntry(acl, entryId, out var entry) == 0)
            {
                if (GetAclFlagSet(entry, out var flags) != 0)
                    throw Error("Could not read the project parent's ACL flags", RootPath);
                var file = GetAclFlag(flags, fileInherit);
                var directory = GetAclFlag(flags, directoryInherit);
                if (file < 0 || directory < 0)
                    throw new IOException("Could not determine the project parent's ACL inheritance.");
                if (file != 0 || directory != 0)
                    throw new PlatformNotSupportedException("New Project in a folder with inheritable ACL entries is unsupported.");
                entryId = nextEntry;
            }
            if (Marshal.GetLastPInvokeError() != invalidArgument)
                throw Error("Could not enumerate the project parent's ACL", RootPath);
        }
        finally
        {
            FreeAcl(acl);
        }
    }

    internal static SafeFileHandle CreateProjectDirectory(SafeFileHandle parent, string name)
    {
        if (OperatingSystem.IsWindows()) return WindowsWorkspaceFileSystem.CreateProjectDirectory(parent, name);
        if (OperatingSystem.IsLinux()) return LinuxWorkspaceFileSystem.CreateProjectDirectory(parent, name);
        if (MkdirAt(parent, name, 0x1ed) != 0)
            throw Error("Could not create a project directory", name);
        return OpenAt(parent, name, ReadOnly | DirectoryOnly | NoFollowAny | ResolveBeneath);
    }

    internal static void WriteProjectFile(SafeFileHandle directory, string name, byte[] bytes)
    {
        if (OperatingSystem.IsWindows())
        {
            WindowsWorkspaceFileSystem.WriteProjectFile(directory, name, bytes);
            return;
        }
        if (OperatingSystem.IsLinux())
        {
            LinuxWorkspaceFileSystem.WriteProjectFile(directory, name, bytes);
            return;
        }
        using var file = OpenAt(directory, name, WriteOnly | CreateExclusive | NoFollowAny | ResolveBeneath, 0x1a4);
        RandomAccess.Write(file, bytes, 0);
        RandomAccess.FlushToDisk(file);
    }

    private static string? VerifiedPath(SafeFileHandle? entry)
    {
        if (entry is null) return null;
        try
        {
            var path = GetCanonicalPath(entry);
            using var named = OpenAt(null, path, ReadOnly | DirectoryOnly | NoFollowAny);
            return ReadIdentity(named).Identity == ReadIdentity(entry).Identity ? path : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    private void CheckPublishedIdentity(string path, EntryIdentity identity, string source)
    {
        try
        {
            ValidateRoot();
            using var entry = OpenEntry(path);
            if (ReadIdentity(entry).Identity != identity)
                throw new IOException("The published name resolves to another object.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            throw new WorkspaceMutationException(source, path, error);
        }
    }

    internal sealed record WorkspaceEntry(int Device, ulong Inode, bool IsDirectory);

    internal bool NamesAreCaseSensitive(string directory)
    {
        if (OperatingSystem.IsWindows()) return windows!.NamesAreCaseSensitive(directory);
        if (OperatingSystem.IsLinux()) return linux!.NamesAreCaseSensitive();
        ValidateRoot();
        return PathConfig(rootHandle, 11) switch // Darwin _PC_CASE_SENSITIVE
        {
            0 => false,
            1 => true,
            _ => throw Error("Could not determine project filesystem case sensitivity", RootPath)
        };
    }

    internal WorkspaceEntry? Inspect(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            if (path.Length != 0) ValidateRelative(path);
            return windows!.Inspect(path);
        }
        if (OperatingSystem.IsLinux())
        {
            if (path.Length != 0) ValidateRelative(path);
            return linux!.Inspect(path);
        }
        ValidateRoot();
        if (path.Length == 0)
            return new(rootIdentity.Device, rootIdentity.Inode, IsDirectory: true);
        ValidateRelative(path);
        try
        {
            using var handle = OpenEntry(path);
            var stat = ReadIdentity(handle);
            if (stat.Device != rootIdentity.Device)
                throw new PlatformNotSupportedException("Workspace operations across mounted filesystems have not been verified.");
            return new(stat.Device, stat.Inode, (stat.Mode & FileType) == Directory);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    internal sealed record Snapshot(int Device, ulong Inode, int Kind, long Size,
        long Modified, long ModifiedNanoseconds, long Changed, long ChangedNanoseconds, string? Hash);

    internal Snapshot Capture(string path, CancellationToken token)
    {
        ValidateRelative(path);
        if (OperatingSystem.IsWindows()) return windows!.Capture(path, token, external: false);
        if (OperatingSystem.IsLinux()) return linux!.Capture(path, token, external: false);
        ValidateRoot();
        using var handle = OpenEntry(path);
        return Capture(handle, token);
    }

    internal Snapshot CaptureExternal(string path, CancellationToken token)
    {
        if (OperatingSystem.IsWindows()) return windows!.Capture(path, token, external: true);
        if (OperatingSystem.IsLinux()) return linux!.Capture(path, token, external: true);
        ValidateRoot();
        using var handle = OpenCopySource(path, external: true);
        return Capture(handle, token);
    }

    internal string Trash(string source, Snapshot expected, CancellationToken token)
    {
        ValidateRelative(source);
        if (OperatingSystem.IsWindows()) return windows!.Trash(source, expected, token);
        if (OperatingSystem.IsLinux()) return linux!.Trash(source, expected, token);
        ValidateRoot();
        ValidateParentVolume(source);
        var trashPath = ProjectTrash.FindUserTrash();
        if (ProjectPaths.IsWithin(trashPath, RootPath))
            throw new PlatformNotSupportedException("The system Trash may not be inside the open project.");
        using var trash = OpenTrash(trashPath);
        var targetIdentity = ReadIdentity(trash).Identity;
        if (targetIdentity.Device != rootIdentity.Device)
            throw new PlatformNotSupportedException("The system Trash is on a different volume.");

        using var old = OpenEntry(source);
        var actual = Capture(old, token);
        if (actual != expected)
            throw new WorkspaceConflictException("The source changed. Preview moving it to Trash again.");
        var basename = Path.GetFileName(source);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            token.ThrowIfCancellationRequested();
            ValidateRoot();
            using var currentTrash = OpenTrash(trashPath);
            using var currentSource = OpenEntry(source);
            if (ReadIdentity(currentTrash).Identity != targetIdentity || ReadIdentity(currentSource).Revision(actual.Hash) != actual)
                throw new WorkspaceConflictException("The source or system Trash changed before the move.");
            var name = attempt == 0 ? basename : $"wk-{Guid.NewGuid():N}";
            if (RenameAt(rootHandle, source, trash, name, ExclusiveRename) != 0)
            {
                if (Marshal.GetLastPInvokeError() == 17)
                    continue;
                throw Error("Could not move the workspace entry to Trash", source);
            }

            var recovery = Path.Combine(trashPath, name);
            try
            {
                using var item = OpenAt(trash, name, ReadOnly | NonBlocking | NoFollowAny | ResolveBeneath);
                using var verifyTrash = OpenTrash(trashPath);
                if (ReadIdentity(verifyTrash).Identity != targetIdentity || ReadIdentity(item).Identity != ReadIdentity(old).Identity)
                    throw new IOException("The resulting Trash entry could not be identified.");
                return recovery;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                throw new WorkspaceMutationException(source, recovery, error);
            }
        }
        throw new WorkspaceConflictException("No free name was available in the system Trash.");
    }

    private static SafeFileHandle OpenTrash(string path)
    {
        try
        {
            return OpenAt(null, path, SearchDirectory | NoFollowAny);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new PlatformNotSupportedException("The system Trash is not available to this app.", error);
        }
    }

    internal void Rename(string source, string destination, Snapshot expected, CancellationToken token,
        WorkspaceEntry? expectedParent = null)
    {
        ValidateRelative(source);
        ValidateRelative(destination);
        if (OperatingSystem.IsWindows())
        {
            windows!.Rename(source, destination, expected, token, expectedParent);
            return;
        }
        if (OperatingSystem.IsLinux())
        {
            linux!.Rename(source, destination, expected, token);
            return;
        }
        ValidateRoot();
        ValidateParentVolume(source);
        ValidateParentVolume(destination);
        using var handle = OpenEntry(source);
        var actual = Capture(handle, token);
        if (actual != expected)
            throw new WorkspaceConflictException("The source changed. Review the operation again.");
        token.ThrowIfCancellationRequested();
        ValidateRoot();
        using var named = OpenEntry(source);
        if (ReadIdentity(named).Revision(actual.Hash) != actual)
            throw new WorkspaceConflictException("The source name or revision changed. Review the operation again.");
        if (RenameAt(rootHandle, source, rootHandle, destination, ExclusiveRename) != 0)
            throw Error("Could not rename the workspace entry", destination);

        // The trusted-local model permits the interval between the last name check and rename.
        // If verification fails after the mutation, the caller must reconcile, never blindly undo.
        try
        {
            ValidateRoot();
            using var published = OpenEntry(destination);
            var result = Capture(published, CancellationToken.None);
            if (actual.Device != result.Device || actual.Inode != result.Inode ||
                actual.Kind != result.Kind || actual.Hash != result.Hash)
                throw new IOException("The destination differs from the verified source.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            throw new WorkspaceMutationException(source, destination, error);
        }
    }

    internal void Copy(string source, string destination, Snapshot expected, CancellationToken token, bool external = false,
        WorkspaceEntry? expectedParent = null)
    {
        if (OperatingSystem.IsWindows())
        {
            ValidateRelative(destination);
            if (!external) ValidateRelative(source);
            windows!.Copy(source, destination, expected, token, external, expectedParent);
            return;
        }
        if (OperatingSystem.IsLinux())
        {
            ValidateRelative(destination);
            if (!external) ValidateRelative(source);
            linux!.Copy(source, destination, expected, token, external);
            return;
        }
        ValidateRelative(destination);
        ValidateRoot();
        ValidateParentVolume(destination, requirePlainPermissions: true);
        using var handle = OpenCopySource(source, external);
        var actual = Capture(handle, token);
        if (actual != expected)
            throw new WorkspaceConflictException("The source changed. Review the copy again.");
        if (actual.Kind != RegularFile || actual.Device != rootIdentity.Device)
            throw new PlatformNotSupportedException("Only single-file APFS copies on the same volume have been verified.");

        RequirePlainPermissions(handle);
        var sourceMetadata = ReadIdentity(handle);

        // Keep the copy candidate outside the project namespace in the user's private system temp.
        using var scratch = new ScratchDirectory("wk-copy-");
        var stageDirectory = scratch.Handle;
        RequirePlainPermissions(stageDirectory);
        var stageMetadata = ReadIdentity(stageDirectory);
        if (stageMetadata.Device != actual.Device)
            throw new PlatformNotSupportedException("A copy staging directory on the same APFS volume is required.");
        if (CloneAt(handle, stageDirectory, "candidate", ConstrainedClone) != 0)
            throw Error("Could not prepare the copy", source);
        using var staged = OpenAt(stageDirectory, "candidate", ReadOnly | NonBlocking | NoFollowAny | ResolveBeneath);
        scratch.Track(staged, directory: false);
        var stagedData = Capture(staged, token);
        if (Capture(handle, token) != expected || stagedData.Size != expected.Size || stagedData.Hash != expected.Hash)
            throw new WorkspaceConflictException("The source changed during copy preparation.");
        if (!SameCopyPermissions(staged, sourceMetadata.Mode, stageMetadata.Group))
            throw new PlatformNotSupportedException("The clone did not preserve mode or apply the expected creation owner and group.");
        token.ThrowIfCancellationRequested();
        ValidateRoot();
        using var named = OpenCopySource(source, external);
        if (ReadIdentity(named).Revision(actual.Hash) != actual)
            throw new WorkspaceConflictException("The source changed before publication.");
        var destinationGroup = ValidateParentVolume(destination, requirePlainPermissions: true).Group;
        if (CloneAt(staged, rootHandle, destination, ConstrainedClone) != 0)
            throw Error("Could not publish the verified copy", destination);

        try
        {
            ValidateRoot();
            using var published = OpenEntry(destination);
            var result = Capture(published, CancellationToken.None);
            if (!SameCopyPermissions(published, sourceMetadata.Mode, destinationGroup) || result.Size != expected.Size ||
                result.Hash != expected.Hash || result.Inode == expected.Inode)
                throw new IOException("The published copy no longer matches the verified source.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            throw new WorkspaceMutationException(source, destination, error);
        }
    }

    private SafeFileHandle OpenCopySource(string path, bool external)
    {
        if (!external)
        {
            ValidateRelative(path);
            return OpenEntry(path);
        }
        if (path.IndexOf((char)0) >= 0 || !Path.IsPathFullyQualified(path) || Path.GetFullPath(path) != path)
            throw new UnauthorizedAccessException("Use a canonical absolute path for the external source.");
        return OpenAt(null, path, ReadOnly | NonBlocking | NoFollowAny);
    }

    private sealed class ScratchDirectory : IDisposable
    {
        private readonly EntryIdentity identity;
        private EntryIdentity? candidate;
        private bool candidateIsDirectory;
        internal string Path { get; }
        internal SafeFileHandle Handle { get; }

        internal ScratchDirectory(string prefix)
        {
            var path = System.IO.Directory.CreateTempSubdirectory(prefix).FullName;
            Path = path.StartsWith("/var/", StringComparison.Ordinal) ? "/private" + path : path;
            Handle = OpenAt(null, Path, ReadOnly | DirectoryOnly | NoFollowAny);
            try
            {
                identity = ReadIdentity(Handle).Identity;
            }
            catch
            {
                Handle.Dispose();
                throw;
            }
        }

        internal void Track(SafeFileHandle entry, bool directory)
        {
            candidate = ReadIdentity(entry).Identity;
            candidateIsDirectory = directory;
        }

        internal void ForgetCandidate() => candidate = null;

        public void Dispose()
        {
            string? recovery = null;
            try
            {
                using var named = OpenAt(null, Path, ReadOnly | DirectoryOnly | NoFollowAny);
                if (ReadIdentity(named).Identity != identity)
                    throw new WorkspaceConflictException("The temporary directory name changed.");
                recovery = Path;
                if (candidate is { } expected)
                {
                    using var entry = OpenAt(Handle, "candidate", ReadOnly | NonBlocking | NoFollowAny | ResolveBeneath);
                    if (ReadIdentity(entry).Identity != expected)
                        throw new WorkspaceConflictException("The temporary candidate was replaced.");
                    if (UnlinkAt(Handle, "candidate", candidateIsDirectory ? 0x80 : 0) != 0)
                        throw Error("Could not remove the staging entry", Path);
                }
                // This removes only the empty, verified temporary directory. Never recurse.
                using var current = OpenAt(null, Path, ReadOnly | DirectoryOnly | NoFollowAny);
                if (ReadIdentity(current).Identity != identity)
                {
                    recovery = null;
                    throw new WorkspaceConflictException("The temporary directory name changed during cleanup.");
                }
                System.IO.Directory.Delete(Path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                throw new WorkspaceScratchException(recovery, error);
            }
            finally
            {
                Handle.Dispose();
            }
        }
    }

    private static bool SameCopyPermissions(SafeFileHandle handle, ushort mode, uint destinationGroup)
    {
        var copy = ReadIdentity(handle);
        return copy.Mode == mode && copy.Owner == EffectiveUserId() && copy.Group == destinationGroup;
    }

    private SafeFileHandle OpenEntry(string path) =>
        OpenAt(rootHandle, path, ReadOnly | NonBlocking | NoFollowAny | ResolveBeneath);

    private DarwinStat ValidateParentVolume(string path, bool requirePlainPermissions = false)
    {
        var separator = path.LastIndexOf('/');
        using var nestedParent = separator < 0 ? null :
            OpenAt(rootHandle, path[..separator], ReadOnly | DirectoryOnly | NoFollowAny | ResolveBeneath);
        var parent = nestedParent ?? rootHandle;
        var metadata = ReadIdentity(parent);
        if (metadata.Device != rootIdentity.Device)
            throw new PlatformNotSupportedException("Workspace operations across mounted filesystems have not been verified.");
        if (requirePlainPermissions)
            RequirePlainPermissions(parent);
        return metadata;
    }

    private static void RequirePlainPermissions(SafeFileHandle handle)
    {
        if ((ReadIdentity(handle).Mode & 0xe00) != 0)
            throw new PlatformNotSupportedException("Staged publication with special permission bits has not been verified.");
        var acl = GetAcl(handle, 0x100); // ACL_TYPE_EXTENDED
        if (acl != 0)
        {
            FreeAcl(acl);
            throw new PlatformNotSupportedException("Staged publication with extended ACLs has not been verified.");
        }

        if (Marshal.GetLastPInvokeError() != 2) // ENOENT means no extended ACL.
            throw Error("Could not determine the workspace ACL", "");
    }

    private static Snapshot Capture(SafeFileHandle handle, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var before = ReadIdentity(handle);
        var type = before.Mode & FileType;
        if (type == Directory)
            return before.Revision(null);
        if (type != RegularFile || before.Links != 1)
            throw new PlatformNotSupportedException("The workspace entry is not an ordinary single-link file or directory.");

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            long offset = 0;
            while (offset < before.Size)
            {
                token.ThrowIfCancellationRequested();
                var count = RandomAccess.Read(handle, buffer.AsSpan(0, (int)Math.Min(buffer.Length, before.Size - offset)), offset);
                if (count == 0)
                    throw new WorkspaceConflictException("The file was truncated during fingerprinting.");
                sha.AppendData(buffer, 0, count);
                offset += count;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
        var after = ReadIdentity(handle);
        if (before.Revision(null) != after.Revision(null) || after.Links != 1)
            throw new WorkspaceConflictException("The file was modified during fingerprinting.");
        return after.Revision(Convert.ToHexString(sha.GetHashAndReset()));
    }

    private static string GetCanonicalPath(SafeFileHandle handle)
    {
        var path = Marshal.AllocHGlobal(1024); // Darwin MAXPATHLEN.
        try
        {
            if (GetPath(handle, 50, 0, argument: path) < 0)
                throw Error("Could not identify the canonical project root", "");
            return Marshal.PtrToStringUTF8(path) ?? throw new IOException("The canonical project root is missing.");
        }
        finally
        {
            Marshal.FreeHGlobal(path);
        }
    }

    internal void ValidateRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            windows!.ValidateRoot();
            return;
        }
        if (OperatingSystem.IsLinux())
        {
            linux!.ValidateRoot();
            return;
        }
        if (invalidated)
            throw new WorkspaceConflictException("The project root changed. Reopen the project before mutating it.");
        try
        {
            using var current = OpenAt(null, RootPath, ReadOnly | DirectoryOnly | NoFollowAny);
            if (ReadIdentity(current).Identity == rootIdentity)
                return;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            invalidated = true;
            throw new WorkspaceConflictException("The project root is no longer available. Reopen the project.", error);
        }
        invalidated = true;
        throw new WorkspaceConflictException("The project root changed. Reopen the project before mutating it.");
    }

    private static void ValidateRelative(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('\0') || path.Contains('\\') ||
            path.Split('/').Any(part => part is "" or "." or ".."))
            throw new UnauthorizedAccessException("Use a relative workspace path with no traversal components.");
    }

    private static SafeFileHandle OpenAt(SafeFileHandle? directory, string path, int flags, int mode = 0)
    {
        var descriptor = directory is null
            ? OpenAtAbsolute(FromWorkingDirectory, path, flags | CloseOnExec)
            : OpenAtRelative(directory, path, flags | CloseOnExec, 0, 0, 0, 0, 0, mode);
        if (descriptor < 0)
            throw Error("Could not open the workspace entry", path);
        return new SafeFileHandle((nint)descriptor, ownsHandle: true);
    }

    private static string GetFileSystem(SafeFileHandle handle)
    {
        var buffer = Marshal.AllocHGlobal(2168); // Darwin ARM64 SDK struct statfs.
        try
        {
            if (FStatFs(handle, buffer) != 0)
                throw Error("Could not identify the workspace filesystem", "");
            return Marshal.PtrToStringAnsi(buffer + 72) ?? ""; // f_fstypename
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static DarwinStat ReadIdentity(SafeFileHandle handle)
    {
        if (FStat(handle, out var stat) != 0)
            throw Error("Could not identify a workspace entry", "");
        return stat;
    }

    private static Exception Error(string action, string path)
    {
        var code = Marshal.GetLastPInvokeError();
        var system = new Win32Exception(code);
        var message = $"{action} '{path}' ({code}: {system.Message}).";
        return code switch
        {
            2 => new FileNotFoundException(message, path, system),
            17 => new WorkspaceConflictException(message, system), // EEXIST
            1 or 13 or 20 or 62 or 105 => new UnauthorizedAccessException(message, system),
            18 or 45 or 78 or 102 => new PlatformNotSupportedException(message, system),
            _ => new IOException(message, system)
        };
    }

    public void Dispose()
    {
        if (OperatingSystem.IsWindows()) windows!.Dispose();
        else if (OperatingSystem.IsLinux()) linux!.Dispose();
        else rootHandle.Dispose();
    }

    private readonly record struct EntryIdentity(int Device, ulong Inode);

    [StructLayout(LayoutKind.Explicit, Size = 144)] // Darwin ARM64 SDK struct stat.
    private struct DarwinStat
    {
        [FieldOffset(0)] internal int Device;
        [FieldOffset(4)] internal ushort Mode;
        [FieldOffset(6)] internal ushort Links;
        [FieldOffset(8)] internal ulong Inode;
        [FieldOffset(16)] internal uint Owner;
        [FieldOffset(20)] internal uint Group;
        [FieldOffset(48)] internal long Modified;
        [FieldOffset(56)] internal long ModifiedNanoseconds;
        [FieldOffset(64)] internal long Changed;
        [FieldOffset(72)] internal long ChangedNanoseconds;
        [FieldOffset(96)] internal long Size;
        internal readonly EntryIdentity Identity => new(Device, Inode);
        internal readonly Snapshot Revision(string? hash) =>
            new(Device, Inode, Mode & FileType, Size, Modified, ModifiedNanoseconds, Changed, ChangedNanoseconds, hash);
    }

    private const string Darwin = "/usr/lib/libSystem.B.dylib";

    [DllImport(Darwin, EntryPoint = "openat", SetLastError = true)]
    private static extern int OpenAtAbsolute(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    // Darwin ARM64 passes the variadic mode on the stack. x3–x7 are unused.
    [DllImport(Darwin, EntryPoint = "openat", SetLastError = true)]
    private static extern int OpenAtRelative(SafeFileHandle directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, nint x3, nint x4, nint x5, nint x6, nint x7, int mode);

    [DllImport(Darwin, EntryPoint = "mkdirat", SetLastError = true)]
    private static extern int MkdirAt(SafeFileHandle directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, ushort mode);

    [DllImport(Darwin, EntryPoint = "unlinkat", SetLastError = true)]
    private static extern int UnlinkAt(SafeFileHandle directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags);

    [DllImport(Darwin, EntryPoint = "acl_get_fd_np", SetLastError = true)]
    private static extern nint GetAcl(SafeFileHandle descriptor, int type);

    [DllImport(Darwin, EntryPoint = "acl_get_entry", SetLastError = true)]
    private static extern int GetAclEntry(nint acl, int id, out nint entry);

    [DllImport(Darwin, EntryPoint = "acl_get_flagset_np", SetLastError = true)]
    private static extern int GetAclFlagSet(nint entry, out nint flags);

    [DllImport(Darwin, EntryPoint = "acl_get_flag_np")]
    private static extern int GetAclFlag(nint flags, uint flag);

    [DllImport(Darwin, EntryPoint = "acl_free")]
    private static extern int FreeAcl(nint acl);

    [DllImport(Darwin, EntryPoint = "geteuid")]
    private static extern uint EffectiveUserId();

    [DllImport(Darwin, EntryPoint = "fclonefileat", SetLastError = true)]
    private static extern int CloneAt(SafeFileHandle source, SafeFileHandle toRoot,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string to, uint flags);

    [DllImport(Darwin, EntryPoint = "renameatx_np", SetLastError = true)]
    private static extern int RenameAt(SafeFileHandle fromRoot, [MarshalAs(UnmanagedType.LPUTF8Str)] string from,
        SafeFileHandle toRoot, [MarshalAs(UnmanagedType.LPUTF8Str)] string to, uint flags);

    [DllImport(Darwin, EntryPoint = "fcntl", SetLastError = true)]
    private static extern int GetPath(SafeFileHandle descriptor, int command, nint x2, nint x3 = 0, nint x4 = 0,
        nint x5 = 0, nint x6 = 0, nint x7 = 0, nint argument = 0);

    [DllImport(Darwin, EntryPoint = "fstat", SetLastError = true)]
    private static extern int FStat(SafeFileHandle descriptor, out DarwinStat stat);

    [DllImport(Darwin, EntryPoint = "fpathconf", SetLastError = true)]
    private static extern nint PathConfig(SafeFileHandle descriptor, int name);

    [DllImport(Darwin, EntryPoint = "fstatfs", SetLastError = true)]
    private static extern int FStatFs(SafeFileHandle descriptor, nint stat);
}
