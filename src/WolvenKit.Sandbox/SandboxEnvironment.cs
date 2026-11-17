using System.Diagnostics;

namespace WolvenKit.Sandbox;

internal static class SandboxEnvironment
{
    internal static void Apply(ProcessStartInfo info, string runtimeRoot)
    {
        info.Environment.Clear();
        info.Environment["DOTNET_ROOT"] = runtimeRoot;
        info.Environment["DOTNET_EnableDiagnostics"] = "0";
        info.Environment["DOTNET_GCHeapHardLimit"] = "30000000";
        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
    }
}
