using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static WolvenKit.Projects.WindowsProjectFileAccess;

namespace WolvenKit.Projects;

[SupportedOSPlatform("windows")]
internal sealed partial class WindowsWorkspaceFileSystem : IDisposable
{
    private const uint Synchronize = 0x100000, Traverse = 0x20;
    private const uint OpenExisting = 1, CreateExclusive = 2;
    private const uint DirectoryOnly = 1, NonDirectory = 0x40, SyncNonAlert = 0x20, OpenReparse = 0x200000;
    private const uint DontReparse = 0x1000, CaseInsensitive = 0x40;
    private const FileShare NoDeleteShare = FileShare.Read | FileShare.Write;
    private const FileShare AllShares = NoDeleteShare | FileShare.Delete;
    private readonly DirectoryChain root;
    private readonly uint volume;

    private WindowsWorkspaceFileSystem(string path, DirectoryChain root, uint volume)
    {
        RootPath = path;
        this.root = root;
        this.volume = volume;
    }

    internal string RootPath { get; }
    internal SafeFileHandle Handle => root.Last;

    internal static WindowsWorkspaceFileSystem Open(string path)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134) || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new PlatformNotSupportedException("Windows workspace writes require Windows 10 (1803+) x64 and local NTFS.");
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var drive = ValidateDrive(path);
        if (path == drive) throw new UnauthorizedAccessException("A filesystem root cannot be used as a writable project.");
        var chain = PinAbsolute(path, drive);
        try
        {
            var canonical = Canonical(chain.Last);
            if (!string.Equals(canonical, path, StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("Select the direct local path to the workspace, without aliases.");
            return new(canonical, chain, ReadInfo(chain.Last).Volume);
        }
        catch { chain.Dispose(); throw; }
    }

    private static string ValidateDrive(string path)
    {
        var drive = Path.GetPathRoot(path);
        if (drive is not { Length: 3 } || !char.IsAsciiLetter(drive[0]) || drive[1..] != @":\")
            throw new PlatformNotSupportedException("Windows workspace writes require a normal local drive path.");
        var info = new DriveInfo(drive);
        if (info.DriveType != DriveType.Fixed || !info.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
            throw new PlatformNotSupportedException("Windows workspace writes require a fixed local NTFS volume.");
        return drive;
    }

    private static DirectoryChain PinAbsolute(string path, string drive)
    {
        var chain = new DirectoryChain();
        try
        {
            chain.Add(WindowsProjectFileAccess.OpenFile(drive, ReadAttributes | Traverse, NoDeleteShare, 0x02000000));
            var disk = ReadInfo(chain.Last);
            RequireDirectory(disk);
            foreach (var component in path[drive.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
                chain.Add(OpenDirectory(chain.Last, component, disk.Volume));
            return chain;
        }
        catch { chain.Dispose(); throw; }
    }

    private DirectoryChain PinParent(string path)
    {
        ValidateRoot();
        var chain = new DirectoryChain(Handle);
        try
        {
            foreach (var component in ParentOf(path).Split('/', StringSplitOptions.RemoveEmptyEntries))
                chain.Add(OpenDirectory(chain.Last, component, volume));
            return chain;
        }
        catch { chain.Dispose(); throw; }
    }

    private static SafeFileHandle OpenDirectory(SafeFileHandle parent, string name, uint volume, bool create = false)
    {
        var handle = OpenRelative(parent, name, Traverse | ReadAttributes, NoDeleteShare, directory: true, create);
        try
        {
            var info = ReadInfo(handle);
            RequireDirectory(info);
            RequireVolume(info, volume);
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    internal void ValidateRoot()
    {
        var canonical = Canonical(Handle);
        if (!string.Equals(canonical, RootPath, StringComparison.Ordinal))
            throw new WorkspaceConflictException("The project root changed. Reopen the project.");
        var info = ReadInfo(Handle);
        RequireDirectory(info);
        RequireVolume(info, volume);
    }

    internal bool NamesAreCaseSensitive(string directory)
    {
        if (directory.Length == 0) return CaseSensitive(Handle);
        using var chain = PinParent(directory + "/placeholder");
        return CaseSensitive(chain.Last);
    }

    private static bool CaseSensitive(SafeFileHandle handle)
    {
        var status = QueryUInt32(handle, out _, out var flags, sizeof(uint), 71);
        if (status < 0) throw NtError("Could not determine NTFS directory case sensitivity", status);
        return (flags & 1) != 0;
    }

    internal ProjectFileSystem.WorkspaceEntry? Inspect(string path)
    {
        ValidateRoot();
        if (path.Length == 0) return ReadInfo(Handle).Entry;
        try
        {
            using var parent = PinParent(path);
            using var entry = OpenRelative(parent.Last, NameOf(path), ReadAttributes, AllShares);
            var info = ReadInfo(entry);
            RequireVolume(info, volume);
            return info.Entry;
        }
        catch (FileNotFoundException) { return null; }
    }

    internal ProjectFileSystem.Snapshot Capture(string path, CancellationToken token, bool external)
    {
        using var parent = external ? PinExternal(path) : PinParent(path);
        using var source = OpenRelative(parent.Last, external ? Path.GetFileName(path) : NameOf(path),
            GenericRead, FileShare.Read);
        return CaptureHandle(source, token);
    }

    private DirectoryChain PinExternal(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path != Path.GetFullPath(path))
            throw new UnauthorizedAccessException("Select a normal, fully qualified external file path.");
        var drive = ValidateDrive(path);
        if (!drive.Equals(Path.GetPathRoot(RootPath), StringComparison.OrdinalIgnoreCase))
            throw new PlatformNotSupportedException("External Copy currently requires the same NTFS volume.");
        return PinAbsolute(Path.GetDirectoryName(path)!, drive);
    }

    private ProjectFileSystem.Snapshot CaptureHandle(SafeFileHandle handle, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var before = ReadInfo(handle);
        RequireVolume(before, volume);
        if (before.IsDirectory) return before.Revision(null);
        RequireSingleFile(before);
        var hash = HashStream(handle, before.Length, token);
        if (ReadInfo(handle).Revision(null) != before.Revision(null))
            throw new WorkspaceConflictException("The file changed during fingerprinting.");
        return before.Revision(hash);
    }

    private static string HashStream(SafeFileHandle file, long length, CancellationToken token, SafeFileHandle? output = null)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        for (long offset = 0; offset < length;)
        {
            token.ThrowIfCancellationRequested();
            var count = RandomAccess.Read(file, buffer.AsSpan(0, (int)Math.Min(buffer.Length, length - offset)), offset);
            if (count == 0) throw new WorkspaceConflictException("The file was truncated during reading.");
            hash.AppendData(buffer, 0, count);
            if (output is not null) RandomAccess.Write(output, buffer.AsSpan(0, count), offset);
            offset += count;
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    internal ProjectFileSystem.WorkspaceEntry Create(string path, bool directory,
        ProjectFileSystem.WorkspaceEntry? expectedParent, CancellationToken token = default)
    {
        using var parent = PinParent(path);
        VerifyParent(parent.Last, expectedParent);
        token.ThrowIfCancellationRequested();
        using var created = OpenRelative(parent.Last, NameOf(path), (directory ? Traverse : GenericWrite) | ReadAttributes,
            FileShare.Read, directory, create: true);
        try
        {
            var info = ReadInfo(created);
            RequireVolume(info, volume);
            if (directory) RequireDirectory(info);
            else RequireSingleFile(info);
            return info.Entry;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        { throw new WorkspaceMutationException("", path, error); }
    }

    internal static SafeFileHandle CreateProjectDirectory(SafeFileHandle parent, string name) =>
        OpenDirectory(parent, name, ReadInfo(parent).Volume, create: true);

    internal static void WriteProjectFile(SafeFileHandle parent, string name, byte[] bytes)
    {
        using var file = OpenRelative(parent, name, GenericWrite | GenericRead, FileShare.Read, directory: false, create: true);
        var info = ReadInfo(file);
        RequireVolume(info, ReadInfo(parent).Volume);
        RequireSingleFile(info);
        WriteVerified(file, bytes);
    }

    internal T PublishProject<T>(string name, Action<SafeFileHandle, string> prepare, Func<string, T> reopen,
        CancellationToken token, Action? beforePublish)
    {
        ValidateRoot();
        ValidateSegment(name);
        if (Inspect(name) is not null) throw new WorkspaceConflictException("The project name is already occupied.");
        token.ThrowIfCancellationRequested();
        var staging = $".wk-new-{Guid.NewGuid():N}";
        var destination = Path.Combine(RootPath, name);
        var stage = "creating staging";
        SafeFileHandle? candidate = null;
        try
        {
            // Sibling staging inherits from the selected parent, as the final directory would.
            candidate = OpenRelative(Handle, staging, Traverse | ReadAttributes | Delete, NoDeleteShare, true, create: true);
            var info = ReadInfo(candidate);
            RequireDirectory(info);
            RequireVolume(info, volume);
            var identity = info.Entry;
            stage = "preparing the project";
            prepare(candidate, Path.Combine(RootPath, staging));
            stage = "publishing the project";
            beforePublish?.Invoke();
            token.ThrowIfCancellationRequested();
            ValidateRoot();
            RenameHandle(candidate, null, name);
            stage = "reopening the published project";
            if (Inspect(name) != identity) throw new WorkspaceConflictException("The published directory identity differs.");
            return reopen(destination);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            PlatformNotSupportedException or OperationCanceledException or InvalidDataException)
        {
            var recovery = candidate is null ? null : TryPath(candidate);
            throw new NewProjectCreationException(stage, recovery is null ? [] : [recovery], error);
        }
        finally { candidate?.Dispose(); }
    }

    internal void Rename(string from, string to, ProjectFileSystem.Snapshot expected, CancellationToken token,
        ProjectFileSystem.WorkspaceEntry? expectedParent)
    {
        using var sourceParent = PinParent(from);
        using var targetParent = PinParent(to);
        VerifyParent(targetParent.Last, expectedParent);
        using var source = OpenRelative(sourceParent.Last, NameOf(from), (expected.Hash is null ? Traverse : GenericRead) |
            ReadAttributes | ReadControl | Delete, FileShare.Read);
        var before = CaptureHandle(source, token);
        if (before != expected) throw new WorkspaceConflictException("The source changed. Preview the operation again.");
        token.ThrowIfCancellationRequested();
        ValidateRoot();
        var security = ReadSecurity(source);
        var sameParent = ReadInfo(sourceParent.Last).Entry == ReadInfo(targetParent.Last).Entry;
        RenameHandle(source, sameParent ? null : targetParent.Last, NameOf(to));
        try
        {
            var actual = ReadInfo(source);
            if (!actual.IsDirectory) RequireSingleFile(actual);
            using var named = OpenRelative(targetParent.Last, NameOf(to), ReadAttributes, AllShares);
            var revision = actual.Revision(before.Hash);
            if (ReadInfo(named).Entry != actual.Entry || revision.Device != before.Device || revision.Inode != before.Inode ||
                revision.Kind != before.Kind || revision.Size != before.Size || revision.Modified != before.Modified ||
                !string.Equals(Path.GetFileName(Canonical(source)), NameOf(to), StringComparison.Ordinal))
                throw new IOException("The renamed object or spelling could not be verified.");
            if (DescribeSecurityDifferences(security, ReadSecurity(source)) is { } difference)
                throw new IOException("The renamed object's security descriptor changed. " + difference);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            throw new WorkspaceMutationException(from, to, error);
        }
    }

    private static void VerifyParent(SafeFileHandle parent, ProjectFileSystem.WorkspaceEntry? expected)
    {
        if (expected is not null && ReadInfo(parent).Entry != expected)
            throw new WorkspaceConflictException("The destination parent changed. Preview the operation again.");
    }

    private static void RenameHandle(SafeFileHandle source, SafeFileHandle? targetParent, string name)
    {
        ValidateSegment(name);
        var nameBytes = Encoding.Unicode.GetBytes(name);
        // FILE_RENAME_INFORMATION on x64: BOOLEAN, padding, HANDLE, ULONG, WCHAR[].
        var record = new byte[24 + nameBytes.Length];
        var handle = targetParent?.DangerousGetHandle() ?? 0;
        MemoryMarshal.Write(record.AsSpan(8), in handle);
        var length = nameBytes.Length;
        MemoryMarshal.Write(record.AsSpan(16), in length);
        nameBytes.CopyTo(record, 20);
        var status = SetRename(source, out _, record, (uint)record.Length, 10);
        GC.KeepAlive(targetParent);
        if (status < 0) throw NtError("Could not publish the NTFS name without overwrite", status);
    }

    private static string ParentOf(string path) => path.LastIndexOf('/') is var at && at >= 0 ? path[..at] : "";
    private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    private static void ValidateSegment(string name)
    {
        ProjectPaths.ValidateName(name);
        var stem = name.Split('.')[0].ToUpperInvariant();
        if (stem is "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
             stem[^1] is '¹' or '²' or '³'))
            throw new UnauthorizedAccessException("A Windows device name cannot be used as a workspace path.");
    }

    private static SafeFileHandle OpenRelative(SafeFileHandle parent, string name, uint access, FileShare sharing,
        bool? directory = null, bool create = false)
    {
        ValidateSegment(name);
        var rawName = Marshal.StringToHGlobalUni(name);
        var unicodePtr = Marshal.AllocHGlobal(Marshal.SizeOf<UnicodeString>());
        try
        {
            var length = checked((ushort)(name.Length * 2));
            Marshal.StructureToPtr(new UnicodeString(length, checked((ushort)(length + 2)), rawName), unicodePtr, false);
            var attributes = new ObjectAttributes
            {
                Length = Marshal.SizeOf<ObjectAttributes>(),
                Root = parent.DangerousGetHandle(),
                Name = unicodePtr,
                Flags = DontReparse | (CaseSensitive(parent) ? 0u : CaseInsensitive)
            };
            var options = SyncNonAlert | OpenReparse | (directory == true ? DirectoryOnly : directory == false ? NonDirectory : 0);
            var status = NtCreateFile(out var raw, access | Synchronize, ref attributes, out _, 0,
                create && directory == false ? (uint)FileAttributes.Normal : 0,
                (uint)sharing, create ? CreateExclusive : OpenExisting, options, 0, 0);
            GC.KeepAlive(parent);
            if (status < 0) throw NtError($"Could not {(create ? "create" : "open")} '{name}'", status);
            var handle = new SafeFileHandle(raw, true);
            if (create) return handle; // The caller owns the new object and reports failures after creation.
            try { _ = ReadInfo(handle); return handle; }
            catch { handle.Dispose(); throw; }
        }
        finally
        {
            Marshal.FreeHGlobal(unicodePtr);
            Marshal.FreeHGlobal(rawName);
        }
    }

    private static NativeInfo ReadInfo(SafeFileHandle handle)
    {
        if (!GetInformation(handle, out var info)) throw WinError("Could not read NTFS file identity");
        if (!GetBasic(handle, 0, out var basic, (uint)Marshal.SizeOf<BasicInfo>())) throw WinError("Could not read NTFS file state");
        if (((FileAttributes)info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 ||
            FileType(handle) != 1)
            throw new UnauthorizedAccessException("Reparse points and non-disk objects are unavailable in the workspace.");
        return new(info.Volume, ((ulong)info.IndexHigh << 32) | info.IndexLow, info.Links,
            ((long)info.SizeHigh << 32) | info.SizeLow, (FileAttributes)info.Attributes, basic);
    }

    private static void RequireDirectory(NativeInfo info)
    {
        if (!info.IsDirectory) throw new UnauthorizedAccessException("Expected an ordinary directory.");
    }

    private static void RequireSingleFile(NativeInfo info)
    {
        if (info.IsDirectory || info.Links != 1)
            throw new PlatformNotSupportedException("The operation requires an ordinary single-link file.");
    }

    private static void RequireVolume(NativeInfo info, uint expected)
    {
        if (info.Volume != expected) throw new PlatformNotSupportedException("The operation crosses an NTFS volume boundary.");
    }

    private static string Canonical(SafeFileHandle handle)
    {
        var buffer = new StringBuilder(32768);
        var count = FinalPath(handle, buffer, (uint)buffer.Capacity, 0);
        if (count == 0 || count >= buffer.Capacity) throw WinError("Could not verify the absolute NTFS path");
        var name = buffer.ToString();
        if (!name.StartsWith(@"\\?\", StringComparison.Ordinal) || name.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("The handle is outside the supported local namespace.");
        return name[4..];
    }

    private static string? TryPath(SafeFileHandle handle)
    {
        try { return Canonical(handle); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private static Exception NtError(string operation, int status) => Error(operation, (int)StatusToWin32(status));
    private static Exception WinError(string operation) => Error(operation, Marshal.GetLastPInvokeError());

    private static Exception Error(string action, int code)
    {
        var cause = new Win32Exception(code);
        var message = $"{action} ({code}: {cause.Message}).";
        return code switch
        {
            2 or 3 => new FileNotFoundException(message, cause),
            80 or 183 => new WorkspaceConflictException(message, cause),
            17 or 50 => new PlatformNotSupportedException(message, cause),
            5 or 267 or 1920 or 1921 or 4390 or 4392 or 4393 or 4394 => new UnauthorizedAccessException(message, cause),
            _ => new IOException(message, cause)
        };
    }

    private static void WriteVerified(SafeFileHandle handle, byte[] bytes)
    {
        RandomAccess.Write(handle, bytes, 0);
        RandomAccess.SetLength(handle, bytes.Length);
        RandomAccess.FlushToDisk(handle);
        if (RandomAccess.GetLength(handle) != bytes.Length ||
            HashStream(handle, bytes.Length, CancellationToken.None) != Convert.ToHexString(SHA256.HashData(bytes)))
            throw new IOException("The staged content could not be verified.");
    }

    public void Dispose() => root.Dispose();

    private sealed class DirectoryChain(SafeFileHandle? borrowed = null) : IDisposable
    {
        private readonly List<SafeFileHandle> owned = [];
        internal SafeFileHandle Last => owned.Count == 0 ? borrowed! : owned[^1];
        internal void Add(SafeFileHandle handle) => owned.Add(handle);
        public void Dispose()
        {
            for (var index = owned.Count - 1; index >= 0; index--) owned[index].Dispose();
        }
    }

    private readonly record struct NativeInfo(uint Volume, ulong Index, uint Links, long Length, FileAttributes Attributes, BasicInfo Basic)
    {
        internal bool IsDirectory => Attributes.HasFlag(FileAttributes.Directory);
        internal ProjectFileSystem.WorkspaceEntry Entry => new(unchecked((int)Volume), Index, IsDirectory);
        internal ProjectFileSystem.Snapshot Revision(string? hash) => new(Entry.Device, Index, IsDirectory ? 0x4000 : 0x8000,
            Length, Basic.LastWrite, 0, Basic.Change, 0, hash);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct UnicodeString(ushort Length, ushort MaximumLength, nint Buffer);
    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes { internal int Length; internal nint Root, Name; internal uint Flags; internal nint Security, Quality; }
    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatus { internal nint Status, Information; }
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        internal uint Attributes, CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh,
            Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo { internal long Creation, LastAccess, LastWrite, Change; internal uint Attributes; }

    [DllImport("ntdll.dll")]
    private static extern int NtCreateFile(out nint handle, uint access, ref ObjectAttributes attributes, out IoStatus io,
        nint allocation, uint flags, uint share, uint disposition, uint options, nint ea, uint eaLength);
    [DllImport("ntdll.dll", EntryPoint = "NtSetInformationFile")]
    private static extern int SetRename(SafeFileHandle file, out IoStatus io, byte[] information, uint size, int informationClass);
    [DllImport("ntdll.dll", EntryPoint = "NtQueryInformationFile")]
    private static extern int QueryUInt32(SafeFileHandle file, out IoStatus io, out uint flags, uint size, int informationClass);
    [DllImport("ntdll.dll", EntryPoint = "RtlNtStatusToDosError")]
    private static extern uint StatusToWin32(int status);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandle", SetLastError = true)]
    private static extern bool GetInformation(SafeFileHandle handle, out FileInformation info);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    private static extern bool GetBasic(SafeFileHandle handle, int infoClass, out BasicInfo info, uint size);
    [DllImport("kernel32.dll", EntryPoint = "GetFileType", SetLastError = true)]
    private static extern uint FileType(SafeFileHandle handle);
    internal string Trash(string source, ProjectFileSystem.Snapshot expected, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ValidateRoot();
        var actual = Capture(source, token, external: false);
        if (actual != expected)
            throw new WorkspaceConflictException("The source changed. Preview moving it to Recycle Bin again.");
        var fullPath = Path.Combine(RootPath, source.Replace('/', Path.DirectorySeparatorChar));
        var op = new ShFileOpStruct
        {
            Func = 3, // FO_DELETE
            From = fullPath + "\0\0",
            Flags = 0x0040 | 0x0010 | 0x0004 | 0x0400 // FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI
        };
        var result = SHFileOperation(ref op);
        if (result != 0 || op.AnyOperationsAborted)
            throw new IOException($"Could not move '{source}' to the Windows Recycle Bin (Shell error {result}).");
        return "Recycle Bin";
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        internal nint Hwnd;
        internal uint Func;
        [MarshalAs(UnmanagedType.LPWStr)] internal string From;
        [MarshalAs(UnmanagedType.LPWStr)] internal string? To;
        internal ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] internal bool AnyOperationsAborted;
        internal nint NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] internal string? ProgressTitle;
    }

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOpStruct fileOp);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint FinalPath(SafeFileHandle handle, StringBuilder path, uint size, uint flags);
}
