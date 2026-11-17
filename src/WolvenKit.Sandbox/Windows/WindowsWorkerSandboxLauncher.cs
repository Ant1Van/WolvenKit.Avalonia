using WolvenKit.Application;

namespace WolvenKit.Sandbox.Windows;

public sealed class WindowsWorkerSandboxLauncher : IWorkerSandboxLauncher
{
    public ValueTask<IWorkerSandboxSession> StartAsync(WorkerSandboxRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        throw new WorkerSandboxException(SandboxFailureReason.UnsupportedPlatform, WindowsSandboxRequirements.Unavailable);
    }
}
