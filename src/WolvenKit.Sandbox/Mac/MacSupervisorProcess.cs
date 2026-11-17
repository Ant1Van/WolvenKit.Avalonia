using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WolvenKit.Application;

namespace WolvenKit.Sandbox.Mac;

internal sealed class MacSupervisorProcess
{
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";
    private const int CloseOnExec = 0x01000000;
    private const short SpawnCloseOnExecDefault = 0x4000;
    private const int Interrupted = 4;
    private const int GetStatusFlags = 3;
    private const int NonBlocking = 4;

    private readonly SafeFileHandle life;
    private readonly TaskCompletionSource<WorkerIdentity> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal readonly record struct WorkerIdentity(int Pid, ulong StartSeconds, ulong StartMicroseconds);

    private MacSupervisorProcess(int pid, SafeFileHandle life, FileStream status,
        FileStream input, FileStream output, FileStream diagnostics)
    {
        Pid = pid;
        this.life = life;
        Input = input;
        Output = output;
        Diagnostics = diagnostics;
        Completion = ObserveAsync(status);
    }

    internal int Pid { get; }
    internal FileStream Input { get; }
    internal FileStream Output { get; }
    internal FileStream Diagnostics { get; }
    internal Task<WorkerIdentity> Ready => ready.Task;
    internal Task<SandboxExit> Completion { get; }

    internal void Stop() => life.Dispose();

