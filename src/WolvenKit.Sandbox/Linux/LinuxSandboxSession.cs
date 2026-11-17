using System.Text;
using Microsoft.Win32.SafeHandles;
using WolvenKit.Application;

namespace WolvenKit.Sandbox.Linux;

internal sealed class LinuxSandboxSession : IWorkerSandboxSession
{
    private readonly LinuxDescriptorTransfer bridge;
    private readonly SafeFileHandle supervisor;
    private readonly StreamReader diagnostics;
    private readonly object lifecycle = new();
    private SafeFileHandle? namespaceInit;
    private LinuxProcessIdentity init;
    private LinuxProcessIdentity worker;
    private Task? termination;
    private Task? disposal;

    internal LinuxSandboxSession(LinuxDescriptorTransfer bridge, int pid, SafeFileHandle supervisor,
        FileStream input, FileStream output, FileStream diagnostics)
    {
        this.bridge = bridge;
        this.supervisor = supervisor;
        Input = input;
        Output = output;
        this.diagnostics = new StreamReader(diagnostics);
        Info = new("bubblewrap", 0, pid);
        Diagnostics = DrainAsync();
        Completion = ObserveExitAsync(pid);
    }

    public SandboxSessionInfo Info { get; private set; }
    public Stream Input { get; }
    public Stream Output { get; }
    public Task<SandboxExit> Completion { get; }
    public Task<string> Diagnostics { get; }

    internal void OwnNamespace(LinuxProcessIdentity identity, SafeFileHandle handle)
    {
        init = identity;
        namespaceInit = handle;
    }

    internal void SetWorker(LinuxProcessIdentity identity)
    {
        worker = identity;
        Info = Info with { HostWorkerProcessId = identity.Pid };
    }

    public ValueTask<WorkerResourceUsage> ReadResourceUsageAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ProcfsResourceAccountant.Measure(init, worker, token));
    }

    public ValueTask TerminateAsync(CancellationToken token)
    {
        lock (lifecycle)
            return new((termination ??= TerminateCoreAsync()).WaitAsync(token));
    }

    public ValueTask DisposeAsync()
    {
        lock (lifecycle)
            return new(disposal ??= DisposeCoreAsync());
    }

    private async Task<SandboxExit> ObserveExitAsync(int pid)
    {
        while (true)
        {
            if (bridge.PollExit(pid) is { } exit)
                return exit;
            await Task.Delay(25).ConfigureAwait(false);
        }
    }

    private async Task TerminateCoreAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            if (namespaceInit is not null)
                bridge.StopProcess(namespaceInit);
            bridge.StopProcess(supervisor);
            await Task.WhenAll(Completion, Diagnostics).WaitAsync(timeout.Token).ConfigureAwait(false);
            while (namespaceInit is not null && LinuxProcessIdentity.Read(init.Pid) is { } current && init.IsSameProcess(current))
                await Task.Delay(20, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException)
        {
            throw new WorkerSandboxException(SandboxFailureReason.CleanupFailed, "Could not reap the Linux sandbox process tree.", error);
        }
    }

    private async Task DisposeCoreAsync()
    {
        try { await TerminateAsync(CancellationToken.None).ConfigureAwait(false); }
        finally
        {
            Input.Dispose();
            Output.Dispose();
            diagnostics.Dispose();
            supervisor.Dispose();
            namespaceInit?.Dispose();
            // The waitpid observer can still be polling after a cleanup failure.
            if (Completion.IsCompleted)
                bridge.Dispose();
            else
                _ = Completion.ContinueWith(task =>
                {
                    _ = task.Exception;
                    bridge.Dispose();
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private async Task<string> DrainAsync()
    {
        var buffer = new char[1024];
        var retained = new StringBuilder();
        int count;
        while ((count = await diagnostics.ReadAsync(buffer).ConfigureAwait(false)) != 0)
            retained.Append(buffer, 0, Math.Min(count, 8192 - retained.Length));
        return retained.ToString();
    }
}
