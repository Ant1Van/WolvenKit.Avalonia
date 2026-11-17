using System.Runtime.InteropServices;
using WolvenKit.Application;
using WolvenKit.Sandbox.Windows;
using Xunit;

namespace WolvenKit.Sandbox.Tests;

public class WindowsPreparationTests
{
    [Fact]
    public void SelfContainedValidationAcceptsOnlyTheWorkerAppHostBesideItsAssembly()
    {
        using var fixture = new TestDeployment();
        var request = fixture.Request();
        var assembly = Path.Combine(request.Deployment.WorkerRoot, "WolvenKit.Worker.dll");
        var appHost = Path.Combine(request.Deployment.WorkerRoot, "WolvenKit.Worker.exe");
        File.WriteAllText(assembly, "");
        File.WriteAllText(appHost, "");
        DeploymentValidator.Validate(request with { Deployment = DeploymentValidator.Create(assembly, appHost) },
            selfContainedWindows: true);
        var wrongHost = DeploymentValidator.Create(assembly, request.Deployment.RuntimeHostPath);
        var error = Assert.Throws<WorkerSandboxException>(() =>
            DeploymentValidator.Validate(request with { Deployment = wrongHost }, selfContainedWindows: true));
        Assert.Equal(SandboxFailureReason.InvalidDeployment, error.Reason);
    }

    [Fact]
    public async Task WindowsX64SelectsAnExplicitFailClosedBackend()
    {
        using var fixture = new TestDeployment();
        var launcher = Assert.IsType<WindowsWorkerSandboxLauncher>(
            SandboxPlatformFactory.CreateFor(OSPlatform.Windows, Architecture.X64));
        var error = await Assert.ThrowsAsync<WorkerSandboxException>(() => launcher.StartAsync(fixture.Request(), default).AsTask());
        Assert.Equal(SandboxFailureReason.UnsupportedPlatform, error.Reason);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            launcher.StartAsync(fixture.Request(), new CancellationToken(canceled: true)).AsTask());
    }

    [Theory]
    [InlineData("OSX", Architecture.X64)]
    [InlineData("WINDOWS", Architecture.Arm64)]
    [InlineData("UNKNOWN", Architecture.Arm64)]
    public async Task UnknownPlatformsAndArchitecturesFailBeforeStartingAProcess(string os, Architecture architecture)
    {
        using var fixture = new TestDeployment();
        var launcher = SandboxPlatformFactory.CreateFor(OSPlatform.Create(os), architecture);
        var error = await Assert.ThrowsAsync<WorkerSandboxException>(() => launcher.StartAsync(fixture.Request(), default).AsTask());
        Assert.Equal(SandboxFailureReason.UnsupportedPlatform, error.Reason);
    }
}