    internal async Task DisposeFailedStartupAsync()
    {
        Stop();
        try
        {
            await Completion.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        catch (TimeoutException error)
        {
            throw new WorkerSandboxException(SandboxFailureReason.CleanupFailed,
                "The macOS supervisor did not exit during startup cleanup.", error);
        }
        finally
        {
            Input.Dispose();
            Output.Dispose();
            Diagnostics.Dispose();
        }
    }

    internal static MacSupervisorProcess Start(string path, ProcessStartInfo worker)
    {
        using var life = new DescriptorPipe();
        using var status = new DescriptorPipe();
        using var input = new DescriptorPipe();
        using var output = new DescriptorPipe();
        using var diagnostics = new DescriptorPipe();
        int[] sources = [input.ReadFd, output.WriteFd, diagnostics.WriteFd, life.ReadFd, status.WriteFd];
        var stderrFlags = Fcntl(2, GetStatusFlags);
        var observe = stderrFlags >= 0 && (stderrFlags & NonBlocking) != 0;
        // The service descriptors are above every source so dup2 actions cannot clobber a source.
        var firstServiceFd = checked(sources.Max() + 1);
        int[] targets = [0, 1, 2, firstServiceFd, firstServiceFd + 1];
        var observerFd = observe ? firstServiceFd + 2 : -1;
        using var args = new UnixStrings([path, worker.WorkingDirectory, .. worker.ArgumentList.Skip(1),
            targets[3].ToString(CultureInfo.InvariantCulture),
            targets[4].ToString(CultureInfo.InvariantCulture),
            observerFd.ToString(CultureInfo.InvariantCulture)]);
        using var env = new UnixStrings(worker.Environment.Select(pair => $"{pair.Key}={pair.Value}"));
        Check(SpawnAttributesInit(out var attributes));
        try
        {
            Check(SpawnSetFlags(ref attributes, SpawnCloseOnExecDefault));
            Check(SpawnActionsInit(out var actions));
            try
            {
                // The external test observer may supply its own nonblocking stderr.
                if (observe)
                    Check(SpawnDup(ref actions, 2, observerFd));
                for (var i = 0; i < sources.Length; i++)
                    Check(SpawnDup(ref actions, sources[i], targets[i]));

                var statusStream = new FileStream(status.Read, FileAccess.Read);
                FileStream? inputStream = null, outputStream = null, errorStream = null;
                try
                {
                    inputStream = new FileStream(input.Write, FileAccess.Write);
                    outputStream = new FileStream(output.Read, FileAccess.Read);
                    errorStream = new FileStream(diagnostics.Read, FileAccess.Read);
                    Check(Spawn(out var pid, path, ref actions, ref attributes, args.Pointers, env.Pointers));
                    return new(pid, life.TakeWrite(), status.TakeRead(statusStream),
                        input.TakeWrite(inputStream), output.TakeRead(outputStream), diagnostics.TakeRead(errorStream));
                }
                catch
                {
                    statusStream.Dispose();
                    inputStream?.Dispose();
                    outputStream?.Dispose();
                    errorStream?.Dispose();
                    throw;
                }
            }
            finally { SpawnActionsDestroy(ref actions); }
        }
        finally { SpawnAttributesDestroy(ref attributes); }
    }

    private async Task<SandboxExit> ObserveAsync(FileStream status)
    {
        WorkerIdentity identity = default;
        int? workerStatus = null;
        var startupCleaned = false;
        Exception? failure = null;
        try
        {
            using (status)
            {
                var start = await ReadRecordAsync(status).ConfigureAwait(false);
                if (start is ["ready", var pidText, var secText, var usecText] &&
                    int.TryParse(pidText, NumberStyles.None, CultureInfo.InvariantCulture, out var pid) && pid > 1 &&
                    ulong.TryParse(secText, NumberStyles.None, CultureInfo.InvariantCulture, out var sec) && sec > 0 &&
                    ulong.TryParse(usecText, NumberStyles.None, CultureInfo.InvariantCulture, out var usec) && usec < 1_000_000)
                {
                    identity = new(pid, sec, usec);
                    ready.TrySetResult(identity);
                }
                else
                {
                    startupCleaned = start is ["not-started"] ||
                        TryReadExit(start, "startup-reaped", null, out _);
                    if (start is ["error", var errno] && int.TryParse(errno, out var error))
                    {
                        startupCleaned = true;
                        failure = new Win32Exception(error);
                    }
                    else
                        failure = new InvalidDataException("The supervisor did not report a valid Worker identity.");
                }

                if (identity.Pid != 0)
                {
                    var exit = await ReadRecordAsync(status).ConfigureAwait(false);
                    if (!TryReadExit(exit, "reaped", identity.Pid, out var waitStatus))
                        throw new InvalidDataException("The supervisor did not confirm reaping the Worker.");
                    workerStatus = waitStatus;
                }
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or Win32Exception)
        {
            failure = error;
        }
        finally
        {
            Stop();
        }

        var (waited, supervisorStatus) = await Task.Run(WaitForSupervisor).ConfigureAwait(false);

        if (identity.Pid == 0)
            ready.TrySetException(new WorkerSandboxException(SandboxFailureReason.SetupFailed,
                "The macOS supervisor failed before confirming Worker startup.", failure));

        if (waited == Pid && supervisorStatus == 0 && startupCleaned)
            return new(2);
        if (waited != Pid || supervisorStatus != 0 || workerStatus is not { } rawStatus)
            throw new WorkerSandboxException(SandboxFailureReason.CleanupFailed,
                $"The macOS supervisor could not confirm cleanup (supervisor={Pid}, waitpid={waited}, status={supervisorStatus}).", failure);

        var signal = rawStatus & 0x7f;
        return new(signal == 0 ? rawStatus >> 8 : 128 + signal);
    }

    private (int Pid, int Status) WaitForSupervisor()
    {
        int waited;
        int status;
        do
        {
            waited = WaitPid(Pid, out status, 0);
        } while (waited < 0 && Marshal.GetLastPInvokeError() == Interrupted);
        return (waited, status);
    }

    private static bool TryReadExit(string[] fields, string kind, int? expectedPid, out int status)
    {
        status = -1;
        return fields is [var record, var reaped, var raw] && record == kind &&
            int.TryParse(reaped, out var pid) && pid > 1 && (expectedPid is null || expectedPid == pid) &&
            int.TryParse(raw, out status) && status is >= 0 and <= ushort.MaxValue && (status & 0x7f) != 0x7f;
    }

    private static async Task<string[]> ReadRecordAsync(Stream status)
    {
        var bytes = new byte[128];
        for (var length = 0; length < bytes.Length; length++)
        {
            if (await status.ReadAsync(bytes.AsMemory(length, 1)).ConfigureAwait(false) == 0)
                throw new EndOfStreamException("The macOS supervisor closed its status channel.");
            if (bytes[length] == (byte)'\n')
                return System.Text.Encoding.ASCII.GetString(bytes, 0, length).Split(' ');
        }
        throw new InvalidDataException("The macOS supervisor status record exceeds its limit.");
    }

    private static void Check(int error)
    {
        if (error != 0)
            throw new Win32Exception(error);
    }

    private sealed class DescriptorPipe : IDisposable
    {
        internal DescriptorPipe()
        {
            int[] descriptors = new int[2];
            if (Pipe2(descriptors, CloseOnExec) != 0)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            read = new SafeFileHandle(descriptors[0], ownsHandle: true);
            write = new SafeFileHandle(descriptors[1], ownsHandle: true);
        }

        private SafeFileHandle? read;
        private SafeFileHandle? write;
        internal SafeFileHandle Read => read!;
        internal SafeFileHandle Write => write!;
        internal int ReadFd => Read.DangerousGetHandle().ToInt32();
        internal int WriteFd => Write.DangerousGetHandle().ToInt32();

        internal FileStream TakeRead(FileStream stream)
        {
            read = null;
            return stream;
        }

        internal FileStream TakeWrite(FileStream stream)
        {
            TakeWrite();
            return stream;
        }

        internal SafeFileHandle TakeWrite()
        {
            var handle = Write;
            write = null;
            return handle;
        }

        public void Dispose()
        {
            read?.Dispose();
            write?.Dispose();
        }
    }

    private sealed class UnixStrings : IDisposable
    {
        internal UnixStrings(IEnumerable<string> values)
        {
            Pointers = values.Select(Marshal.StringToCoTaskMemUTF8).Append(IntPtr.Zero).ToArray();
        }

        internal IntPtr[] Pointers { get; }

        public void Dispose()
        {
            foreach (var pointer in Pointers)
                Marshal.FreeCoTaskMem(pointer);
        }
    }

    [DllImport(LibSystem, EntryPoint = "fcntl")]
    private static extern int Fcntl(int fd, int command);

    [DllImport(LibSystem, EntryPoint = "pipe2", SetLastError = true)]
    private static extern int Pipe2([Out] int[] pipe, int flags);

    [DllImport(LibSystem, EntryPoint = "posix_spawnattr_init")]
    private static extern int SpawnAttributesInit(out IntPtr attributes);

    [DllImport(LibSystem, EntryPoint = "posix_spawnattr_setflags")]
    private static extern int SpawnSetFlags(ref IntPtr attributes, short flags);

    [DllImport(LibSystem, EntryPoint = "posix_spawnattr_destroy")]
    private static extern int SpawnAttributesDestroy(ref IntPtr attributes);

    [DllImport(LibSystem, EntryPoint = "posix_spawn_file_actions_init")]
    private static extern int SpawnActionsInit(out IntPtr actions);

    [DllImport(LibSystem, EntryPoint = "posix_spawn_file_actions_adddup2")]
    private static extern int SpawnDup(ref IntPtr actions, int source, int target);

    [DllImport(LibSystem, EntryPoint = "posix_spawn_file_actions_destroy")]
    private static extern int SpawnActionsDestroy(ref IntPtr actions);

    [DllImport(LibSystem, EntryPoint = "posix_spawn")]
    private static extern int Spawn(out int pid, [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        ref IntPtr actions, ref IntPtr attributes, IntPtr[] args, IntPtr[] environment);

    [DllImport(LibSystem, EntryPoint = "waitpid", SetLastError = true)]
    private static extern int WaitPid(int pid, out int status, int flags);
}
