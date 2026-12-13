using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WolvenKit.Projects;

internal sealed partial class ProjectFileSystem
{
    internal byte[]? ReadWorkspaceSidecar(string relative)
    {
        if (OperatingSystem.IsWindows()) return windows!.ReadWorkspaceSidecar(relative);
        if (OperatingSystem.IsLinux()) return linux!.ReadWorkspaceSidecar(relative);
        ValidateRoot();
        try
        {
            using var entry = OpenEntry(relative);
            var identity = ReadIdentity(entry);
            if (identity.Device != rootIdentity.Device || (identity.Mode & FileType) != RegularFile || identity.Links != 1)
                throw new UnauthorizedAccessException("Workspace state must be an ordinary file in this project.");
            return ReadSidecarBytes(entry);
        }
        catch (FileNotFoundException) { return null; }
    }

    // Only the two known modern UI sidecars are writable through this path.
    internal void SaveWorkspaceSidecar(string name, byte[]? expected, byte[] bytes)
    {
        if (OperatingSystem.IsWindows())
        {
            windows!.SaveWorkspaceSidecar(name, expected, bytes);
            return;
        }
        if (OperatingSystem.IsLinux())
        {
            linux!.SaveWorkspaceSidecar(name, expected, bytes);
            return;
        }
        if (name is not (ProjectWorkspaceStateStore.ExpansionName or ProjectWorkspaceStateStore.SelectionName))
            throw new UnauthorizedAccessException("Unknown project workspace sidecar.");
        const string directoryName = ProjectWorkspaceStateStore.DirectoryName;
        const int readWrite = 2;
        ValidateRoot();
        RejectLegacyWorkspaceState();
        if (Inspect(directoryName) is null)
        {
            ValidateNewProjectParent();
            using var created = CreateProjectDirectory(rootHandle, directoryName);
        }
        using var parent = OpenAt(rootHandle, directoryName, ReadOnly | DirectoryOnly | NoFollowAny | ResolveBeneath);
        var parentId = ReadIdentity(parent).Identity;
        if (parentId.Device != rootIdentity.Device)
            throw new PlatformNotSupportedException("Workspace state must be on the project volume.");
        RequirePlainPermissions(parent);

        if (expected is null)
        {
            var staging = $".wk-state-{Guid.NewGuid():N}.tmp";
            using var candidate = OpenAt(parent, staging, readWrite | CreateExclusive | NoFollowAny | ResolveBeneath, 0x180);
            SetSidecarBytes(candidate, bytes);
            try
            {
                VerifySidecarParent(parentId);
                var from = directoryName + "/" + staging;
                var to = directoryName + "/" + name;
                using (var named = OpenEntry(from))
                    if (ReadIdentity(named).Identity != ReadIdentity(candidate).Identity)
                        throw new WorkspaceConflictException("Workspace state staging changed.");
                if (RenameAt(rootHandle, from, rootHandle, to, ExclusiveRename) != 0)
                    throw Error("Could not publish new workspace state", to);
                CheckPublishedIdentity(to, ReadIdentity(candidate).Identity, from);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                throw new IOException($"Workspace state could not be published. Check '{Path.Combine(RootPath, directoryName, staging)}'. {error.Message}", error);
            }
            return;
        }

        using var target = OpenAt(parent, name, readWrite | NonBlocking | NoFollowAny | ResolveBeneath);
        if (LockWorkspaceState(target, 6) != 0) throw Error("Workspace state is in use", name); // LOCK_EX | LOCK_NB.
        var targetStat = ReadIdentity(target);
        if (targetStat.Device != rootIdentity.Device || (targetStat.Mode & FileType) != RegularFile || targetStat.Links != 1 ||
            !ReadSidecarBytes(target).AsSpan().SequenceEqual(expected))
            throw new WorkspaceConflictException("Workspace state changed on disk. Reopen the project before saving.");

        var backupName = $".wk-state-{Guid.NewGuid():N}.bak";
        using var backup = OpenAt(parent, backupName, readWrite | CreateExclusive | NoFollowAny | ResolveBeneath, 0x180);
        SetSidecarBytes(backup, expected);
        try
        {
            VerifySidecarParent(parentId);
            VerifyStateEntry(parent, name, target, expected);
            SetSidecarBytes(target, bytes);
            VerifySidecarParent(parentId);
            VerifyStateEntry(parent, name, target, bytes);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Workspace state was not confirmed. The previous bytes are in '{Path.Combine(RootPath, directoryName, backupName)}'. {error.Message}", error);
        }

        using var namedBackup = OpenAt(parent, backupName, ReadOnly | NoFollowAny | ResolveBeneath);
        if (ReadIdentity(namedBackup).Identity != ReadIdentity(backup).Identity || UnlinkAt(parent, backupName, 0) != 0)
            throw new IOException($"Workspace state was written. Check remaining backup '{Path.Combine(RootPath, directoryName, backupName)}'.");
    }

    private void VerifySidecarParent(EntryIdentity expected)
    {
        ValidateRoot();
        RejectLegacyWorkspaceState();
        using var parent = OpenEntry(ProjectWorkspaceStateStore.DirectoryName);
        if (ReadIdentity(parent).Identity != expected)
            throw new WorkspaceConflictException("The workspace state directory changed.");
    }

    private void RejectLegacyWorkspaceState()
    {
        try { using var legacy = OpenEntry(ProjectWorkspaceStateStore.ExpansionName); }
        catch (FileNotFoundException) { return; }
        throw new WorkspaceConflictException("Resolve the legacy tree state in Legacy Migration before saving.");
    }

    private static void VerifyStateEntry(SafeFileHandle parent, string name, SafeFileHandle target, byte[] bytes)
    {
        using var current = OpenAt(parent, name, ReadOnly | NonBlocking | NoFollowAny | ResolveBeneath);
        var stat = ReadIdentity(current);
        if (stat.Identity != ReadIdentity(target).Identity || stat.Links != 1 ||
            !ReadSidecarBytes(target).AsSpan().SequenceEqual(bytes))
            throw new WorkspaceConflictException("Workspace state changed during publication.");
    }

    private static byte[] ReadSidecarBytes(SafeFileHandle file)
    {
        var length = RandomAccess.GetLength(file);
        if (length is < 0 or > ProjectWorkspaceStateStore.MaxBytes)
            throw new IOException("Workspace state exceeds its storage limit.");
        var bytes = new byte[(int)length];
        var read = 0;
        while (read < bytes.Length)
        {
            var count = RandomAccess.Read(file, bytes.AsSpan(read), read);
            if (count == 0) throw new IOException("Workspace state was truncated.");
            read += count;
        }
        if (RandomAccess.GetLength(file) != bytes.Length) throw new IOException("Workspace state changed length.");
        return bytes;
    }

    private static void SetSidecarBytes(SafeFileHandle file, byte[] bytes)
    {
        RandomAccess.Write(file, bytes, 0);
        RandomAccess.SetLength(file, bytes.Length);
        RandomAccess.FlushToDisk(file);
        if (!ReadSidecarBytes(file).AsSpan().SequenceEqual(bytes)) throw new IOException("Workspace state verification failed.");
    }

    [DllImport(Darwin, EntryPoint = "flock", SetLastError = true)]
    private static extern int LockWorkspaceState(SafeFileHandle file, int flags);
}
