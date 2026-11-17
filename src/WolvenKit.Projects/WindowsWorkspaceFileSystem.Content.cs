using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static WolvenKit.Projects.WindowsProjectFileAccess;

namespace WolvenKit.Projects;

[SupportedOSPlatform("windows")]
internal sealed partial class WindowsWorkspaceFileSystem
{
    internal void Copy(string from, string to, ProjectFileSystem.Snapshot expected, CancellationToken token,
        bool external, ProjectFileSystem.WorkspaceEntry? expectedParent)
    {
        using var sourceParent = external ? PinExternal(from) : PinParent(from);
        using var source = OpenRelative(sourceParent.Last, external ? Path.GetFileName(from) : NameOf(from),
            GenericRead, FileShare.Read, false);
        var metadata = ReadInfo(source);
        RequireVolume(metadata, volume);
        RequireSingleFile(metadata);
        if (metadata.Revision(expected.Hash) != expected)
            throw new WorkspaceConflictException("The source changed. Preview the operation again.");
        if ((metadata.Attributes & ~(FileAttributes.Archive | FileAttributes.Normal)) != 0)
            throw new PlatformNotSupportedException("Copy of files with special NTFS attributes is unavailable.");
        CheckOrdinaryStreams(source, metadata.Length);
        var descriptor = ReadSecurity(source);

        using var targetParent = PinParent(to);
        VerifyParent(targetParent.Last, expectedParent);
        StageFile(targetParent.Last, to, token, staged =>
        {
            // Creation inherits the destination ACL. Only publish if the descriptor
            // matches the source, so this limited Copy cannot silently broaden access.
            var difference = DescribeSecurityDifferences(descriptor, ReadSecurity(staged));
            if (difference is not null)
                throw new PlatformNotSupportedException("The source and inherited destination ACL differ. " + difference);
            if (HashStream(source, metadata.Length, token, staged) != expected.Hash ||
                ReadInfo(source).Revision(expected.Hash) != expected)
                throw new WorkspaceConflictException("The source changed while copying.");
            RandomAccess.FlushToDisk(staged);
            if (RandomAccess.GetLength(staged) != metadata.Length || HashStream(staged, metadata.Length, token) != expected.Hash)
                throw new IOException("The staged copy could not be verified.");
            var times = new BasicInfo { Creation = metadata.Basic.Creation, LastWrite = metadata.Basic.LastWrite,
                Attributes = (uint)metadata.Attributes };
            if (!SetBasic(staged, 0, ref times, (uint)Marshal.SizeOf<BasicInfo>())) throw WinError("Could not preserve NTFS copy timestamps");
            if (ReadInfo(staged).Basic.LastWrite != times.LastWrite)
                throw new IOException("The staged copy timestamp was not preserved.");
            if (DescribeSecurityDifferences(descriptor, ReadSecurity(source)) is not null ||
                DescribeSecurityDifferences(descriptor, ReadSecurity(staged)) is not null)
                throw new WorkspaceConflictException("Copy ACL changed during staging.");
        });
    }

