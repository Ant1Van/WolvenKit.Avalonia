using System.Runtime.InteropServices;
using WolvenKit.Sandbox.Windows;
using Xunit;

namespace WolvenKit.Sandbox.Tests;

public class WindowsSandboxAbiTests
{
    [Fact]
    public void MinimalEnvironmentIncludesTheAppContainerProfileBaseAndIsDoubleTerminated()
    {
        var environment = WindowsAppContainerLauncher.BuildEnvironment(@"C:\Windows", @"C:\Fixture\Local");
        Assert.Equal(new[]
        {
            "DOTNET_EnableDiagnostics=0",
            @"LOCALAPPDATA=C:\Fixture\Local",
            @"SystemRoot=C:\Windows",
            "WK_WINDOWS_SANDBOX_PROBE=1", "", ""
        }, environment.Split('\0'));
        Assert.DoesNotContain("WK_W3_PARENT_CANARY", environment);
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(4, 8)]
    [InlineData(65537, 4)]
    public void InvalidTokenBufferSizesFailClosed(int size, int minimum)
    {
        Assert.Throws<InvalidDataException>(() => WindowsAppContainerLauncher.ValidateTokenBufferSize(size, minimum));
    }

    [Fact]
    public void ValidVariableLengthTokenBuffersAreAccepted()
    {
        WindowsAppContainerLauncher.ValidateTokenBufferSize(72, IntPtr.Size);
    }

    [Fact]
    public void Win64InteropLayoutsMatchTheNativeStructs()
    {
        Assert.Equal(8, IntPtr.Size);
        Assert.Equal(24, Marshal.SizeOf<WindowsSandboxNative.SecurityAttributes>());
        Assert.Equal(24, Marshal.SizeOf<WindowsSandboxNative.SecurityCapabilities>());
        Assert.Equal(104, Marshal.SizeOf<WindowsSandboxNative.StartupInfo>());
        Assert.Equal(112, Marshal.SizeOf<WindowsSandboxNative.StartupInfoEx>());
        Assert.Equal(24, Marshal.SizeOf<WindowsSandboxNative.ProcessInformation>());
        Assert.Equal(144, Marshal.SizeOf<WindowsSandboxNative.JobLimits>());
        Assert.Equal(48, Marshal.SizeOf<WindowsSandboxNative.JobAccounting>());
        Assert.Equal(568, Marshal.SizeOf<WindowsSandboxNative.ProcessEntry>());
        Assert.Equal(32, Marshal.OffsetOf<WindowsSandboxNative.ProcessEntry>("ParentProcessId").ToInt32());
        Assert.Equal(80, Marshal.OffsetOf<WindowsSandboxNative.StartupInfo>("Input").ToInt32());
        Assert.Equal(40, Marshal.OffsetOf<WindowsSandboxNative.JobLimits>("ActiveProcessLimit").ToInt32());
        Assert.Equal(120, Marshal.OffsetOf<WindowsSandboxNative.JobLimits>("JobMemory").ToInt32());
        Assert.Equal(40, Marshal.OffsetOf<WindowsSandboxNative.JobAccounting>("ActiveProcesses").ToInt32());
    }
}
