using WolvenKit.Application;
using WolvenKit.Sandbox.Mac;
using Xunit;

namespace WolvenKit.Sandbox.Tests;

public class MacSandboxTests
{
    [Fact]
    public void MacPolicyKeepsItsLiteralGrantAndFixedEnvironment()
    {
        using var fixture = new TestDeployment();
        var archive = Path.Combine(fixture.Root, "arc é \"quote\" \\ backslash.archive");
        File.WriteAllText(archive, "fixture");
        var request = fixture.Request(archive);
        var info = new MacWorkerSandboxLauncher().CreateStartInfo(request);
        Assert.Equal("/usr/bin/sandbox-exec", info.FileName);
        Assert.Equal(new[] { "-p", request.Deployment.RuntimeHostPath, request.Deployment.WorkerAssemblyPath, archive },
            info.ArgumentList.Where((_, index) => index != 1));
        Assert.StartsWith("(version 1) (deny default)", info.ArgumentList[1]);
        Assert.Contains("(literal \""+archive.Replace("\\", "\\\\").Replace("\"", "\\\"")+"\")", info.ArgumentList[1]);
        Assert.DoesNotContain("network", info.ArgumentList[1]);
        Assert.DoesNotContain("file-write", info.ArgumentList[1]);
        Assert.Equal(new[] { "DOTNET_CLI_TELEMETRY_OPTOUT", "DOTNET_EnableDiagnostics", "DOTNET_GCHeapHardLimit", "DOTNET_ROOT" },
            info.Environment.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("30000000", info.Environment["DOTNET_GCHeapHardLimit"]);
    }

    [Fact]
    public async Task MissingSandboxAndCanceledLaunchFailClosed()
    {
        if (!OperatingSystem.IsMacOS() || System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.Arm64)
            return;
        using var fixture = new TestDeployment();
        var launcher = new MacWorkerSandboxLauncher(Path.Combine(fixture.Root, "missing-sandbox-exec"));
        var error = await Assert.ThrowsAsync<WorkerSandboxException>(() => launcher.StartAsync(fixture.Request(), default).AsTask());
        Assert.Equal(SandboxFailureReason.Unavailable, error.Reason);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            launcher.StartAsync(fixture.Request(), new CancellationToken(canceled: true)).AsTask());
    }

    [Theory]
    [InlineData(false, SandboxFailureReason.Unavailable)]
    [InlineData(true, SandboxFailureReason.SetupFailed)]
    public async Task MissingOrCorruptSupervisorCannotLaunchWorker(bool corrupt, SandboxFailureReason reason)
    {
        if (!OperatingSystem.IsMacOS() || System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.Arm64)
            return;
        using var fixture = new TestDeployment();
        var helper = Path.Combine(fixture.Root, "wk-macos-supervisor");
        if (corrupt)
        {
            File.WriteAllBytes(helper, [0, 1, 2, 3]);
            File.SetUnixFileMode(helper, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }
        var launcher = new MacWorkerSandboxLauncher("/usr/bin/sandbox-exec", helper);
        var error = await Assert.ThrowsAsync<WorkerSandboxException>(() =>
            launcher.StartAsync(fixture.Request(), default).AsTask());
        Assert.Equal(reason, error.Reason);
    }

}
