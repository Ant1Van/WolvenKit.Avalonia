using WolvenKit.Application;
using WolvenKit.Contracts;
using Xunit;

namespace WolvenKit.Sandbox.Tests;

public class WorkerClientLifecycleTests
{
    [Fact]
    public async Task DeadlineAndCallerCancellationReachTheLauncherBeforeItReturns()
    {
        using var fixture = new TestDeployment();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var launcher = new FakeSandboxLauncher(async (_, token) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException();
        });
        await using var client = new WorkerClient(fixture.Request().Deployment, launcher, new(TimeSpan.FromMilliseconds(150)));
        await Assert.ThrowsAsync<TimeoutException>(() => client.OpenAsync(fixture.Archive, default));
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.OpenAsync(fixture.Archive, stop.Token));
        Assert.Equal(1, launcher.StartCount);
        Assert.True(started.Task.IsCompleted);
    }

    [Fact]
    public async Task CancelingDuringStartupLetsTheLauncherFinishCleanup()
    {
        using var fixture = new TestDeployment();
        using var caller = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleaned = false;
        var launcher = new FakeSandboxLauncher(async (_, token) =>
        {
            try
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                throw new InvalidOperationException();
            }
            finally { cleaned = true; }
        });
        await using var client = new WorkerClient(fixture.Request().Deployment, launcher);
        var read = client.OpenAsync(fixture.Archive, caller.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        Assert.True(cleaned);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WatchdogStopsTheSessionOnAggregateBudgetOrIncompleteAccounting(bool overBudget)
    {
        using var fixture = new TestDeployment();
        var bad = new FakeSandboxSession(new FakeSandboxSession.BlockingOutput())
        {
            Usage = overBudget ? new(96L << 20, 97L << 20, true) : new(1, 1, false)
        };
        var replacement = new FakeSandboxSession(await Listing("fresh"));
        var queue = new Queue<IWorkerSandboxSession>(new[] { bad, replacement });
        var launcher = new FakeSandboxLauncher((_, _) => ValueTask.FromResult(queue.Dequeue()));
        await using var client = new WorkerClient(fixture.Request().Deployment, launcher, new(TimeSpan.FromSeconds(3), 64L << 20));
        var error = await Record.ExceptionAsync(() => client.OpenAsync(fixture.Archive, default));
        if (overBudget)
            Assert.Contains("memory limit", Assert.IsType<IOException>(error).Message);
        else
            Assert.Equal(SandboxFailureReason.AccountingUnavailable, Assert.IsType<WorkerSandboxException>(error).Reason);
        Assert.Equal(1, bad.Terminations);
        Assert.Equal(1, bad.Disposals);
        Assert.Equal("fresh", (await client.OpenAsync(fixture.Archive, default)).Name);
        Assert.Equal(2, launcher.StartCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0100")]
    [InlineData("010000007B")]
    public async Task EofPartialAndMalformedFramesDiscardTheSession(string frame)
    {
        using var fixture = new TestDeployment();
        var bad = new FakeSandboxSession(new MemoryStream(Convert.FromHexString(frame)));
        var good = new FakeSandboxSession(await Listing("restarted"));
        var queue = new Queue<IWorkerSandboxSession>(new[] { bad, good });
        var launcher = new FakeSandboxLauncher((_, _) => ValueTask.FromResult(queue.Dequeue()));
        await using var client = new WorkerClient(fixture.Request().Deployment, launcher);
        var error = await Record.ExceptionAsync(() => client.OpenAsync(fixture.Archive, default));
        Assert.True(error is IOException or InvalidDataException, error?.ToString());
        Assert.Equal(1, bad.Terminations);
        Assert.Equal("restarted", (await client.OpenAsync(fixture.Archive, default)).Name);
        await client.ReleaseAsync();
        Assert.Equal(1, good.Terminations);
    }

    [Fact]
    public async Task CleanupFailurePreventsAnyFurtherGrant()
    {
        using var fixture = new TestDeployment();
        var session = new FakeSandboxSession(await Listing("original"))
        {
            CleanupError = new WorkerSandboxException(SandboxFailureReason.CleanupFailed, "Fixture cleanup failed.")
        };
        var launcher = new FakeSandboxLauncher((_, _) => ValueTask.FromResult<IWorkerSandboxSession>(session));
        await using var client = new WorkerClient(fixture.Request().Deployment, launcher);
        Assert.Equal("original", (await client.OpenAsync(fixture.Archive, default)).Name);
        await Assert.ThrowsAsync<WorkerSandboxException>(() => client.ReleaseAsync());
        var error = await Assert.ThrowsAsync<WorkerSandboxException>(() => client.OpenAsync(fixture.Archive, default));
        Assert.Equal(SandboxFailureReason.CleanupFailed, error.Reason);
        Assert.Equal(1, launcher.StartCount);
        Assert.Equal(1, session.Disposals);
    }

    [Fact]
    public async Task DeniedGrantDoesNotFallbackAndAllowsExplicitRetry()
    {
        using var fixture = new TestDeployment();
        var retry = new FakeSandboxSession(await Listing("retry"));
        var deny = true;
        var launcher = new FakeSandboxLauncher((_, _) => deny
            ? ValueTask.FromException<IWorkerSandboxSession>(new WorkerSandboxException(SandboxFailureReason.SetupFailed, "Grant denied."))
            : ValueTask.FromResult<IWorkerSandboxSession>(retry));
        await using var client = new WorkerClient(fixture.Request().Deployment, launcher);
        var denied = await Assert.ThrowsAsync<WorkerSandboxException>(() => client.OpenAsync(fixture.Archive, default));
        Assert.Equal(SandboxFailureReason.SetupFailed, denied.Reason);
        Assert.Equal(1, launcher.StartCount);
        deny = false;
        Assert.Equal("retry", (await client.OpenAsync(fixture.Archive, default)).Name);
        Assert.Equal(2, launcher.StartCount);
    }

    [Fact]
    public async Task CancelAndDisposeWaitForAnActiveSession()
    {
        using var fixture = new TestDeployment();
        var output = new FakeSandboxSession.BlockingOutput();
        var secondOutput = new FakeSandboxSession.BlockingOutput();
        var first = new FakeSandboxSession(output);
        var second = new FakeSandboxSession(secondOutput);
        var queue = new Queue<IWorkerSandboxSession>(new[] { first, second });
        var launcher = new FakeSandboxLauncher((_, _) => ValueTask.FromResult(queue.Dequeue()));
        await using var client = new WorkerClient(fixture.Request().Deployment, launcher);
        using var caller = new CancellationTokenSource();
        var read = client.OpenAsync(fixture.Archive, caller.Token);
        await output.Reading.Task.WaitAsync(TimeSpan.FromSeconds(2));
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        Assert.Equal(1, first.Terminations);

        var readAgain = client.OpenAsync(fixture.Archive, default);
        await secondOutput.Reading.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.WhenAll(client.DisposeAsync().AsTask(), client.DisposeAsync().AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => readAgain);
        Assert.Equal(1, second.Terminations);
        Assert.Equal(1, second.Disposals);
    }

    [Fact]
    public void ConstructionRequiresDeploymentLauncherAndPositiveBudgets()
    {
        using var fixture = new TestDeployment();
        var deployment = fixture.Request().Deployment;
        var launcher = new FakeSandboxLauncher((_, _) => throw new InvalidOperationException());
        Assert.Throws<ArgumentNullException>(() => new WorkerClient(null!, launcher));
        Assert.Throws<ArgumentNullException>(() => new WorkerClient(deployment, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WorkerClient(deployment, launcher, new(TimeSpan.Zero)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WorkerClient(deployment, launcher, new(TimeSpan.FromSeconds(1), -1)));
    }

    private static async Task<MemoryStream> Listing(string name)
    {
        var stream = new MemoryStream();
        await FrameProtocol.WriteAsync(stream, new WorkerResponse(true, Archive: new(name, [])), default);
        stream.Position = 0;
        return stream;
    }
}
