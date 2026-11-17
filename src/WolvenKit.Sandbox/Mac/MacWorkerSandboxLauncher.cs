using System.Diagnostics;
using System.Runtime.InteropServices;
using WolvenKit.Application;

namespace WolvenKit.Sandbox.Mac;

public sealed class MacWorkerSandboxLauncher : IWorkerSandboxLauncher
{
    private readonly string sandboxPath;
    private readonly string supervisorPath;

    internal const string SupervisorFile = "wk-macos-supervisor";

    public MacWorkerSandboxLauncher() : this("/usr/bin/sandbox-exec") { }

    internal MacWorkerSandboxLauncher(string sandboxPath, string? supervisorPath = null)
    {
        this.sandboxPath = sandboxPath;
        this.supervisorPath = supervisorPath ?? Path.Combine(AppContext.BaseDirectory, SupervisorFile);
    }

    public async ValueTask<IWorkerSandboxSession> StartAsync(WorkerSandboxRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
            throw new WorkerSandboxException(SandboxFailureReason.UnsupportedPlatform, "Isolated archive reading requires macOS ARM64.");
        if (!File.Exists(sandboxPath))
            throw new WorkerSandboxException(SandboxFailureReason.Unavailable, "The system sandbox is unavailable.");

        DeploymentValidator.Validate(request);
        var archive = request.Archive.CanonicalPath;
        if (new[] { "/System", "/usr/lib", "/usr/share", "/dev" }.Any(root => DeploymentValidator.Contains(root, archive)))
            throw DeploymentValidator.Invalid("The selected archive overlaps a sandbox system directory.");
        var identity = MacProcessInspection.IdentifyRegularFile(archive);
        var host = request.Deployment.RuntimeHostPath;
        var runtimeIdentity = MacProcessInspection.IdentifyRegularFile(host);
        var worker = request.Deployment.WorkerAssemblyPath;
        var workerIdentity = MacProcessInspection.IdentifyRegularFile(worker);

        if (!File.Exists(supervisorPath))
            throw new WorkerSandboxException(SandboxFailureReason.Unavailable, "The macOS supervisor is unavailable.");
        var supervisorIdentity = MacProcessInspection.IdentifyRegularFile(supervisorPath);

        token.ThrowIfCancellationRequested();
        MacSupervisorProcess supervisor;
        try
        {
            supervisor = MacSupervisorProcess.Start(supervisorPath, CreateStartInfo(request));
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            throw new WorkerSandboxException(SandboxFailureReason.SetupFailed, "Could not start the macOS supervisor.", error);
        }

        MacSandboxSession? session = null;
        try
        {
            var workerProcess = await supervisor.Ready.WaitAsync(token).ConfigureAwait(false);
            session = new MacSandboxSession(supervisor, workerProcess);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (session.Completion.IsCompleted || !MacProcessInspection.IsOwnedWorker(workerProcess, supervisor.Pid))
                    throw new WorkerSandboxException(SandboxFailureReason.IdentityLost, "The supervisor's Worker identity was lost during setup.");
                if (string.Equals(MacProcessInspection.ExecutablePath(workerProcess.Pid), host, StringComparison.Ordinal))
                    break;
                await Task.Delay(10, token).ConfigureAwait(false);
            }

            if (!MacProcessInspection.IsOwnedWorker(workerProcess, supervisor.Pid) ||
                MacProcessInspection.IdentifyRegularFile(supervisorPath) != supervisorIdentity ||
                MacProcessInspection.IdentifyRegularFile(archive) != identity ||
                MacProcessInspection.IdentifyRegularFile(host) != runtimeIdentity ||
                MacProcessInspection.IdentifyRegularFile(worker) != workerIdentity)
                throw new WorkerSandboxException(SandboxFailureReason.IdentityLost, "A sandbox identity changed during startup.");
            token.ThrowIfCancellationRequested();
            return session;
        }
        catch
        {
            if (session is not null)
                await session.DisposeAsync().ConfigureAwait(false);
            else
                await supervisor.DisposeFailedStartupAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal ProcessStartInfo CreateStartInfo(WorkerSandboxRequest request)
    {
        var deployment = request.Deployment;
        var dotnet = deployment.RuntimeHostPath;
        static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        var reads = $"(subpath {Quote(deployment.WorkerRoot)}) (subpath {Quote(deployment.RuntimeRoot)}) (subpath \"/System\") (subpath \"/usr/lib\") (subpath \"/usr/share\") (literal {Quote(request.Archive.CanonicalPath)}) (literal \"/dev/urandom\") (literal \"/dev/random\") (literal \"/dev/null\") (literal \"/\")";
        var profile = $"(version 1) (deny default) (allow file-read-metadata) (allow file-read-data {reads}) (allow file-map-executable {reads}) (allow process-exec (literal {Quote(dotnet)})) (allow process-info* (target self)) (allow signal (target self)) (allow sysctl-read) (allow mach-lookup) (allow ipc-posix-shm)";
        var info = new ProcessStartInfo(sandboxPath)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, WorkingDirectory = deployment.WorkerRoot, CreateNoWindow = true
        };
        foreach (var argument in new[] { "-p", profile, dotnet, deployment.WorkerAssemblyPath, request.Archive.CanonicalPath })
            info.ArgumentList.Add(argument);
        SandboxEnvironment.Apply(info, deployment.RuntimeRoot);
        return info;
    }
}
