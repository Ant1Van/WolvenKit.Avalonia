using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using WolvenKit.Application;

[SupportedOSPlatform("windows")]
internal static partial class W3Probe
{
    private const string NativeCrashLibrary = "WolvenKit.DiagnosticCrash.dll";
    private const uint IllegalInstruction = W3CrashVerdict.IllegalInstruction;
    private const uint Breakpoint = 0x80000003;
    private const uint DebugContinue = 0x00010002;
    private const uint DebugExceptionNotHandled = 0x80010001;

    private static async Task CheckNativeCrashUnderDebuggerAsync(string image, IntPtr sid, CancellationToken token)
    {
        var options = new ProcessStartInfo(image)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            ArgumentList = { "--native-crash-host" }
        };
        using (var control = Process.Start(options) ?? throw new InvalidOperationException("Could not start the ordinary crash fixture."))
        {
            try
            {
                var input = control.StandardInput.BaseStream;
                var output = control.StandardOutput.BaseStream;
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(12));
                Require(await FrameProtocol.ReadAsync<string>(output, deadline.Token).WaitAsync(deadline.Token) == "ready",
                    "The ordinary crash fixture did not report readiness.");
                await ObserveCrashAsync(control.Id, input, output, deadline.Token);
                await control.WaitForExitAsync(deadline.Token);
                Require(unchecked((uint)control.ExitCode) == IllegalInstruction, $"Ordinary fixture exit was 0x{control.ExitCode:X8}.");
                Console.WriteLine("Ordinary control produced the expected unhandled native exception and exit.");
            }
            finally
            {
                if (!control.HasExited)
                {
                    try { control.Kill(); }
                    catch (InvalidOperationException) when (control.HasExited) { }
                    await control.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
            }
        }