    private void StageFile(SafeFileHandle parent, string target, CancellationToken token, Action<SafeFileHandle> prepare,
        Action? beforePublish = null)
    {
        token.ThrowIfCancellationRequested();
        var temporary = $".wk-state-{Guid.NewGuid():N}.tmp";
        using var staged = OpenRelative(parent, temporary, GenericRead | GenericWrite | Delete, FileShare.Read, false, create: true);
        var published = false;
        try
        {
            var info = ReadInfo(staged);
            RequireVolume(info, volume);
            RequireSingleFile(info);
            prepare(staged);
            token.ThrowIfCancellationRequested();
            ValidateRoot();
            beforePublish?.Invoke();
            RenameHandle(staged, null, NameOf(target));
            published = true;
            using var named = OpenRelative(parent, NameOf(target), ReadAttributes, AllShares);
            var publishedInfo = ReadInfo(named);
            RequireSingleFile(publishedInfo);
            if (publishedInfo.Entry != ReadInfo(staged).Entry)
                throw new IOException("The published NTFS file identity could not be verified.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            PlatformNotSupportedException or OperationCanceledException or InvalidDataException)
        {
            if (published) throw new WorkspaceMutationException(temporary, target, error);
            var recovery = TryPath(staged);
            try { DeleteOnClose(staged, recovery ?? temporary); }
            catch (IOException cleanup) { throw new WorkspaceScratchException(recovery, new AggregateException(error, cleanup)); }
            throw;
        }
    }

    internal byte[]? ReadWorkspaceSidecar(string relative)
    {
        try
        {
            using var parent = PinParent(relative);
            using var data = OpenRelative(parent.Last, NameOf(relative), GenericRead, FileShare.Read, false);
            var info = ReadInfo(data);
            RequireVolume(info, volume);
            RequireSingleFile(info);
            if (info.Length < 0 || info.Length > ProjectWorkspaceStateStore.MaxBytes)
                throw new InvalidDataException("Workspace state exceeds its storage limit.");
            var bytes = new byte[(int)info.Length];
            for (var offset = 0; offset < bytes.Length;)
            {
                var count = RandomAccess.Read(data, bytes.AsSpan(offset), offset);
                if (count == 0) throw new EndOfStreamException("Workspace state ended unexpectedly.");
                offset += count;
            }
            return bytes;
        }
        catch (FileNotFoundException) { return null; }
    }

    internal void SaveWorkspaceSidecar(string name, byte[]? expected, byte[] bytes)
    {
        if (name is not (ProjectWorkspaceStateStore.ExpansionName or ProjectWorkspaceStateStore.SelectionName))
            throw new UnauthorizedAccessException("Unknown project workspace sidecar.");
        RejectLegacySidecar();
        var directory = ProjectWorkspaceStateStore.DirectoryName;
        var destination = directory + "/" + name;
        if (Inspect(directory) is null)
            Create(directory, directory: true, Inspect(""));
        using var parent = PinParent(destination);
        if (expected is null)
        {
            StageFile(parent.Last, destination, CancellationToken.None, staged => WriteVerified(staged, bytes), RejectLegacySidecar);
            return;
        }

        FileIdentity identity;
        using (var target = OpenRelative(parent.Last, name, GenericRead, FileShare.Read, false))
        {
            var info = ReadInfo(target);
            RequireVolume(info, volume);
            RequireSingleFile(info);
            CheckOrdinaryStreams(target, info.Length);
            identity = GetIdentity(target, directory: false);
        }
        // The unchanged Option B writer verifies bytes and identity, protects the recovery
        // file from creation, writes the held object and leaves a backup on partial failure.
        new WindowsProjectFileSave(_ => RejectLegacySidecar(), null).Save(
            Path.Combine(RootPath, directory, name), identity, Convert.ToHexString(SHA256.HashData(expected)),
            bytes, CancellationToken.None);
    }

    private void RejectLegacySidecar()
    {
        if (Inspect(ProjectWorkspaceStateStore.ExpansionName) is not null)
            throw new WorkspaceConflictException("Resolve the legacy tree state in Legacy Migration before saving.");
    }

    private static void CheckOrdinaryStreams(SafeFileHandle file, long length)
    {
        var buffer = new byte[8192];
        if (!GetStreams(file, 7, buffer, (uint)buffer.Length))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != 38 || length != 0) // No streams may be reported for an empty file.
                throw new PlatformNotSupportedException("Could not verify the absence of alternate NTFS data streams.", Error("Inspecting streams", error));
        }
        else
        {
            var nameLength = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(4));
            if (BinaryPrimitives.ReadUInt32LittleEndian(buffer) != 0 || nameLength is 0 or > 256 ||
                Encoding.Unicode.GetString(buffer, 24, (int)nameLength) != "::$DATA")
                throw new PlatformNotSupportedException("Files with alternate NTFS data streams are unsupported for this operation.");
        }
        var status = QueryUInt32(file, out _, out var eaSize, sizeof(uint), 7); // FileEaInformation.
        if (status < 0 || eaSize != 0)
            throw new PlatformNotSupportedException("Files with extended attributes or unverifiable NTFS EA state are unsupported.");
    }

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    private static extern bool GetStreams(SafeFileHandle file, int infoClass, [Out] byte[] buffer, uint size);
    [DllImport("kernel32.dll", EntryPoint = "SetFileInformationByHandle", SetLastError = true)]
    private static extern bool SetBasic(SafeFileHandle file, int infoClass, ref BasicInfo info, uint size);
}
