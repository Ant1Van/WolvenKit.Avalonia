using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WolvenKit.Application;

namespace WolvenKit.Sandbox.Linux;

public sealed class LinuxWorkerSandboxLauncher : IWorkerSandboxLauncher
{
    public async ValueTask<IWorkerSandboxSession> StartAsync(WorkerSandboxRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
            throw new WorkerSandboxException(SandboxFailureReason.UnsupportedPlatform, "The Bubblewrap worker requires Linux ARM64.");
        if (!File.Exists(BubblewrapPolicy.Executable))
            throw new WorkerSandboxException(SandboxFailureReason.Unavailable, "Bubblewrap is unavailable.");

        DeploymentValidator.Validate(request);
        var deployment = request.Deployment;
        RejectBroadRoot(deployment.WorkerRoot);
        RejectBroadRoot(deployment.RuntimeRoot);
        if (DeploymentValidator.Contains(deployment.WorkerRoot, deployment.RuntimeRoot) ||
            DeploymentValidator.Contains(deployment.RuntimeRoot, deployment.WorkerRoot))
            throw DeploymentValidator.Invalid("Worker and runtime mounts must be separate.");

        var bridgePath = Path.Combine(deployment.WorkerRoot, "native/linux-arm64/libwkspawn.so");
        if (!File.Exists(bridgePath))
            throw new WorkerSandboxException(SandboxFailureReason.Unavailable, "The Linux descriptor bridge is unavailable.");
        for (string? path = bridgePath; path is not null; path = Path.GetDirectoryName(path))
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw DeploymentValidator.Invalid("Symbolic links are not allowed in the Linux bridge path.");
        }

