using System.Diagnostics;
using System.Runtime.InteropServices;
namespace WolvenKit.Application;

public sealed class MacWorkerLauncher : IWorkerLauncher
{
    public ProcessStartInfo Create(string workerDll, string archivePath)
    {
        if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
            throw new PlatformNotSupportedException("Isolated archive reading is available on macOS ARM64.");
        if (!File.Exists("/usr/bin/sandbox-exec")) throw new PlatformNotSupportedException("The system sandbox is unavailable. The read did not start.");
        workerDll = Path.GetFullPath(workerDll); archivePath = Path.GetFullPath(archivePath);
        if (!File.Exists(workerDll)) throw new FileNotFoundException("The worker is missing. Build WolvenKit Avalonia locally first.", workerDll);
        var dotnet = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "../../../dotnet"));
        var workerDir = Path.GetDirectoryName(workerDll)!; var runtimeRoot = Path.GetDirectoryName(dotnet)!;
        string Q(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        // No network or filesystem writes. Executable access is restricted to the initial .NET host.
        var reads = $"(subpath {Q(workerDir)}) (subpath {Q(runtimeRoot)}) (subpath \"/System\") (subpath \"/usr/lib\") (subpath \"/usr/share\") (literal {Q(archivePath)}) (literal \"/dev/urandom\") (literal \"/dev/random\") (literal \"/dev/null\") (literal \"/\")";
        var profile = $"(version 1) (deny default) (allow file-read-metadata) (allow file-read-data {reads}) (allow file-map-executable {reads}) (allow process-exec (literal {Q(dotnet)})) (allow process-info* (target self)) (allow signal (target self)) (allow sysctl-read) (allow mach-lookup) (allow ipc-posix-shm)";
        var info = new ProcessStartInfo("/usr/bin/sandbox-exec") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = workerDir, CreateNoWindow = true };
        foreach (var argument in new[] { "-p", profile, dotnet, workerDll, archivePath }) info.ArgumentList.Add(argument);
        info.Environment.Clear(); info.Environment["DOTNET_ROOT"] = runtimeRoot;
        info.Environment["DOTNET_EnableDiagnostics"] = "0"; info.Environment["DOTNET_GCHeapHardLimit"] = "30000000";
        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"; return info;
    }
}
