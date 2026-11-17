using System.Runtime.InteropServices;
using WolvenKit.Application;
using WolvenKit.Sandbox.Mac;
using WolvenKit.Sandbox.Linux;
using WolvenKit.Sandbox.Windows;

namespace WolvenKit.Sandbox;

public static class SandboxPlatformFactory
{
    public static IWorkerSandboxLauncher CreateCurrent() =>
        CreateFor(OperatingSystem.IsMacOS() ? OSPlatform.OSX
            : OperatingSystem.IsWindows() ? OSPlatform.Windows
            : OperatingSystem.IsLinux() ? OSPlatform.Linux : OSPlatform.Create("Unsupported"),
            RuntimeInformation.ProcessArchitecture);

    internal static IWorkerSandboxLauncher CreateFor(OSPlatform platform, Architecture architecture)
    {
        if (platform == OSPlatform.OSX && architecture == Architecture.Arm64)
            return new MacWorkerSandboxLauncher();
        if (platform == OSPlatform.Linux && architecture == Architecture.Arm64)
            return new LinuxWorkerSandboxLauncher();
        if (platform == OSPlatform.Windows && architecture == Architecture.X64)
            return new WindowsWorkerSandboxLauncher();
        return new UnsupportedLauncher();
    }

    private sealed class UnsupportedLauncher : IWorkerSandboxLauncher
    {
        public ValueTask<IWorkerSandboxSession> StartAsync(WorkerSandboxRequest request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            throw new WorkerSandboxException(SandboxFailureReason.UnsupportedPlatform,
                "No verified worker sandbox is available for this platform.");
        }
    }
}
