using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using Microsoft.Win32.SafeHandles;

namespace WolvenKit.Projects;

[SupportedOSPlatform("windows")]
internal static class WindowsProjectFileAccess
{
    internal const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, Delete = 0x10000,
        ReadControl = 0x20000, WriteDac = 0x40000, ReadAttributes = 0x80;
    private const uint OpenExisting = 3, CreateNew = 1, OpenReparsePoint = 0x00200000,
        BackupSemantics = 0x02000000, SecuritySections = 7;

    internal static string ValidateLocalNtfsPath(string path)
    {
        var root = Path.GetPathRoot(path);
        if (root is not { Length: 3 } || !char.IsAsciiLetter(root[0]) || root[1..] != ":\\" ||
            path[root.Length..].Split('\\').Any(part => part.Length == 0 || part.Contains(':') || part.EndsWith('.') || part.EndsWith(' ')))
            throw new UnauthorizedAccessException("Windows replacement requires a normal local drive path.");
        var drive = new DriveInfo(root);
        if (drive.DriveType != DriveType.Fixed || !drive.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Windows replacement requires a local fixed NTFS volume.");
        return root;
    }

    internal static void PinDirectories(string directory, string root, List<SafeFileHandle> handles)
    {
        var parents = new Stack<string>();
        for (var current = directory; !current.Equals(root, StringComparison.OrdinalIgnoreCase);
            current = Path.GetDirectoryName(current) ?? throw new IOException("The project directory escaped its volume."))
            parents.Push(current);
        parents.Push(root);
        foreach (var parent in parents)
        {
            var handle = OpenFile(parent, ReadAttributes, FileShare.Read | FileShare.Write, BackupSemantics);
            handles.Add(handle);
            GetIdentity(handle, directory: true);
        }
    }

    internal static SafeFileHandle OpenFile(string path, uint access, FileShare sharing, uint flags = 0) =>
        CheckedHandle(CreateFile(path, access, (uint)sharing, IntPtr.Zero, OpenExisting, flags | OpenReparsePoint, IntPtr.Zero),
            "Could not open project file or directory");

    internal static SafeFileHandle CreateSecureFile(string path, byte[] security, uint access, FileShare sharing)
    {
        var pinned = GCHandle.Alloc(security, GCHandleType.Pinned);
        var pointer = Marshal.AllocHGlobal(Marshal.SizeOf<SecurityAttributes>());
        try
        {
            Marshal.StructureToPtr(new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                Descriptor = pinned.AddrOfPinnedObject()
            }, pointer, false);
            return CheckedHandle(CreateFile(path, access, (uint)sharing, pointer,
                CreateNew, OpenReparsePoint, IntPtr.Zero), "Could not create a secure project file");
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
            pinned.Free();
        }
    }

    private static SafeFileHandle CheckedHandle(SafeFileHandle handle, string message)
    {
        if (!handle.IsInvalid) return handle;
        var error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw NativeError(message, error);
    }

    internal static FileIdentity GetIdentity(SafeFileHandle handle, bool directory)
    {
        if (GetFileType(handle) != 1)
            throw new IOException("Project replacement requires disk files.");
        if (!GetFileInformationByHandle(handle, out var info))
            throw NativeError("Could not identify the project file", Marshal.GetLastPInvokeError());
        var attributes = (FileAttributes)info.Attributes;
        if (attributes.HasFlag(FileAttributes.ReparsePoint) || attributes.HasFlag(FileAttributes.Device) ||
            attributes.HasFlag(FileAttributes.Directory) != directory || (!directory && (info.Links != 1 || attributes.HasFlag(FileAttributes.ReadOnly))))
            throw new IOException("Project replacement requires ordinary files with one link and directories without reparse points.");
        return new(info.Volume, info.IndexHigh, info.IndexLow);
    }

    internal static FileIdentity? TryReadIdentity(SafeFileHandle handle) =>
        GetFileInformationByHandle(handle, out var info) ? new(info.Volume, info.IndexHigh, info.IndexLow) : null;

    internal static byte[] ReadSecurity(SafeFileHandle handle)
    {
        _ = GetKernelObjectSecurity(handle, SecuritySections, null, 0, out var length);
        var error = Marshal.GetLastPInvokeError();
        if (error != 122 || length is 0 or > 128 * 1024)
            throw NativeError("Could not determine the project security descriptor size", error);
        var descriptor = new byte[length];
        if (!GetKernelObjectSecurity(handle, SecuritySections, descriptor, length, out _))
            throw NativeError("Could not read the project security descriptor", Marshal.GetLastPInvokeError());
        return descriptor;
    }

