using WolvenKit.Application;

namespace WolvenKit.Sandbox.Linux;

internal static class BubblewrapPolicy
{
    internal const string Executable = "/usr/bin/bwrap";
    internal const string Archive = "/input/selected.archive";
    internal const string RuntimeHost = "/runtime/dotnet";

    internal static string WorkerAssembly(WorkerDeployment deployment) =>
        "/worker/" + Path.GetFileName(deployment.WorkerAssemblyPath);

    internal static string[] Arguments(WorkerDeployment deployment, IEnumerable<(string Source, string Target)> libraries)
    {
        List<string> arguments =
        [
            Executable, "--unshare-user", "--disable-userns", "--unshare-pid", "--unshare-net",
            "--unshare-ipc", "--unshare-uts", "--die-with-parent", "--new-session", "--clearenv",
            "--cap-drop", "ALL", "--ro-bind", deployment.WorkerRoot, "/worker",
            "--ro-bind", deployment.RuntimeRoot, "/runtime", "--ro-bind-fd", "4", Archive,
            "--proc", "/proc", "--remount-ro", "/proc", "--ro-bind", "/dev/null", "/dev/null",
            "--ro-bind", "/dev/urandom", "/dev/urandom", "--ro-bind", "/dev/random", "/dev/random",
            "--info-fd", "3",
        ];
        foreach (var (source, target) in libraries)
            arguments.AddRange(["--ro-bind", source, target]);
        arguments.AddRange([
            "--setenv", "DOTNET_ROOT", "/runtime",
            "--setenv", "DOTNET_EnableDiagnostics", "0",
            "--setenv", "DOTNET_GCHeapHardLimit", "30000000",
            "--setenv", "DOTNET_CLI_TELEMETRY_OPTOUT", "1",
            "--chdir", "/worker", "--remount-ro", "/", "--",
            RuntimeHost, WorkerAssembly(deployment), Archive
        ]);
        return arguments.ToArray();
    }

    internal static (string Source, string Target)[] SystemLibraries()
    {
        const string sourceRoot = "/usr/lib/aarch64-linux-gnu";
        const string sandboxRoot = "/lib/aarch64-linux-gnu";
        string[] names =
        [
            "ld-linux-aarch64.so.1", "libc.so.6", "libm.so.6", "libpthread.so.0", "libdl.so.2", "librt.so.1",
            "libstdc++.so.6", "libgcc_s.so.1", "libz.so.1", "libssl.so.3", "libcrypto.so.3",
            "libicudata.so.78", "libicui18n.so.78", "libicuuc.so.78"
        ];
        var mounts = names.Select(name => (Source: $"{sourceRoot}/{name}", Target: $"{sandboxRoot}/{name}"))
            .Append((Source: $"{sourceRoot}/ld-linux-aarch64.so.1", Target: "/lib/ld-linux-aarch64.so.1")).ToArray();
        if (mounts.Any(mount => !File.Exists(mount.Source)))
            throw new WorkerSandboxException(SandboxFailureReason.Unavailable, "A required Ubuntu ARM64 runtime library is missing.");
        return mounts;
    }
}
