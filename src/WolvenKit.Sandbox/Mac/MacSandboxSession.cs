using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using WolvenKit.Application;

namespace WolvenKit.Sandbox.Mac;

internal sealed class MacSandboxSession : IWorkerSandboxSession
{
    private readonly MacSupervisorProcess supervisor;
    private readonly MacSupervisorProcess.WorkerIdentity worker;
    private readonly StreamReader diagnosticsReader;
    private readonly object lifecycle = new();
    private Task? termination;
    private Task? disposal;

    internal MacSandboxSession(MacSupervisorProcess supervisor, MacSupervisorProcess.WorkerIdentity worker)
    {
        this.supervisor = supervisor;
        this.worker = worker;
        Info = new("sandbox-exec", worker.Pid, supervisor.Pid);
        Input = supervisor.Input;
        Output = supervisor.Output;
        diagnosticsReader = new StreamReader(supervisor.Diagnostics);
        Diagnostics = DrainAsync(diagnosticsReader);
    }

    public SandboxSessionInfo Info { get; }
    public Stream Input { get; }
    public Stream Output { get; }
    public Task<SandboxExit> Completion => supervisor.Completion;
    public Task<string> Diagnostics { get; }

    public ValueTask<WorkerResourceUsage> ReadResourceUsageAsync(CancellationToken token)
    {
        lock (lifecycle)
        {
            token.ThrowIfCancellationRequested();
            if (termination is not null || Completion.IsCompleted)
                return ValueTask.FromResult(new WorkerResourceUsage(0, 0, false));
            try
            {
                if (!MacProcessInspection.IsOwnedWorker(worker, supervisor.Pid))
                    return ValueTask.FromResult(new WorkerResourceUsage(0, 0, false));
                using var process = Process.GetProcessById(worker.Pid);
                var rootBytes = process.WorkingSet64;
                if (rootBytes <= 0)
                    throw new WorkerSandboxException(SandboxFailureReason.AccountingUnavailable, "The worker's resident size is unavailable.");

                var treeBytes = rootBytes;
                var pending = new Queue<int>();
                pending.Enqueue(worker.Pid);
                var seen = new HashSet<int> { worker.Pid };
                while (pending.TryDequeue(out var parent))
                {
                    token.ThrowIfCancellationRequested();
                    foreach (var child in MacProcessInspection.Children(parent))
                    {
                        if (!seen.Add(child) || seen.Count > 4096)
                            throw new WorkerSandboxException(SandboxFailureReason.AccountingUnavailable, "The worker tree could not be measured safely.");
                        using var descendant = Process.GetProcessById(child);
                        var bytes = descendant.WorkingSet64;
                        if (descendant.HasExited || bytes <= 0)
                            throw new WorkerSandboxException(SandboxFailureReason.AccountingUnavailable, "A descendant's resident size is unavailable.");
                        treeBytes = checked(treeBytes + bytes);
                        pending.Enqueue(child);
                    }
                }
                return ValueTask.FromResult(new WorkerResourceUsage(rootBytes, treeBytes,
                    MacProcessInspection.IsOwnedWorker(worker, supervisor.Pid)));
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or Win32Exception or OverflowException)
            {
                throw new WorkerSandboxException(SandboxFailureReason.AccountingUnavailable, "Could not measure the macOS worker tree.", error);
            }
        }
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

    private async Task TerminateCoreAsync()
    {
        supervisor.Stop();
        try
        {
            await Task.WhenAll(Completion, Diagnostics).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        catch (Exception error) when (error is TimeoutException or IOException)
        {
            throw new WorkerSandboxException(SandboxFailureReason.CleanupFailed, "Could not finish cleaning up the macOS worker session.", error);
        }
    }

    private async Task DisposeCoreAsync()
    {
        try { await TerminateAsync(CancellationToken.None).ConfigureAwait(false); }
        finally
        {
            Input.Dispose();
            Output.Dispose();
            diagnosticsReader.Dispose();
        }
    }

    private static async Task<string> DrainAsync(StreamReader reader)
    {
        const int limit = 8192;
        var buffer = new char[1024];
        var output = new StringBuilder();
        int count;
        while ((count = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            output.Append(buffer, 0, Math.Min(count, limit - output.Length));
        return output.ToString();
    }
}
