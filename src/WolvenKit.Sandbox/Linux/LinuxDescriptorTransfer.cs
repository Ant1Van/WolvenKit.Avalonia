using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WolvenKit.Application;

namespace WolvenKit.Sandbox.Linux;

internal sealed class LinuxDescriptorTransfer : IDisposable
{
    private readonly IntPtr library;
    private readonly Spawn spawn;
    private readonly OpenFile openSelected;
    private readonly OpenPid openPid;
    private readonly Stop stopPid;
    private readonly Stop stopChild;
    private readonly Poll poll;
    private readonly SameFile sameFile;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Spawn([MarshalAs(UnmanagedType.LPUTF8Str)] string executable, IntPtr argv, IntPtr env,
        int input, int output, int error, int status, int archive, out int pid);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int OpenFile([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out int fd);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int OpenPid(int pid, out int fd);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Stop(int descriptor);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Poll(int pid, out int exited, out int code);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SameFile([MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string other, out int same);

    internal LinuxDescriptorTransfer(string path)
    {
        library = NativeLibrary.Load(path);
        try
        {
            spawn = Export<Spawn>("WK_SpawnSandbox");
            openSelected = Export<OpenFile>("WK_OpenSelected");
            openPid = Export<OpenPid>("WK_OpenPidfd");
            stopPid = Export<Stop>("WK_StopPidfd");
            stopChild = Export<Stop>("WK_StopUnobservedChild");
            poll = Export<Poll>("WK_PollSandbox");
            sameFile = Export<SameFile>("WK_MatchesFile");
        }
        catch
        {
            NativeLibrary.Free(library);
            throw;
        }
    }

    private T Export<T>(string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));

    internal SafeFileHandle OpenArchive(string path)
    {
        var result = openSelected(path, out var fd);
        Check(result, SandboxFailureReason.InvalidDeployment, "Could not pin a regular read-only archive descriptor");
        return Handle(fd);
    }

    internal int Start(string[] arguments, SafeFileHandle input, SafeFileHandle output,
        SafeFileHandle error, SafeFileHandle status, SafeFileHandle archive)
    {
        using var argv = new Utf8Vector(arguments);
        using var environment = new Utf8Vector([]);
        var result = spawn(BubblewrapPolicy.Executable, argv.Pointer, environment.Pointer,
            Fd(input), Fd(output), Fd(error), Fd(status), Fd(archive), out var pid);
        Check(result, SandboxFailureReason.SetupFailed, "Could not launch Bubblewrap");
        return pid;
    }

    internal SafeFileHandle PinProcess(int pid)
    {
        var result = openPid(pid, out var fd);
        Check(result, SandboxFailureReason.IdentityLost, "Could not pin the Linux process identity");
        return Handle(fd);
    }

    internal void StopProcess(SafeFileHandle fd)
    {
        var result = stopPid(Fd(fd));
        if (result != 3) // ESRCH means the pinned process has already exited.
            Check(result, SandboxFailureReason.CleanupFailed, "Could not stop the pinned Linux process");
    }

    internal void StopUnobservedChild(int pid) =>
        Check(stopChild(pid), SandboxFailureReason.CleanupFailed, "Could not stop a partially started Linux supervisor");

    internal SandboxExit? PollExit(int pid)
    {
        var result = poll(pid, out var exited, out var code);
        Check(result, SandboxFailureReason.CleanupFailed, "Could not reap the Linux sandbox supervisor");
        return exited != 0 ? new(code) : null;
    }

    internal bool MatchesFile(string path, string other)
    {
        var result = sameFile(path, other, out var same);
        if (result is 2 or 3) // ENOENT and ESRCH can be observed while exec or exit is in flight.
            return false;
        Check(result, SandboxFailureReason.IdentityLost, "Could not verify Linux file identity");
        return same != 0;
    }

    private static void Check(int error, SandboxFailureReason reason, string message)
    {
        if (error != 0)
            throw new WorkerSandboxException(reason, $"{message} (errno {error}).");
    }

    internal static SafeFileHandle Handle(int fd) => new((IntPtr)fd, ownsHandle: true);
    private static int Fd(SafeFileHandle fd) => fd.DangerousGetHandle().ToInt32();

    public void Dispose() => NativeLibrary.Free(library);

    private sealed class Utf8Vector : IDisposable
    {
        private readonly IntPtr[] strings;
        internal IntPtr Pointer { get; }

        internal Utf8Vector(string[] items)
        {
            strings = new IntPtr[items.Length + 1];
            Pointer = Marshal.AllocHGlobal(strings.Length * IntPtr.Size);
            try
            {
                for (var index = 0; index < items.Length; index++)
                    strings[index] = Marshal.StringToCoTaskMemUTF8(items[index]);
                Marshal.Copy(strings, 0, Pointer, strings.Length);
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            foreach (var item in strings)
                Marshal.FreeCoTaskMem(item);
            Marshal.FreeHGlobal(Pointer);
        }
    }
}

internal sealed class LinuxPipe : IDisposable
{
    [DllImport("libc", EntryPoint = "pipe2", SetLastError = true)]
    private static extern int Pipe2([Out] int[] descriptors, int flags);

    private SafeFileHandle? read;
    private SafeFileHandle? write;

    internal LinuxPipe()
    {
        var descriptors = new int[2];
        if (Pipe2(descriptors, 0x80000) != 0) // Linux O_CLOEXEC
            throw new WorkerSandboxException(SandboxFailureReason.SetupFailed, "Could not open a close-on-exec sandbox pipe.");
        read = LinuxDescriptorTransfer.Handle(descriptors[0]);
        write = LinuxDescriptorTransfer.Handle(descriptors[1]);
    }

    internal SafeFileHandle Read => read!;
    internal SafeFileHandle Write => write!;

    internal FileStream TakeRead()
    {
        var stream = new FileStream(Read, FileAccess.Read);
        read = null;
        return stream;
    }

    internal FileStream TakeWrite()
    {
        var stream = new FileStream(Write, FileAccess.Write);
        write = null;
        return stream;
    }

    public void Dispose()
    {
        read?.Dispose();
        write?.Dispose();
    }
}
