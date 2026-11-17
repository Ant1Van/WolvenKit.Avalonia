using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using WolvenKit.Application;
using WolvenKit.Sandbox.Windows;
using static WolvenKit.Sandbox.Windows.WindowsSandboxNative;

[SupportedOSPlatform("windows")]
internal static partial class W3Probe
{
    private const uint FailCriticalErrors = 0x1;
    private const uint WerAlwaysShowUi = 0x10;
    private const uint WerNoUi = 0x20;

    private sealed record CrashReadback(uint InitialErrorMode, uint ErrorMode, int InitialWerStatus,
        uint InitialWerFlags, int SetWerStatus, int ReadWerStatus, uint WerFlags, DateTimeOffset Utc)
    {
        internal bool Configured => InitialWerStatus == 0 && SetWerStatus == 0 && ReadWerStatus == 0 &&
            ErrorMode == (InitialErrorMode | FailCriticalErrors) &&
            WerFlags == ((InitialWerFlags & ~WerAlwaysShowUi) | WerNoUi);
    }

    private static async Task CheckUnattendedCrashAsync(string image, IntPtr sid, string packageSid, CancellationToken token)
    {
        var baseline = ReadVisibleWindows();
        if (baseline is null)
            throw new ProbeBlockedException("The supervisor could not enumerate its interactive desktop.");

        await using var worker = await StartReadyAsync(image, sid, "unattended-crash", token);
        var members = RequireCandidateMembers(worker, "before unattended fault");
        using var process = Bind(worker.Info.HostWorkerProcessId);
        Console.WriteLine($"Unattended fault: worker={process.Id}; startedUtc={process.StartTime.ToUniversalTime():O}; " +
            $"package={packageSid}; image={image}; utc={DateTimeOffset.UtcNow:O}.");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var reported = new HashSet<(IntPtr Window, int Pid)>();
        Task<CrashReadback?>? flagRead = null;
        Task<int>? pipeRead = null;
        var armed = false;
        var watchdog = false;
        var jobEmpty = false;
        var desktopClear = false;
        try
        {
            await FrameProtocol.WriteAsync(worker.Input, "crash", deadline.Token).WaitAsync(deadline.Token);
            flagRead = FrameProtocol.ReadAsync<CrashReadback>(worker.Output, CancellationToken.None);
            var readback = await flagRead.WaitAsync(deadline.Token)
                ?? throw new InvalidDataException("The worker closed IPC before reporting process-local crash flags.");
            Console.WriteLine($"Fault readback UTC={readback.Utc:O}; errorMode=0x{readback.InitialErrorMode:X}->0x{readback.ErrorMode:X}; " +
                $"WER flags=0x{readback.InitialWerFlags:X}->0x{readback.WerFlags:X}; initial=0x{readback.InitialWerStatus:X8}; " +
                $"set=0x{readback.SetWerStatus:X8}; read=0x{readback.ReadWerStatus:X8}.");
            armed = readback.Configured;
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            pipeRead = worker.Output.ReadAsync(new byte[1], CancellationToken.None).AsTask();
            while (!worker.Completion.IsCompleted || !pipeRead.IsCompleted || worker.ReadJobPids().Length != 0)
            {
                ObserveCrashWindows(worker, members, baseline, reported);
                await Task.Delay(100, deadline.Token);
            }
            jobEmpty = true;
            desktopClear = ObserveCrashWindows(worker, members, baseline, reported);
            for (var sample = 0; sample < 5; sample++)
            {
                await Task.Delay(200, token);
                desktopClear = ObserveCrashWindows(worker, members, baseline, reported) && desktopClear;
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !token.IsCancellationRequested && !jobEmpty)
        {
            watchdog = true;
            Console.WriteLine($"Unattended watchdog deadline: owned PIDs=[{string.Join(", ", worker.ReadJobPids())}]; utc={DateTimeOffset.UtcNow:O}.");
            ObserveCrashWindows(worker, members, baseline, reported);
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            try
            {
                await worker.TerminateAsync(cleanup.Token);
                jobEmpty = worker.ReadJobPids().Length == 0;
                if (flagRead is not null)
                {
                    try { await flagRead.WaitAsync(cleanup.Token); }
                    catch (EndOfStreamException) { }
                }
                pipeRead ??= worker.Output.ReadAsync(new byte[1], CancellationToken.None).AsTask();
                Require(await pipeRead.WaitAsync(cleanup.Token) == 0 && jobEmpty,
                    "Watchdog cleanup did not prove strict IPC EOF and an empty Job.");
                Console.WriteLine("PASS: unattended watchdog cleanup phase.");
            }
            catch (Exception error)
            {
                throw new InvalidDataException("Unattended watchdog cleanup could not be verified.", error);
            }
            ObserveCrashWindows(worker, members, baseline, reported);
        }

        var exit = unchecked((uint)(await worker.Completion.WaitAsync(token)).ExitCode);
        var eof = pipeRead is not null && await pipeRead.WaitAsync(token) == 0;
        Console.WriteLine($"Unattended outcome: watchdog={watchdog}; exit=0x{exit:X8}; EOF={eof}; ownedJobEmpty={jobEmpty}; " +
            $"desktopClear={desktopClear}; utc={DateTimeOffset.UtcNow:O}.");
        var verdict = W3CrashVerdict.Evaluate(new(armed, watchdog, exit, eof, jobEmpty, desktopClear));
        if (verdict == W3CrashVerdict.Result.Fail)
            throw new InvalidDataException("Unexpected native exit code, IPC bytes or Job membership.");
        if (verdict == W3CrashVerdict.Result.Blocked)
            throw new ProbeBlockedException(watchdog ? "Watchdog cleaned up the Job. Natural native exit was not established."
                : !armed ? "Process-local crash flag readback did not match the requested configuration."
                : "The post-fault desktop was unavailable or had a candidate crash dialog.");
    }

    private static async Task<int> RunUnattendedCrashFixtureAsync(Stream input, Stream output)
    {
        using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Require(await FrameProtocol.ReadAsync<string>(input, startup.Token).WaitAsync(startup.Token) == "crash",
            "Missing unattended crash trigger.");
        var entry = LoadNativeCrashEntry();
        var originalMode = GetErrorMode();
        var initialStatus = WerGetFlags(GetCurrentProcess(), out var initialFlags);
        SetErrorMode(originalMode | FailCriticalErrors);
        var setStatus = initialStatus == 0 ? WerSetFlags((initialFlags & ~WerAlwaysShowUi) | WerNoUi) : initialStatus;
        var status = WerGetFlags(GetCurrentProcess(), out var flags);
        var readback = new CrashReadback(originalMode, GetErrorMode(), initialStatus, initialFlags, setStatus, status, flags,
            DateTimeOffset.UtcNow);
        await FrameProtocol.WriteAsync(output, readback, startup.Token).WaitAsync(startup.Token);
        return readback.Configured ? TriggerNativeCrash(entry, 20_000) : 2;
    }

    private static bool ObserveCrashWindows(WindowsAppContainerSession worker, int[] members,
        HashSet<(IntPtr Window, int Pid)> baseline, HashSet<(IntPtr Window, int Pid)> reported)
    {
        var visible = ReadVisibleWindows();
        if (visible is null)
            return false;
        var clear = true;
        foreach (var item in visible.Except(baseline))
        {
            var className = new StringBuilder(128);
            GetClassNameW(item.Window, className, className.Capacity);
            string? image = null;
            int? session = null;
            bool? belongs = null;
            try
            {
                using var owner = Process.GetProcessById(item.Pid);
                image = owner.ProcessName;
                session = owner.SessionId;
                if (IsProcessInJob(owner.SafeHandle, worker.DiagnosticJob, out var inJob))
                    belongs = inJob;
            }
            catch (Exception error) when (error is Win32Exception or ArgumentException or InvalidOperationException) { }

            var relatedOwner = image is not null && CrashReporterImages.Contains(image);
            if (belongs != true && !members.Contains(item.Pid) && !relatedOwner && className.ToString() != "#32770")
                continue;
            clear = false;
            if (reported.Add(item))
                Console.WriteLine($"Candidate crash window: pid={item.Pid}; image={image ?? "unknown"}; session={session}; " +
                    $"ownedJob={belongs?.ToString() ?? "unknown"}; class={className}; " +
                    $"reporterImage={relatedOwner}; utc={DateTimeOffset.UtcNow:O}.");
        }
        return clear;
    }

    private static readonly HashSet<string> CrashReporterImages = new(StringComparer.OrdinalIgnoreCase)
    {
        "WerFault", "WerFaultSecure", "wermgr", "vsjitdebugger"
    };

    private static HashSet<(IntPtr Window, int Pid)>? ReadVisibleWindows()
    {
        var windows = new HashSet<(IntPtr Window, int Pid)>();
        var completed = EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && GetWindowThreadProcessId(window, out var pid) != 0)
                windows.Add((window, (int)pid));
            return true;
        }, IntPtr.Zero);
        return completed ? windows : null;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetErrorMode();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint SetErrorMode(uint mode);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int WerGetFlags(IntPtr process, out uint flags);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int WerSetFlags(uint flags);

    private delegate bool EnumWindowCallback(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool EnumWindows(EnumWindowCallback callback, IntPtr parameter);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr window, StringBuilder className, int length);
}
