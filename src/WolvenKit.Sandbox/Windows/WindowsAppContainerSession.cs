using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WolvenKit.Application;
using static WolvenKit.Sandbox.Windows.WindowsSandboxNative;

namespace WolvenKit.Sandbox.Windows;

internal sealed class WindowsAppContainerSession : IWorkerSandboxSession
{
    private readonly SafeFileHandle job;
    private readonly SafeProcessHandle process;
    private readonly Stream error;
    private readonly Func<ValueTask>? cleanup;
    private readonly object sync = new();
    private Task? termination;
    private Task? disposal;

    internal WindowsAppContainerSession(SafeFileHandle job, SafeProcessHandle process, int pid, Stream input, Stream output,
        Stream error, string backend, Func<ValueTask>? cleanup = null)
    {
        this.job = job;
        this.process = process;
        this.error = error;
        this.cleanup = cleanup;
        Info = new(backend, pid, pid);
        Input = input;
        Output = output;
        Completion = ObserveExitAsync();
        Diagnostics = DrainAsync();
    }

    public SandboxSessionInfo Info { get; }
    public Stream Input { get; }
    public Stream Output { get; }
    public Task<SandboxExit> Completion { get; }
    public Task<string> Diagnostics { get; }

    internal (uint LimitFlags, uint ActiveProcessLimit, uint ActiveProcesses) ReadJobLimits()
    {
        return ReadJobLimits(job);
    }

    internal static (uint LimitFlags, uint ActiveProcessLimit, uint ActiveProcesses) ReadJobLimits(SafeFileHandle job)
    {
        var limitsSize = (uint)Marshal.SizeOf<JobLimits>();
        var accountingSize = (uint)Marshal.SizeOf<JobAccounting>();
        Check(QueryJobLimits(job, 9, out var limits, limitsSize, out var limitsRead), "Query Job extended limits");
        Check(QueryJobAccounting(job, 1, out var accounting, accountingSize, out var accountingRead), "Query Job accounting");
        if (limitsRead != limitsSize || accountingRead != accountingSize)
            throw new InvalidDataException("The Job information returned an unexpected size.");
        return (limits.Flags, limits.ActiveProcessLimit, accounting.ActiveProcesses);
    }

    public ValueTask<WorkerResourceUsage> ReadResourceUsageAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var pids = ReadJobPids();
        long worker = 0;
        long total = 0;
        foreach (var pid in pids)
        {
            token.ThrowIfCancellationRequested();
            using var member = Process.GetProcessById(pid);
            var handle = member.SafeHandle;
            Check(IsProcessInJob(handle, job, out var belongs), "Verify process Job membership");
            if (!belongs)
                throw new WorkerSandboxException(SandboxFailureReason.IdentityLost, "A Windows process left the expected Job.");
            var resident = member.WorkingSet64;
            if (pid == Info.HostWorkerProcessId)
                worker = resident;
            total = checked(total + resident);
        }
        return ValueTask.FromResult(new WorkerResourceUsage(worker, total,
            worker > 0 && pids.ToHashSet().SetEquals(ReadJobPids())));
    }

    internal SafeFileHandle DiagnosticJob => job;

    internal int[] ReadJobPids() => ReadJobPids(job);

    internal static int[] ReadJobPids(SafeFileHandle job)
    {
        const int capacity = 32;
        const int header = 8;
        var size = header + capacity * IntPtr.Size;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Check(QueryInformationJobObject(job, 3, buffer, (uint)size, out _), "Query Job process list");
            var assigned = Marshal.ReadInt32(buffer);
            var listed = Marshal.ReadInt32(buffer, 4);
            if (listed < 0 || listed > capacity || assigned != listed)
                throw new WorkerSandboxException(SandboxFailureReason.AccountingUnavailable, "The Windows Job process list is incomplete.");
            var result = new int[listed];
            for (var i = 0; i < listed; i++)
                result[i] = checked((int)Marshal.ReadIntPtr(buffer, header + i * IntPtr.Size).ToInt64());
            return result;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public ValueTask TerminateAsync(CancellationToken token)
    {
        lock (sync)
            return new((termination ??= TerminateCoreAsync()).WaitAsync(token));
    }

    public ValueTask DisposeAsync()
    {
        lock (sync)
            return new(disposal ??= DisposeCoreAsync());
    }

    private async Task<SandboxExit> ObserveExitAsync()
    {
        while (true)
        {
            var state = WaitForSingleObject(process, 0);
            if (state == 0)
            {
                Check(GetExitCodeProcess(process, out var code), "GetExitCodeProcess");
                return new(unchecked((int)code));
            }
            Check(state == 258, "WaitForSingleObject");
            await Task.Delay(25).ConfigureAwait(false);
        }
    }

    private async Task<string> DrainAsync()
    {
        using var reader = new StreamReader(error, leaveOpen: true);
        var retained = new System.Text.StringBuilder();
        var buffer = new char[1024];
        int read;
        while ((read = await reader.ReadAsync(buffer).ConfigureAwait(false)) != 0)
            retained.Append(buffer, 0, Math.Min(read, 8192 - retained.Length));
        return retained.ToString();
    }

    private async Task TerminateCoreAsync()
    {
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            if (ReadJobPids().Length > 0)
                Check(TerminateJobObject(job, 1), "TerminateJobObject");
            while (ReadJobPids().Length > 0)
                await Task.Delay(25, deadline.Token).ConfigureAwait(false);
            await Task.WhenAll(Completion, Diagnostics).WaitAsync(deadline.Token).ConfigureAwait(false);
            if (cleanup is not null)
                Console.Error.WriteLine($"W6_JOB_EMPTY pid={Info.HostWorkerProcessId}");
        }
        catch (Exception error)
        {
            job.Dispose(); // Last handle closure also terminates the Job on the failure path.
            throw new WorkerSandboxException(SandboxFailureReason.CleanupFailed, "Could not verify termination of the Windows Job.", error);
        }
    }

    private async Task DisposeCoreAsync()
    {
        try { await TerminateAsync(CancellationToken.None).ConfigureAwait(false); }
        finally
        {
            job.Dispose();
            Input.Dispose();
            Output.Dispose();
            error.Dispose();
            process.Dispose();
            if (cleanup is not null)
                await cleanup().ConfigureAwait(false);
        }
    }
}
