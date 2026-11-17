namespace WolvenKit.Application;

public sealed record WorkerDeployment(
    string WorkerAssemblyPath, string WorkerRoot, string RuntimeHostPath, string RuntimeRoot);

public sealed record SelectedArchiveGrant(string CanonicalPath);
public sealed record WorkerSandboxRequest(WorkerDeployment Deployment, SelectedArchiveGrant Archive, WorkerPolicy Policy);
public sealed record SandboxSessionInfo(string Backend, int HostWorkerProcessId, int SupervisorProcessId);
public sealed record WorkerResourceUsage(long WorkerResidentBytes, long TreeResidentBytes, bool IsComplete);
public sealed record SandboxExit(int ExitCode);

public enum SandboxFailureReason
{
    UnsupportedPlatform,
    Unavailable,
    InvalidDeployment,
    SetupFailed,
    IdentityLost,
    AccountingUnavailable,
    CleanupFailed
}

public sealed class WorkerSandboxException : IOException
{
    public SandboxFailureReason Reason { get; }

    public WorkerSandboxException(SandboxFailureReason reason, string message, Exception? inner = null)
        : base(message, inner) => Reason = reason;
}

public interface IWorkerSandboxLauncher
{
    ValueTask<IWorkerSandboxSession> StartAsync(WorkerSandboxRequest request, CancellationToken token);
}

public interface IWorkerSandboxSession : IAsyncDisposable
{
    SandboxSessionInfo Info { get; }
    Stream Input { get; }
    Stream Output { get; }
    Task<SandboxExit> Completion { get; }

    /// <summary>Drains standard error and retains at most 8192 characters.</summary>
    Task<string> Diagnostics { get; }

    ValueTask<WorkerResourceUsage> ReadResourceUsageAsync(CancellationToken token);
    ValueTask TerminateAsync(CancellationToken token);
}
