using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WolvenKit.Application;
using static WolvenKit.Sandbox.Windows.WindowsSandboxNative;

[SupportedOSPlatform("windows")]
internal static class W3NativeDiagnostics
{
    internal const int BootstrapExitCode = 37;
    internal const int FailFastExitCode = unchecked((int)0xC0000602);
    private const string Kernel = "kernel32.dll";
    private const string Winsock = "ws2_32.dll";

    internal sealed record SocketResult(string Family, string Type, int Error);
    internal sealed record WinsockResult(bool ModuleWasLoaded, int Startup, ushort? Version, SocketResult[] Sockets);
    internal sealed record DescendantStart(int? Pid, int? Error);

    internal static WinsockResult ProbeWinsock()
    {
        var wasLoaded = GetModuleHandleW(Winsock) != IntPtr.Zero;
        // WSADATA is 408 bytes on Windows x64. Only wVersion is read.
        var data = Marshal.AllocHGlobal(408);
        try
        {
            var startup = WSAStartup(0x0202, data);
            if (startup != 0)
                return new(wasLoaded, startup, null, []);
            try
            {
                var version = unchecked((ushort)Marshal.ReadInt16(data));
                return new(wasLoaded, startup, version,
                [
                    ProbeSocket(2, 1, 6, "IPv4", "TCP"),
                    ProbeSocket(23, 1, 6, "IPv6", "TCP"),
                    ProbeSocket(2, 2, 17, "IPv4", "UDP"),
                    ProbeSocket(23, 2, 17, "IPv6", "UDP")
                ]);
            }
            finally { WSACleanup(); }
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    private static SocketResult ProbeSocket(int family, int type, int protocol, string familyName, string typeName)
    {
        var socket = WSASocketW(family, type, protocol, IntPtr.Zero, 0, 0x80); // WSA_FLAG_NO_HANDLE_INHERIT
        var error = socket == new IntPtr(-1) ? WSAGetLastError() : 0;
        if (socket != new IntPtr(-1))
            closesocket(socket);
        return new(familyName, typeName, error);
    }

    internal static void ReportProcessPolicies(string label)
    {
        var current = GetCurrentProcess();
        var queried = IsInAnyJob(current, IntPtr.Zero, out var inJob);
        var error = Marshal.GetLastPInvokeError();
        Console.Error.WriteLine(queried ? $"{label} in a Job: {inJob}." : $"{label} Job membership query: Win32 {error}.");
        foreach (var (kind, name) in new[]
        {
            (1, "ASLR"), (2, "DynamicCode"), (3, "StrictHandle"), (4, "SystemCallDisable"),
            (6, "ExtensionPointDisable"), (7, "ControlFlowGuard"), (8, "Signature"),
            (10, "ImageLoad"), (11, "SystemCallFilter"), (13, "ChildProcess"), (15, "UserShadowStack")
        })
        {
            var success = GetProcessMitigationPolicy(current, kind, out var flags, (UIntPtr)sizeof(uint));
            error = Marshal.GetLastPInvokeError();
            if (success && kind == 13)
                Console.Error.WriteLine($"{label} ChildProcess: flags=0x{flags:X8}; NoChildProcessCreation={(flags & 1) != 0}.");
            else
                Console.Error.WriteLine(success ? $"{label} {name}: flags=0x{flags:X8}." : $"{label} {name}: Win32 {error}.");
        }
    }

    internal static void ReportRuntimeAccess(string image, string directory)
    {
        ReportAccess("staging parent traversal", Directory.GetParent(directory)!.FullName, 0x20, 0x02000000);
        ReportAccess("runtime directory traversal", directory, 0x20, 0x02000000);
        ReportAccess(Path.GetFileName(image), image, 0xA1, 0);
        foreach (var file in new[] { "hostfxr.dll", "hostpolicy.dll", "coreclr.dll", "clrjit.dll" })
            ReportAccess(file, Path.Combine(directory, file), 0xA1, 0);
        var current = Path.TrimEndingDirectorySeparator(Environment.CurrentDirectory);
        var staged = Path.TrimEndingDirectorySeparator(directory);
        Console.Error.WriteLine($"AppContainer inherited current directory matches the staged runtime: " +
            $"{string.Equals(current, staged, StringComparison.OrdinalIgnoreCase)}.");
    }

    private static void ReportAccess(string name, string path, uint access, uint flags)
    {
        using var handle = CreateFileW(path, access, 7, IntPtr.Zero, 3, flags, IntPtr.Zero);
        var error = Marshal.GetLastPInvokeError();
        Console.Error.WriteLine(handle.IsInvalid
            ? $"AppContainer access {name} (0x{access:X}): Win32 {error}."
            : $"AppContainer access {name} (0x{access:X}): granted.");
    }

    internal static async Task<int> ProbeDescendantAsync(Stream input, Stream output, string image, string directory)
    {
        const uint flags = 0x08000004; // CREATE_NO_WINDOW and CREATE_SUSPENDED.
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        var command = new StringBuilder($"\"{image}\" --w3-descendant-bootstrap");
        Console.Error.WriteLine($"CreateProcessW: image={Path.GetFileName(image)}; argv=--w3-descendant-bootstrap; " +
            $"cwd=staged-runtime; flags=0x{flags:X8}; inheritHandles=false; environment=inherited; attributes=none.");
        var created = CreateDescendant(image, command, IntPtr.Zero, IntPtr.Zero, false, flags,
            IntPtr.Zero, directory, ref startup, out var result);
        var error = Marshal.GetLastPInvokeError();
        if (!created)
        {
            await FrameProtocol.WriteAsync(output, new DescendantStart(null, error), CancellationToken.None);
            return 2;
        }

        using var process = new SafeProcessHandle(result.Process, ownsHandle: true);
        using var thread = new SafeFileHandle(result.Thread, ownsHandle: true);
        try
        {
            await FrameProtocol.WriteAsync(output, new DescendantStart(result.ProcessId, null), CancellationToken.None);
            if (await FrameProtocol.ReadAsync<string>(input, CancellationToken.None) != "resume")
                return 1;
            var previous = ResumeThread(thread);
            Check(previous != uint.MaxValue, "ResumeThread (native descendant)");
            if (previous != 1)
                throw new InvalidOperationException($"Unexpected native descendant suspend count {previous}.");
            var wait = WaitForSingleObject(process, 5000);
            if (wait == 258)
                throw new Win32Exception(258, "Native descendant CLR bootstrap timed out.");
            Check(wait == 0, "WaitForSingleObject (native descendant)");
            Check(GetExitCodeProcess(process, out var exit), "GetExitCodeProcess (native descendant)");
            await FrameProtocol.WriteAsync(output, unchecked((int)exit), CancellationToken.None);
            return 0;
        }
        finally
        {
            var state = WaitForSingleObject(process, 0);
            if (state == 258)
            {
                var terminated = TerminateProcess(process, 1);
                var terminateError = Marshal.GetLastPInvokeError();
                if (WaitForSingleObject(process, 5000) != 0)
                    throw new InvalidOperationException(terminated
                        ? "The terminated native descendant did not exit."
                        : $"Native descendant cleanup failed (Win32 {terminateError}).");
            }
            else
            {
                Check(state == 0, "Check native descendant cleanup");
            }
        }
    }

    internal static bool ArmCrashProbe()
    {
        const uint suppressDialogs = 0x3; // SEM_FAILCRITICALERRORS and SEM_NOGPFAULTERRORBOX.
        SetErrorMode(GetErrorMode() | suppressDialogs);
        var mode = GetErrorMode();
        var result = WerSetFlags(0x20); // WER_FAULT_REPORTING_NO_UI.
        Console.Error.WriteLine($"Crash probe: process error mode=0x{mode:X}; WerSetFlags=0x{result:X8}.");
        return (mode & suppressDialogs) == suppressDialogs && result == 0;
    }

    [DllImport(Kernel, ExactSpelling = true)]
    internal static extern void RaiseFailFastException(IntPtr record, IntPtr context, uint flags);

    [DllImport(Kernel, ExactSpelling = true)]
    private static extern uint GetErrorMode();

    [DllImport(Kernel, ExactSpelling = true)]
    private static extern uint SetErrorMode(uint mode);

    [DllImport(Kernel, ExactSpelling = true)]
    private static extern int WerSetFlags(uint flags);

    [DllImport(Kernel, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandleW(string name);

    [DllImport(Winsock, ExactSpelling = true)]
    private static extern int WSAStartup(ushort version, IntPtr data);

    [DllImport(Winsock, ExactSpelling = true)]
    private static extern int WSACleanup();

    [DllImport(Winsock, ExactSpelling = true)]
    private static extern IntPtr WSASocketW(int family, int type, int protocol, IntPtr protocolInfo, uint group, uint flags);

    [DllImport(Winsock, ExactSpelling = true)]
    private static extern int WSAGetLastError();

    [DllImport(Winsock, ExactSpelling = true)]
    private static extern int closesocket(IntPtr socket);

    [DllImport(Kernel, EntryPoint = "IsProcessInJob", SetLastError = true, ExactSpelling = true)]
    private static extern bool IsInAnyJob(IntPtr process, IntPtr job, out bool result);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    private static extern bool GetProcessMitigationPolicy(IntPtr process, int policy, out uint flags, UIntPtr size);

    [DllImport(Kernel, CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport(Kernel, EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool CreateDescendant(string image, StringBuilder command, IntPtr processAttributes,
        IntPtr threadAttributes, bool inherit, uint flags, IntPtr environment, string directory,
        ref StartupInfo startup, out ProcessInformation result);

    [DllImport(Kernel, SetLastError = true, ExactSpelling = true)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);
}
