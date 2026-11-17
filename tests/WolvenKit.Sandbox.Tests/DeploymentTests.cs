using WolvenKit.Application;
using Xunit;

namespace WolvenKit.Sandbox.Tests;

public class DeploymentTests
{
    [Theory]
    [InlineData("worker")]
    [InlineData("runtime")]
    public void MissingEntrypointsFailBeforeLaunching(string missing)
    {
        using var fixture = new TestDeployment();
        var request = fixture.Request();
        File.Delete(missing == "worker" ? fixture.Worker : fixture.Runtime);
        var error = Assert.Throws<WorkerSandboxException>(() => DeploymentValidator.Validate(request));
        Assert.Equal(SandboxFailureReason.InvalidDeployment, error.Reason);
    }

    [Fact]
    public void RejectsSymlinksAndArchiveInsideTrustedReadRoots()
    {
        using var fixture = new TestDeployment();
        var overlap = Path.Combine(Path.GetDirectoryName(fixture.Worker)!, "overlap.archive");
        File.WriteAllText(overlap, "fixture");
        var archiveLink = Path.Combine(fixture.Root, "archive-link");
        File.CreateSymbolicLink(archiveLink, fixture.Archive);
        var linkedRoot = Path.Combine(fixture.Root, "linked-worker");
        Directory.CreateSymbolicLink(linkedRoot, Path.GetDirectoryName(fixture.Worker)!);
        var linked = DeploymentValidator.Create(Path.Combine(linkedRoot, "worker.dll"), fixture.Runtime);
        foreach (var request in new[] { fixture.Request(overlap), fixture.Request(archiveLink), fixture.Request() with { Deployment = linked } })
            Assert.Equal(SandboxFailureReason.InvalidDeployment,
                Assert.Throws<WorkerSandboxException>(() => DeploymentValidator.Validate(request)).Reason);
    }
}