        var arguments = BubblewrapPolicy.Arguments(deployment, BubblewrapPolicy.SystemLibraries());
        LinuxDescriptorTransfer bridge;
        try { bridge = new LinuxDescriptorTransfer(bridgePath); }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            throw new WorkerSandboxException(SandboxFailureReason.Unavailable, "The Linux descriptor bridge cannot be loaded.", error);
        }
        LinuxSandboxSession? session = null;
        var pid = -1;
        try
        {
            using var selected = bridge.OpenArchive(request.Archive.CanonicalPath);
            using var input = new LinuxPipe();
            using var output = new LinuxPipe();
            using var diagnostics = new LinuxPipe();
            using var status = new LinuxPipe();
            token.ThrowIfCancellationRequested();
            pid = bridge.Start(arguments, input.Read, output.Write, diagnostics.Write, status.Write, selected);
            input.Read.Dispose();
            output.Write.Dispose();
            diagnostics.Write.Dispose();
            status.Write.Dispose();
            var supervisor = bridge.PinProcess(pid);
            session = new(bridge, pid, supervisor, input.TakeWrite(), output.TakeRead(), diagnostics.TakeRead());
            using var statusStream = status.TakeRead();
            await ConfirmStartupAsync(session, bridge, statusStream, request, token).ConfigureAwait(false);
            return session;
        }
        catch (Exception error)
        {
            if (session is not null)
                await session.DisposeAsync().ConfigureAwait(false);
            else
            {
                try
                {
                    if (pid > 0)
                    {
                        bridge.StopUnobservedChild(pid);
                        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                        while (bridge.PollExit(pid) is null)
                            await Task.Delay(20, limit.Token).ConfigureAwait(false);
                    }
                }
                finally { bridge.Dispose(); }
            }
            if (error is WorkerSandboxException or OperationCanceledException)
                throw;
            throw new WorkerSandboxException(SandboxFailureReason.SetupFailed, "Could not establish the Linux sandbox.", error);
        }
    }

    private static async Task ConfirmStartupAsync(LinuxSandboxSession session, LinuxDescriptorTransfer bridge,
        FileStream status, WorkerSandboxRequest request, CancellationToken token)
    {
        using var metadata = await ReadStatusAsync(status, token).ConfigureAwait(false);
        var info = metadata.RootElement;
        if (!info.TryGetProperty("child-pid", out var child) || !child.TryGetInt32(out var initPid) || initPid <= 1)
            throw InvalidIdentity("Bubblewrap did not identify a namespace init.");
        var supervisorPid = session.Info.SupervisorProcessId;
        var supervisor = LinuxProcessIdentity.Read(supervisorPid) ?? throw InvalidIdentity("Bubblewrap supervisor exited during setup.");
        var init = LinuxProcessIdentity.Read(initPid) ?? throw InvalidIdentity("Bubblewrap namespace init exited during setup.");
        if (!init.IsChildOf(supervisor) ||
            !bridge.MatchesFile($"/proc/{supervisorPid}/exe", BubblewrapPolicy.Executable) ||
            !bridge.MatchesFile($"/proc/{initPid}/exe", BubblewrapPolicy.Executable))
            throw InvalidIdentity("Bubblewrap namespace init is outside the expected process tree.");

        var namespaceHandle = bridge.PinProcess(initPid);
        try
        {
            if (LinuxProcessIdentity.Read(initPid) is not { } pinned || !init.IsSameProcess(pinned))
                throw InvalidIdentity("The namespace init changed before it was pinned.");
            session.OwnNamespace(init, namespaceHandle);
        }
        catch
        {
            namespaceHandle.Dispose();
            throw;
        }
        foreach (var name in new[] { "pid", "net", "mnt", "ipc", "uts", "user" })
        {
            var sandboxNamespace = Namespace(initPid, name);
            if (sandboxNamespace == Namespace(Environment.ProcessId, name) ||
                (name != "user" && (!info.TryGetProperty($"{name}-namespace", out var expected) ||
                    !expected.TryGetUInt64(out var number) || sandboxNamespace != $"{name}:[{number}]")))
                throw InvalidIdentity($"Could not verify the private {name} namespace.");
        }

        var runtime = request.Deployment.RuntimeHostPath;
        var command = new[] { BubblewrapPolicy.RuntimeHost, BubblewrapPolicy.WorkerAssembly(request.Deployment), BubblewrapPolicy.Archive };
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (session.Completion.IsCompleted)
                throw new WorkerSandboxException(SandboxFailureReason.SetupFailed, "Bubblewrap exited before the worker became ready.");
            var workers = ProcfsResourceAccountant.Snapshot(token).Where(p => p.IsChildOf(init) &&
                bridge.MatchesFile($"/proc/{p.Pid}/exe", runtime) && ReadCommand(p.Pid).SequenceEqual(command)).ToArray();
            if (workers.Length > 1)
                throw InvalidIdentity("Multiple processes matched the worker entry point.");
            if (workers.SingleOrDefault() is { Pid: > 0 } worker)
            {
                if (Namespace(worker.Pid, "pid") != Namespace(initPid, "pid") ||
                    Namespace(worker.Pid, "net") != Namespace(initPid, "net") ||
                    Namespace(worker.Pid, "user") != Namespace(initPid, "user") ||
                    LinuxProcessIdentity.Read(worker.Pid) is not { } current || !worker.IsSameProcess(current))
                    throw InvalidIdentity("The worker identity does not match the Bubblewrap namespaces.");
                var descriptor = status.SafeFileHandle.DangerousGetHandle().ToInt32();
                if (bridge.MatchesFile($"/proc/self/fd/{descriptor}", $"/proc/{worker.Pid}/fd/3"))
                    throw InvalidIdentity("The Bubblewrap bootstrap descriptor remained in the worker.");
                session.SetWorker(worker);
                return;
            }
            await Task.Delay(20, token).ConfigureAwait(false);
        }
    }

    private static async Task<JsonDocument> ReadStatusAsync(Stream stream, CancellationToken token)
    {
        var bytes = new byte[4097];
        var used = 0;
        while (used < bytes.Length)
        {
            var count = await stream.ReadAsync(bytes.AsMemory(used), token).AsTask().WaitAsync(token).ConfigureAwait(false);
            if (count == 0)
                break;
            used += count;
        }
        if (used == 0 || used == bytes.Length)
            throw InvalidIdentity("Bubblewrap status is empty or exceeded the bootstrap limit.");
        return JsonDocument.Parse(bytes.AsMemory(0, used));
    }

    private static string[] ReadCommand(int pid)
    {
        var bytes = new byte[4097];
        using var input = File.OpenRead($"/proc/{pid}/cmdline");
        var read = input.ReadAtLeast(bytes, bytes.Length, false);
        return read < bytes.Length ? Encoding.UTF8.GetString(bytes, 0, read).Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
    }

    private static string Namespace(int pid, string name) =>
        new FileInfo($"/proc/{pid}/ns/{name}").LinkTarget ?? throw InvalidIdentity("Could not read a Linux namespace identity.");

    private static void RejectBroadRoot(string path)
    {
        if (new[] { "/", "/home", "/usr", "/usr/lib", "/lib", "/etc", "/run", "/tmp", "/var", "/dev", "/proc", "/sys",
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }.Contains(path, StringComparer.Ordinal))
            throw DeploymentValidator.Invalid("A broad system or home directory cannot be mounted as a sandbox deployment.");
    }

    private static WorkerSandboxException InvalidIdentity(string message) =>
        new(SandboxFailureReason.IdentityLost, message);
}
