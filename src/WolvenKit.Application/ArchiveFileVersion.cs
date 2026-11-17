using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace WolvenKit.Application;

internal static class ArchiveFileVersion
{
    private const string Darwin = "/usr/lib/libSystem.B.dylib";
    internal static bool SupportsNativeVersion => OperatingSystem.IsMacOS() &&
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    internal static FileStream? OpenLocalRegularFile(string path)
    {
        if (!SupportsNativeVersion) return null;
        const int noFollowNonBlockingCloseOnExec = 0x0100 | 0x0004 | 0x01000000;
        var descriptor = Open(path, noFollowNonBlockingCloseOnExec);
        if (descriptor < 0) return null;
        var handle = new SafeFileHandle(descriptor, ownsHandle: true);
        try
        {
            if (ReadHandleStat(handle, out var stat) != 0 || (stat.Mode & 0xf000) != 0x8000 ||
                ReadFileSystem(handle, out var volume) != 0 || volume.Name != 0x73667061) // "apfs" in little endian.
                return null;
            var stream = new FileStream(handle, FileAccess.Read);
            handle = null!;
            return stream;
        }
        finally { handle?.Dispose(); }
    }

    internal static bool Matches(string path, FileStream handle, string expected) =>
        ReadHandleStat(handle.SafeFileHandle, out var stat) == 0 && Version(stat) == expected && Read(path) == expected;

    private static string Version(DarwinStat stat) => FormattableString.Invariant(
        $"{stat.Device}:{stat.Inode}:{stat.Size}:{stat.Modified}:{stat.ModifiedNanoseconds}:{stat.Changed}:{stat.ChangedNanoseconds}");

    public static string Read(string path)
    {
        if (SupportsNativeVersion)
        {
            if (ReadDarwinStat(path, out var stat) != 0)
                throw new FileNotFoundException("The archive metadata is unavailable.", path);
            if ((stat.Mode & 0xf000) != 0x8000)
                throw new InvalidDataException("The archive must be a regular file, without symbolic links.");
            return Version(stat);
        }

        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("The archive file is missing.", path);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The archive must be a regular file, without reparse points.");
        return $"{info.Length}:{info.LastWriteTimeUtc.Ticks}:{info.CreationTimeUtc.Ticks}";
    }

    // Darwin ARM64 layout validated by the existing native project and sandbox file identity paths.
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct DarwinStat
    {
        [FieldOffset(0)] internal int Device;
        [FieldOffset(4)] internal ushort Mode;
        [FieldOffset(8)] internal ulong Inode;
        [FieldOffset(48)] internal long Modified;
        [FieldOffset(56)] internal long ModifiedNanoseconds;
        [FieldOffset(64)] internal long Changed;
        [FieldOffset(72)] internal long ChangedNanoseconds;
        [FieldOffset(96)] internal long Size;
    }

    [StructLayout(LayoutKind.Explicit, Size = 2168)]
    private struct DarwinStatFs
    {
        [FieldOffset(72)] internal uint Name;
    }

    [DllImport(Darwin, EntryPoint = "open")]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport(Darwin, EntryPoint = "fstat")]
    private static extern int ReadHandleStat(SafeFileHandle descriptor, out DarwinStat stat);

    [DllImport(Darwin, EntryPoint = "fstatfs")]
    private static extern int ReadFileSystem(SafeFileHandle descriptor, out DarwinStatFs stat);

    [DllImport(Darwin, EntryPoint = "lstat")]
    private static extern int ReadDarwinStat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out DarwinStat stat);
}