    internal static string? DescribeSecurityDifferences(byte[] expected, byte[] actual)
    {
        const ControlFlags flags = ControlFlags.DiscretionaryAclPresent | ControlFlags.DiscretionaryAclProtected |
            ControlFlags.DiscretionaryAclAutoInherited | ControlFlags.DiscretionaryAclAutoInheritRequired |
            ControlFlags.DiscretionaryAclDefaulted;
        var a = new RawSecurityDescriptor(expected, 0);
        var b = new RawSecurityDescriptor(actual, 0);
        var differences = new List<string>();
        if (a.Owner != b.Owner) differences.Add($"owner {a.Owner} -> {b.Owner}");
        if (a.Group != b.Group) differences.Add($"group {a.Group} -> {b.Group}");
        if ((a.ControlFlags & flags) != (b.ControlFlags & flags))
            differences.Add($"DACL control flags {a.ControlFlags & flags} -> {b.ControlFlags & flags}");
        if (a.DiscretionaryAcl is not { } first || b.DiscretionaryAcl is not { } second)
        {
            if ((a.DiscretionaryAcl is null) != (b.DiscretionaryAcl is null))
                differences.Add($"DACL {(a.DiscretionaryAcl is null ? "null -> present" : "present -> null")}");
        }
        else if (!BinaryForm(first).AsSpan().SequenceEqual(BinaryForm(second)))
        {
            if (first.Revision != second.Revision) differences.Add($"DACL revision {first.Revision} -> {second.Revision}");
            if (first.Count != second.Count) differences.Add($"ACE count {first.Count} -> {second.Count}");
            var changedAces = 0;
            for (var i = 0; i < Math.Max(first.Count, second.Count); i++)
            {
                var oldAce = i < first.Count ? first[i] : null;
                var newAce = i < second.Count ? second[i] : null;
                if (oldAce is not null && newAce is not null && AceBytes(oldAce).AsSpan().SequenceEqual(AceBytes(newAce)))
                    continue;
                if (changedAces++ < 12)
                    differences.Add($"ACE[{i}] {DescribeAce(oldAce)} -> {DescribeAce(newAce)}");
            }
            if (changedAces > 12) differences.Add($"{changedAces - 12} more ACE differences");
            if (changedAces == 0 && first.Revision == second.Revision)
                differences.Add("DACL binary representation differs with identical ACEs and revision");
        }
        return differences.Count == 0 ? null : string.Join("; ", differences);
    }

    internal static byte[] BinaryForm(RawAcl acl)
    {
        var bytes = new byte[acl.BinaryLength];
        acl.GetBinaryForm(bytes, 0);
        return bytes;
    }

    private static byte[] AceBytes(GenericAce ace)
    {
        var bytes = new byte[ace.BinaryLength];
        ace.GetBinaryForm(bytes, 0);
        return bytes;
    }

    private static string DescribeAce(GenericAce? ace)
    {
        if (ace is null) return "absent";
        var access = ace is KnownAce known ? $", SID={known.SecurityIdentifier}, mask=0x{known.AccessMask:X8}" : "";
        var raw = AceBytes(ace);
        return $"[{ace.AceType}, flags={ace.AceFlags}{access}, binary={Convert.ToHexString(raw.AsSpan(0, Math.Min(96, raw.Length)))}]";
    }

    internal static void DeleteIfOwned(string path, FileIdentity expected)
    {
        using var handle = CreateFile(path, Delete | ReadAttributes, (uint)FileShare.Read, IntPtr.Zero,
            OpenExisting, OpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            if (error == 2) return;
            throw NativeError($"Could not clean up '{path}'", error);
        }
        if (GetIdentity(handle, directory: false) != expected)
            throw new IOException($"Cleanup refused because '{path}' changed identity.");
        DeleteOnClose(handle, path);
    }

    internal static void DeleteOnClose(SafeFileHandle handle, string path)
    {
        if (!SetFileInformationByHandle(handle, 4, refDelete: new FileDisposition { DeleteFile = 1 }, 1))
            throw NativeError($"Could not clean up '{path}'", Marshal.GetLastPInvokeError());
    }

    internal static IOException NativeError(string context, int error) =>
        new($"{context} (Win32 {error}).", new Win32Exception(error));

    internal readonly record struct FileIdentity(uint Volume, uint High, uint Low);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr Descriptor;
        public int InheritHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileDisposition { public byte DeleteFile; }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetFileType(SafeFileHandle handle);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass,
        in FileDisposition refDelete, uint size);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKernelObjectSecurity(SafeFileHandle handle, uint sections,
        [Out] byte[]? descriptor, uint length, out uint required);
}
