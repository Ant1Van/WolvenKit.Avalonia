using WolvenKit.Application;
using Xunit;

namespace WolvenKit.Sandbox.Tests;

public class ContractTests
{
    [Fact]
    public void LauncherTakesOnlyTheRequestAndCancellationToken()
    {
        var method = Assert.Single(typeof(IWorkerSandboxLauncher).GetMethods());
        Assert.Equal(typeof(ValueTask<IWorkerSandboxSession>), method.ReturnType);
        Assert.Equal(new[] { typeof(WorkerSandboxRequest), typeof(CancellationToken) },
            method.GetParameters().Select(parameter => parameter.ParameterType));
    }

    [Fact]
    public void SessionExposesNeutralStreamsAndLifecycle()
    {
        Assert.True(typeof(IAsyncDisposable).IsAssignableFrom(typeof(IWorkerSandboxSession)));
        Assert.Equal(typeof(Stream), typeof(IWorkerSandboxSession).GetProperty("Input")?.PropertyType);
        Assert.Equal(typeof(Stream), typeof(IWorkerSandboxSession).GetProperty("Output")?.PropertyType);
        Assert.Equal(typeof(Task<SandboxExit>), typeof(IWorkerSandboxSession).GetProperty("Completion")?.PropertyType);
    }
}
