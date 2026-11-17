using System.Runtime.InteropServices;
using System.Text;
using WolvenKit.Application;

namespace WolvenKit.Sandbox.Mac;

internal static class MacProcessInspection
{
    [DllImport("/usr/lib/libproc.dylib", EntryPoint = "proc_pidinfo")]
    private static extern int ReadProcessInfo(int pid, int flavor, ulong arg, out DarwinProcessInfo info, int size);

    [StructLayout(LayoutKind.Explicit, Size = 136)]
    private struct DarwinProcessInfo
    {
        [FieldOffset(16)] internal int ParentPid;
        [FieldOffset(120)] internal ulong StartSeconds;
        [FieldOffset(128)] internal ulong StartMicroseconds;
    }

    internal static bool IsOwnedWorker(MacSupervisorProcess.WorkerIdentity worker, int parent) =>
        ReadProcessInfo(worker.Pid, 3 /* PROC_PIDTBSDINFO */, 0, out var info, 136) == 136 &&
        info.ParentPid == parent && info.StartSeconds == worker.StartSeconds &&
        info.StartMicroseconds == worker.StartMicroseconds;

    [DllImport("/usr/lib/libproc.dylib", EntryPoint = "proc_pidpath")]
    private static extern int ReadPath(int pid, [Out] byte[] buffer, uint size);

    [DllImport("/usr/lib/libproc.dylib", EntryPoint = "proc_listchildpids", SetLastError = true)]
    private static extern int ListChildren(int pid, [Out] int[] buffer, int size);

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "lstat")]
    private static extern int ReadStat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out DarwinStat stat);

    // Darwin ARM64 uses the 64-bit inode stat layout from sys/stat.h.
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct DarwinStat
    {
        [FieldOffset(0)] internal int Device;
        [FieldOffset(4)] internal ushort Mode;
        [FieldOffset(8)] internal ulong Inode;
    }

    internal static (int Device, ulong Inode) IdentifyRegularFile(string path)
    {
        if (ReadStat(path, out var stat) != 0 || (stat.Mode & 0xf000) != 0x8000)
            throw DeploymentValidator.Invalid("Sandbox file inputs must be existing regular files.");
        return (stat.Device, stat.Inode);
    }

    internal static string? ExecutablePath(int pid)
    {
        var buffer = new byte[4096];
        var length = ReadPath(pid, buffer, (uint)buffer.Length);
        return length > 0 ? Encoding.UTF8.GetString(buffer, 0, length) : null;
    }

    internal static int[] Children(int pid)
    {
        for (var capacity = 32; capacity <= 4096; capacity *= 2)
        {
            var buffer = new int[capacity];
            var count = ListChildren(pid, buffer, capacity * sizeof(int));
            if (count < 0 || (count == 0 && Marshal.GetLastPInvokeError() != 0))
                break;
            if (count < capacity)
                return buffer[..count];
        }
        throw new WorkerSandboxException(SandboxFailureReason.AccountingUnavailable,
            "Could not enumerate the worker's descendants.");
    }
}
