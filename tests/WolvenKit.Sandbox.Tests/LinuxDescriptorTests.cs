using WolvenKit.Application;
using WolvenKit.Sandbox.Linux;
using Xunit;

namespace WolvenKit.Sandbox.Tests;

public class LinuxDescriptorTests
{
    [Fact]
    public void ProcStatRetainsIdentityWithSpacesAndParenthesesInTheCommand()
    {
        var line = "91 (complex) command) S 42 91 91 0 -1 0 0 0 0 0 0 0 0 0 20 0 1 0 12345 987654 128";
        var process = LinuxProcessIdentity.ParseStat(line, 4096);
        Assert.Equal(91, process.Pid);
        Assert.Equal(42, process.ParentPid);
        Assert.Equal(12345UL, process.StartTicks);
        Assert.Equal(524288L, process.ResidentBytes);
        Assert.False(process.IsExited);
    }

    [Fact]
    public void BadOrOverflowingAccountingIsTypedAndFailsClosed()
    {
        Assert.Equal(SandboxFailureReason.AccountingUnavailable,
            Assert.Throws<WorkerSandboxException>(() => LinuxProcessIdentity.ParseStat("not stat", 4096)).Reason);
        var line = "91 (test) S 42 91 91 0 -1 0 0 0 0 0 0 0 0 0 20 0 1 0 12345 987654 9223372036854775807";
        Assert.Equal(SandboxFailureReason.AccountingUnavailable,
            Assert.Throws<WorkerSandboxException>(() => LinuxProcessIdentity.ParseStat(line, 4096)).Reason);
    }

    [Fact]
    public void ReusedPidAndUnknownAncestryCannotBeAccepted()
    {
        var init = new LinuxProcessIdentity(19, 12, 500, 4096, 'S');
        var worker = new LinuxProcessIdentity(28, 19, 501, 4096, 'S');
        Assert.True(worker.IsChildOf(init));
        Assert.False((worker with { ParentPid = 12 }).IsChildOf(init));
        Assert.False(worker.IsSameProcess(worker with { StartTicks = 502 }));
        Assert.False(worker.IsSameProcess(worker with { State = 'Z' }));
    }
}
