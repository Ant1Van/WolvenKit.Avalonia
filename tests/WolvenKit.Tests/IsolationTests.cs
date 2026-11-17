using WolvenKit.Sandbox;
using WolvenKit.Application;
using Xunit;
namespace WolvenKit.Tests;

public class IsolationTests
{
    private static string Fixtures => Environment.GetEnvironmentVariable("WK_TEST_FIXTURES") ?? throw new InvalidOperationException("Set WK_TEST_FIXTURES.");
    private static string Input()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "isolation-inputs"); Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Guid.NewGuid() + ".archive"); File.WriteAllText(path, "safe fixture"); File.WriteAllText(path + ".secret", "private fixture"); return path;
    }
    [Fact]
    public async Task SandboxAllowsSelectedReadButDeniesWritesOtherReadsNetworkAndExecution()
    {
        var path = Input();
        var deployment = DeploymentValidator.CreateCurrent(Path.Combine(Fixtures, "sandbox", "SandboxProbe.dll"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var session = await SandboxPlatformFactory.CreateCurrent().StartAsync(new(deployment, new(path), WorkerPolicy.Default), timeout.Token);
        await session.Input.DisposeAsync();
        using var output = new StreamReader(session.Output, leaveOpen: true);
        var text = await output.ReadToEndAsync(timeout.Token);
        var exit = await session.Completion.WaitAsync(timeout.Token);
        Assert.True(exit.ExitCode == 0, text + await session.Diagnostics.WaitAsync(timeout.Token));
        Assert.Contains("READ_SELECTED=True", text); Assert.Contains("DENIED_WRITE=True", text); Assert.Contains("DENIED_OTHER_READ=True", text); Assert.Contains("DENIED_NETWORK=True", text); Assert.Contains("DENIED_EXEC=True", text);
        Assert.Equal("safe fixture", File.ReadAllText(path));
    }
    [Fact]
    public async Task AbruptWorkerExitBecomesAnIoError()
    {
        await using var client = new WorkerClient(DeploymentValidator.CreateCurrent(Path.Combine(Fixtures, "crash", "CrashWorker.dll")), SandboxPlatformFactory.CreateCurrent());
        await Assert.ThrowsAnyAsync<IOException>(() => client.OpenAsync(Input(), CancellationToken.None));
    }
    [Fact]
    public async Task ResidentMemoryWatchdogStopsWorkerWithoutExposingAnUnboundedReader()
    {
        await using var client = new WorkerClient(DeploymentValidator.CreateCurrent(Path.Combine(Fixtures, "hang", "HangWorker.dll")), SandboxPlatformFactory.CreateCurrent(), new WorkerPolicy(TimeSpan.FromSeconds(3), 1));
        var error = await Assert.ThrowsAsync<IOException>(() => client.OpenAsync(Input(), CancellationToken.None));
        Assert.Contains("memory limit", error.Message);
    }
    [Fact]
    public async Task HungWorkerIsTerminatedAtConfiguredDeadline()
    {
        await using var client = new WorkerClient(DeploymentValidator.CreateCurrent(Path.Combine(Fixtures, "hang", "HangWorker.dll")), SandboxPlatformFactory.CreateCurrent(), new WorkerPolicy(TimeSpan.FromMilliseconds(300)));
        using var cleanup = new CancellationTokenSource(); var call = client.OpenAsync(Input(), cleanup.Token);
        try
        {
            var first = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(2)));
            Assert.Same(call, first); await Assert.ThrowsAsync<TimeoutException>(() => call);
        }
        finally { cleanup.Cancel(); try { await call; } catch (Exception) { } }
    }
}
