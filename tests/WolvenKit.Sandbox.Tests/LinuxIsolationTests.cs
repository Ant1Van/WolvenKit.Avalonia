using WolvenKit.Application;
using WolvenKit.Sandbox.Linux;
using Xunit;

namespace WolvenKit.Sandbox.Tests;

public class LinuxIsolationTests
{
    [Fact]
    public void PolicyPinsTheSelectedFileAndSeparatesBootstrapFromIpc()
    {
        using var fixture = new TestDeployment();
        var argv = BubblewrapPolicy.Arguments(fixture.Request().Deployment, [
            ("/usr/lib/aarch64-linux-gnu/libc.so.6", "/lib/aarch64-linux-gnu/libc.so.6")
        ]);
        Assert.Contains("--unshare-user", argv);
        Assert.Contains("--disable-userns", argv);
        Assert.Contains("--unshare-pid", argv);
        Assert.Contains("--unshare-net", argv);
        Assert.Contains("--clearenv", argv);
        Assert.DoesNotContain("/usr", argv);
        Assert.DoesNotContain("/run", argv);
        Assert.DoesNotContain("/tmp", argv);
        var arguments = argv.ToList();
        var mount = arguments.IndexOf("--ro-bind-fd");
        Assert.Equal(new[] { "--ro-bind-fd", "4", "/input/selected.archive" }, arguments.Skip(mount).Take(3));
        Assert.Equal("3", arguments[arguments.IndexOf("--info-fd") + 1]);
        Assert.Equal("/input/selected.archive", arguments[^1]);
        Assert.DoesNotContain(fixture.Archive, argv);
    }
}