        await using var worker = await StartReadyAsync(image, sid, "debugger-crash", token);
        RequireCandidateMembers(worker, "before debugger attachment");
        using var workerDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        workerDeadline.CancelAfter(TimeSpan.FromSeconds(15));
        await ObserveCrashAsync(worker.Info.HostWorkerProcessId, worker.Input, worker.Output, workerDeadline.Token);
        var exit = await worker.Completion.WaitAsync(workerDeadline.Token);
        Require(unchecked((uint)exit.ExitCode) == IllegalInstruction, $"Sandbox worker exit was 0x{exit.ExitCode:X8}.");
        while (worker.ReadJobPids().Length != 0)
            await Task.Delay(25, workerDeadline.Token);
        Console.WriteLine($"Native exception and OS exit 0x{IllegalInstruction:X8} verified with EOF and an empty owned Job.");
    }

    private static async Task ObserveCrashAsync(int pid, Stream input, Stream output, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var armed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observer = Task.Factory.StartNew(() =>
        {
            try { ObserveDebugEvents(pid, armed, stop.Token); }
            catch (Exception error)
            {
                armed.TrySetException(error);
                throw;
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            await armed.Task.WaitAsync(token);
            await FrameProtocol.WriteAsync(input, "crash", token).WaitAsync(token);
            await observer.WaitAsync(token);
            Require(await FrameProtocol.ReadAsync<string>(output, token).WaitAsync(token) is null,
                "The worker IPC stream did not reach EOF.");
        }
        finally
        {
            stop.Cancel();
            if (!observer.IsCompletedSuccessfully)
            {
                try { await observer.WaitAsync(TimeSpan.FromSeconds(2)); }
                catch (Exception) when (observer.IsCompleted || token.IsCancellationRequested) { }
            }
        }
    }

    private static void ObserveDebugEvents(int pid, TaskCompletionSource armed, CancellationToken token)
    {
        using var target = Process.GetProcessById(pid);
        _ = target.SafeHandle;
        if (!DebugActiveProcess((uint)pid))
            throw new ProbeBlockedException($"The ordinary broker could not attach to fixture PID {pid} (Win32 {Marshal.GetLastPInvokeError()}).");
        var ended = false;
        var firstChance = false;
        var secondChance = false;
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (!WaitForDebugEvent(out var item, 100))
                {
                    var error = Marshal.GetLastPInvokeError();
                    if (error is 121 or 258)
                        continue;
                    throw new Win32Exception(error, $"WaitForDebugEvent failed (Win32 {error}).");
                }
                var status = DebugContinue;
                var ready = false;
                var expectedPid = item.ProcessId == (uint)pid;
                if (item.Kind is 3 or 6 && item.FileHandle != IntPtr.Zero && item.FileHandle != new IntPtr(-1))
                    CloseHandle(item.FileHandle);
                if (item.Kind == 1)
                {
                    status = DebugExceptionNotHandled;
                    if (expectedPid && !armed.Task.IsCompleted && item.Value == Breakpoint && item.FirstChance != 0)
                    {
                        status = DebugContinue;
                        ready = true;
                    }
                    else if (expectedPid && armed.Task.IsCompletedSuccessfully && item.Value == IllegalInstruction)
                    {
                        Console.WriteLine($"Native debug exception: pid={pid}; thread={item.ThreadId}; status=0x{item.Value:X8}; firstChance={item.FirstChance != 0}.");
                        if (item.FirstChance != 0)
                            firstChance = true;
                        else if (firstChance)
                            secondChance = true;
                    }
                }
                if (!ContinueDebugEvent(item.ProcessId, item.ThreadId, status))
                {
                    var error = Marshal.GetLastPInvokeError();
                    throw new Win32Exception(error, $"ContinueDebugEvent failed (Win32 {error}).");
                }
                if (!expectedPid)
                    throw new InvalidDataException("A debug event was received for an unexpected process.");
                if (ready)
                    armed.TrySetResult();
                if (item.Kind == 5)
                {
                    ended = true;
                    Require(firstChance && secondChance && item.Value == IllegalInstruction,
                        $"The expected unhandled native exception and exit were not observed (exit 0x{item.Value:X8}).");
                    return;
                }
            }
        }
        finally
        {
            if (!ended)
            {
                try
                {
                    if (!target.HasExited)
                        target.Kill();
                    var cleanup = Stopwatch.StartNew();
                    while (cleanup.Elapsed < TimeSpan.FromSeconds(1) && WaitForDebugEvent(out var item, 100))
                    {
                        if (item.Kind is 3 or 6 && item.FileHandle != IntPtr.Zero && item.FileHandle != new IntPtr(-1))
                            CloseHandle(item.FileHandle);
                        if (!ContinueDebugEvent(item.ProcessId, item.ThreadId,
                                item.Kind == 1 ? DebugExceptionNotHandled : DebugContinue))
                            break;
                        if (item.Kind == 5)
                        {
                            ended = true;
                            break;
                        }
                    }
                }
                catch (Exception error) when (error is Win32Exception or InvalidOperationException)
                {
                    Console.Error.WriteLine($"Crash fixture cleanup: {error.Message}");
                }
                if (!ended && !DebugActiveProcessStop((uint)pid))
                    Console.Error.WriteLine($"Debugger detach from PID {pid} failed (Win32 {Marshal.GetLastPInvokeError()}).");
            }
        }
    }

    private static async Task<int> RunNativeCrashFixtureAsync(Stream input, Stream output, bool announceReady)
    {
        if (announceReady)
            await FrameProtocol.WriteAsync(output, "ready", CancellationToken.None);
        Require(await FrameProtocol.ReadAsync<string>(input, CancellationToken.None) == "crash", "Missing native crash signal.");
        return TriggerNativeCrash(LoadNativeCrashEntry(), 10_000);
    }

    private static IntPtr LoadNativeCrashEntry()
    {
        // The dedicated process owns the library until exit, including on a failed thread wait.
        var library = NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, NativeCrashLibrary));
        return NativeLibrary.GetExport(library, "WolvenKitCrashThread");
    }

    private static int TriggerNativeCrash(IntPtr entry, uint waitMilliseconds)
    {
        using var thread = CreateNativeFixtureThread(IntPtr.Zero, UIntPtr.Zero, entry, IntPtr.Zero, 0, out _);
        if (thread.IsInvalid)
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not create the native fixture thread.");
        var result = WaitForSingleObject(thread, waitMilliseconds);
        throw new InvalidDataException($"The native fault did not terminate the process (wait result {result}).");
    }

    [StructLayout(LayoutKind.Explicit, Size = 176)]
    private struct NativeDebugEvent
    {
        [FieldOffset(0)] internal uint Kind;
        [FieldOffset(4)] internal uint ProcessId;
        [FieldOffset(8)] internal uint ThreadId;
        [FieldOffset(16)] internal IntPtr FileHandle;
        [FieldOffset(16)] internal uint Value;
        [FieldOffset(168)] internal uint FirstChance;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DebugActiveProcess(uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DebugActiveProcessStop(uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WaitForDebugEvent(out NativeDebugEvent debugEvent, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ContinueDebugEvent(uint processId, uint threadId, uint continueStatus);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", EntryPoint = "CreateThread", SetLastError = true)]
    private static extern SafeFileHandle CreateNativeFixtureThread(IntPtr attributes, UIntPtr stackSize, IntPtr startAddress,
        IntPtr argument, uint flags, out uint threadId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeFileHandle thread, uint milliseconds);
}
