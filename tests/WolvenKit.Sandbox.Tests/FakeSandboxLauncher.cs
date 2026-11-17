using WolvenKit.Application;

namespace WolvenKit.Sandbox.Tests;

internal sealed class FakeSandboxLauncher(
    Func<WorkerSandboxRequest, CancellationToken, ValueTask<IWorkerSandboxSession>> start) : IWorkerSandboxLauncher
{
    public int StartCount { get; private set; }

    public ValueTask<IWorkerSandboxSession> StartAsync(WorkerSandboxRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        StartCount++;
        return start(request, token);
    }
}
