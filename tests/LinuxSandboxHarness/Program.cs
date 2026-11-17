using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Security.Cryptography;
using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Sandbox;
using WolvenKit.Sandbox.Linux;

if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
    return 2;

var assembly = Assembly.GetEntryAssembly()!.Location;
if (args is ["--descendant"])
{
    var memory = new byte[96 * 1024 * 1024];
    for (var offset = 0; offset < memory.Length; offset += Environment.SystemPageSize)
        memory[offset] = 1;
    Console.WriteLine("READY");
    await Task.Delay(Timeout.InfiniteTimeSpan);
    GC.KeepAlive(memory);
    return 0;
}

if (args is ["--orphan"])
{
    using var child = StartDescendant(assembly, redirect: false);
    return 0;
}

if (args is ["/input/selected.archive"])
{
    var mode = File.ReadAllText(args[0]);
    switch (mode)
    {
        case "isolation":
            return await IsolationProbeAsync();
        case "descendant":
        case "watchdog":
            using (var child = StartDescendant(assembly))
            {
                Require(await child.StandardOutput.ReadLineAsync() == "READY", "Descendant did not allocate its test memory.");
                if (mode == "descendant")
                    Console.WriteLine("READY");
                await child.WaitForExitAsync();
            }
            return 0;
        case "reparent":
            using (var child = StartDescendant(assembly, "--orphan"))
            {
                Require(await child.StandardOutput.ReadLineAsync() == "READY", "Reparented descendant did not start.");
                await child.WaitForExitAsync();
                Console.WriteLine("READY");
                await Task.Delay(Timeout.InfiniteTimeSpan);
            }
            return 0;
        case "silent":
            await Task.Delay(Timeout.InfiniteTimeSpan);
            return 0;
        case "native-crash":
            await FrameProtocol.ReadAsync<WorkerRequest>(Console.OpenStandardInput(), CancellationToken.None);
            Require(NativeProbe.SetDumpable(4, 0, 0, 0, 0) == 0, "Could not disable core dumps for the crash fixture.");
            NativeProbe.Abort();
            return 1;
        case "oversized":
            await FrameProtocol.ReadAsync<WorkerRequest>(Console.OpenStandardInput(), CancellationToken.None);
            var header = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(header, FrameProtocol.MaxFrameBytes + 1);
            await Console.OpenStandardOutput().WriteAsync(header);
            await Task.Delay(Timeout.InfiniteTimeSpan);
            return 0;
        case "reply":
            var input = Console.OpenStandardInput();
            var output = Console.OpenStandardOutput();
            while (await FrameProtocol.ReadAsync<WorkerRequest>(input, CancellationToken.None) is not null)
                await FrameProtocol.WriteAsync(output, new WorkerResponse(true, Archive: new("probe", [])), CancellationToken.None);
            return 0;
        case "hold":
            Console.WriteLine("READY");
            await Task.Delay(Timeout.InfiniteTimeSpan);
            return 0;
        default:
            return 1;
    }
}

if (args is ["--worker", var worker, var gameRoot])
    return await RunWorkerAsync(worker, gameRoot);

var deployment = DeploymentValidator.CreateCurrent(assembly);
var launcher = new LinuxWorkerSandboxLauncher();
if (args is ["--abrupt-parent", var file])
{
    using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    var session = await launcher.StartAsync(new(deployment, new(file), WorkerPolicy.Default), startup.Token);
    using var reader = new StreamReader(session.Output, leaveOpen: true);
    Require(await reader.ReadLineAsync(startup.Token) == "READY", "Worker did not start.");
    var workerIdentity = ProcessIdentity(session.Info.HostWorkerProcessId);
    var initIdentity = ProcessIdentity(workerIdentity.Parent);
    var supervisorIdentity = ProcessIdentity(session.Info.SupervisorProcessId);
    Require(initIdentity.Parent == supervisorIdentity.Pid, "Unexpected Linux namespace process tree.");
    Console.WriteLine(JsonSerializer.Serialize(new[] { workerIdentity, initIdentity, supervisorIdentity }));
    Console.Out.Flush();
    Environment.Exit(0);
}

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
var directory = Directory.CreateTempSubdirectory("wk-linux-sandbox-");
try
{
    var archive = Path.Combine(directory.FullName, "selected.archive");
    File.WriteAllText(archive, "isolation");
    var canary = Path.Combine(directory.FullName, "canary.txt");
    var second = Path.Combine(directory.FullName, "second.archive");
    var protectedFile = Path.Combine(directory.FullName, "protected.txt");
    File.WriteAllText(canary, "canary");
    File.WriteAllText(second, "second archive");
    File.WriteAllText(protectedFile, "protected");
    Require(File.ReadAllText(canary) == "canary" && File.ReadAllText(second) == "second archive", "Host file controls failed.");
    using (File.OpenWrite(archive)) { }
    using (File.OpenWrite(protectedFile)) { }
    var address4 = HostAddress(AddressFamily.InterNetwork);
    var address6 = HostAddress(AddressFamily.InterNetworkV6);
    using var tcp4 = new TcpListener(address4, 0);
    using var tcp6 = new TcpListener(address6, 0);
    using var udp4 = new UdpClient(new IPEndPoint(address4, 0));
    using var udp6 = new UdpClient(new IPEndPoint(address6, 0));
    tcp4.Start();
    tcp6.Start();
    await ProveTcpAsync(tcp4, deadline.Token);
    await ProveTcpAsync(tcp6, deadline.Token);
    await ProveUdpAsync(udp4, deadline.Token);
    await ProveUdpAsync(udp6, deadline.Token);

    Environment.SetEnvironmentVariable("WK_SANDBOX_TEST_SECRET", "synthetic sentinel");
    var request = new WorkerSandboxRequest(deployment, new(archive), WorkerPolicy.Default);
    await using (var session = await launcher.StartAsync(request, deadline.Token))
    {
        Require(session.Info.SupervisorProcessId != session.Info.HostWorkerProcessId, "Supervisor PID was mistaken for worker PID.");
        Console.WriteLine(JsonSerializer.Serialize(session.Info));
        using var writer = new StreamWriter(session.Input, leaveOpen: true);
        using var reader = new StreamReader(session.Output, leaveOpen: true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(new ProbeOptions(canary, second, protectedFile,
            address4.ToString(), address6.ToString(), ((IPEndPoint)tcp4.LocalEndpoint).Port,
            ((IPEndPoint)tcp6.LocalEndpoint).Port, ((IPEndPoint)udp4.Client.LocalEndPoint!).Port,
            ((IPEndPoint)udp6.Client.LocalEndPoint!).Port)).AsMemory(), deadline.Token);
        await writer.FlushAsync(deadline.Token);
        var checks = await reader.ReadToEndAsync(deadline.Token);
        Console.WriteLine(checks);
        Require((await session.Completion.WaitAsync(deadline.Token)).ExitCode == 0,
            "Isolation probe failed: " + await session.Diagnostics.WaitAsync(deadline.Token));
        foreach (var marker in new[] { "READ_SELECTED", "DENIED_CANARY", "DENIED_SECOND", "DENIED_SELECTED_WRITE",
                     "DENIED_PROTECTED_WRITE", "DENIED_NESTED_PID", "DENIED_TCP4", "DENIED_TCP6", "DENIED_UDP4", "DENIED_UDP6", "SECRET_ABSENT" })
            Require(checks.Contains(marker + "=True", StringComparison.Ordinal), marker + " failed.");
    }
    Require(File.ReadAllText(archive) == "isolation" && File.ReadAllText(protectedFile) == "protected", "Sandbox changed host fixtures.");
    File.WriteAllText(archive, "descendant");
    await using (var session = await launcher.StartAsync(request, deadline.Token))
    {
        using var reader = new StreamReader(session.Output, leaveOpen: true);
        Require(await reader.ReadLineAsync(deadline.Token) == "READY", "Sandbox descendant did not start.");
        var usage = await session.ReadResourceUsageAsync(deadline.Token);
        Require(usage.IsComplete && usage.TreeResidentBytes - usage.WorkerResidentBytes > 64L * 1024 * 1024,
            "Aggregate RSS did not include the resident descendant.");
        Console.WriteLine($"RSS worker={usage.WorkerResidentBytes} tree={usage.TreeResidentBytes}");
        await session.TerminateAsync(deadline.Token);
        Require(!Running(session.Info.HostWorkerProcessId), "Worker survived namespace termination.");
    }

    File.WriteAllText(archive, "reparent");
    await using (var session = await launcher.StartAsync(request, deadline.Token))
    {
        using var reader = new StreamReader(session.Output, leaveOpen: true);
        Require(await reader.ReadLineAsync(deadline.Token) == "READY", "Reparented descendant probe did not become ready.");
        var usage = await session.ReadResourceUsageAsync(deadline.Token);
        Require(usage.IsComplete && usage.TreeResidentBytes - usage.WorkerResidentBytes > 64L * 1024 * 1024,
            "Aggregate RSS lost the descendant after reparenting.");
        var init = ProcessIdentity(session.Info.HostWorkerProcessId).Parent;
        await session.TerminateAsync(deadline.Token);
        Require(!Running(init) && !Running(session.Info.HostWorkerProcessId), "A reparented process tree survived termination.");
        Console.WriteLine("PASS reparented resident descendant accounted for and terminated.");
    }

    await VerifyLifecycleAsync(deployment, launcher, archive, deadline.Token);
    File.WriteAllText(archive, "watchdog");
    await using (var client = new WorkerClient(deployment, launcher, new(TimeSpan.FromSeconds(10), 64L * 1024 * 1024)))
    {
        try { await client.OpenAsync(archive, deadline.Token); }
        catch (IOException error) when (error.Message.Contains("memory limit", StringComparison.Ordinal))
        {
            Console.WriteLine("PASS aggregate RSS watchdog terminated a real Linux worker tree.");
            goto MemoryTestDone;
        }
        throw new InvalidOperationException("Aggregate RSS watchdog did not terminate the worker.");
    }
MemoryTestDone:
    File.WriteAllText(archive, "hold");
    await CycleAsync();
    var descriptors = Directory.GetFileSystemEntries("/proc/self/fd").Length;
    for (var index = 0; index < 100; index++)
        await CycleAsync();
    var finalDescriptors = Directory.GetFileSystemEntries("/proc/self/fd").Length;
    Require(finalDescriptors <= descriptors, $"Descriptor count grew from {descriptors} to {finalDescriptors}.");
    Console.WriteLine($"PASS 100 start/stop cycles; parent FD count {descriptors} -> {finalDescriptors}.");
    return 0;

    async Task CycleAsync()
    {
        await using var session = await launcher.StartAsync(request, deadline.Token);
        await session.TerminateAsync(deadline.Token);
        Require(!Running(session.Info.HostWorkerProcessId), "A worker survived session teardown.");
    }
}
finally { directory.Delete(recursive: true); }

static async Task VerifyLifecycleAsync(WorkerDeployment deployment, IWorkerSandboxLauncher launcher, string archive, CancellationToken token)
{
    var observed = new ObservedLauncher(launcher);
    File.WriteAllText(archive, "silent");
    await using (var client = new WorkerClient(deployment, observed))
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(token);
        var request = client.OpenAsync(archive, caller.Token);
        var info = await observed.Started.Task.WaitAsync(token);
        caller.Cancel();
        await ExpectAsync<OperationCanceledException>(request);
        Require(!Running(info.HostWorkerProcessId), "Cancelled worker survived.");

        File.WriteAllText(archive, "reply");
        observed.Reset();
        var reply = await client.OpenAsync(archive, token);
        Require(reply.Name == "probe", "The client did not restart after cancellation.");
        info = await observed.Started.Task.WaitAsync(token);
        await client.ReleaseAsync(token);
        Require(!Running(info.HostWorkerProcessId), "Released worker survived.");

        observed.Reset();
        await client.OpenAsync(archive, token);
        info = await observed.Started.Task.WaitAsync(token);
        await client.DisposeAsync();
        Require(!Running(info.HostWorkerProcessId), "Disposed worker survived.");
    }
    File.WriteAllText(archive, "silent");
    observed.Reset();
    await using (var client = new WorkerClient(deployment, observed, new(TimeSpan.FromSeconds(2), WorkerPolicy.Default.ResidentLimitBytes)))
    {
        await ExpectAsync<TimeoutException>(client.OpenAsync(archive, token));
        Require(!Running((await observed.Started.Task.WaitAsync(token)).HostWorkerProcessId), "Timed-out worker survived.");
    }
    await using (var client = new WorkerClient(deployment, observed))
    {
        File.WriteAllText(archive, "native-crash");
        observed.Reset();
        await ExpectAsync<IOException>(client.OpenAsync(archive, token));
        Require(!Running((await observed.Started.Task.WaitAsync(token)).HostWorkerProcessId), "Crashed worker survived.");

        File.WriteAllText(archive, "oversized");
        observed.Reset();
        await ExpectAsync<InvalidDataException>(client.OpenAsync(archive, token));
        Require(!Running((await observed.Started.Task.WaitAsync(token)).HostWorkerProcessId), "Worker survived a rejected frame.");
    }
    Console.WriteLine("PASS caller cancellation, restart, release, dispose, deadline, native abort and oversized frame.");
}

static async Task ExpectAsync<T>(Task request) where T : Exception
{
    try { await request; }
    catch (T error) when (error is not WorkerSandboxException) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}.");
}

static async Task<int> RunWorkerAsync(string worker, string gameRoot)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
    var token = deadline.Token;
    var main = Path.Combine(gameRoot, "content", "basegame_2_mainmenu.archive");
    var ep1 = Path.Combine(gameRoot, "ep1", "lang_en_text.archive");
    var before = new[] { Fingerprint(main), Fingerprint(ep1) };
    await using (var client = new WorkerClient(DeploymentValidator.CreateCurrent(worker), SandboxPlatformFactory.CreateCurrent()))
    {
        var mainListing = await client.OpenAsync(main, token);
        var area = mainListing.Entries.Single(entry => entry.Hash == 3455029899320304452UL);
        Require(mainListing.Entries.Count == 53 && area.Name.EndsWith("04_main_menu.areas", StringComparison.Ordinal),
            "Main menu archive inventory differs from the original reader.");
        var areaDoc = await client.ReadAsync(main, area.Hash, token);
        Require(areaDoc.RootType == "gameAreaResource" &&
            areaDoc.Properties.Any(p => p.Name == "cookingPlatform" && p.Value == "PLATFORM_Mac"),
            "Main menu area did not match the expected RED4 document.");
        var sector = await client.ReadAsync(main, 16119896865554321166UL, token);
        Require(sector.RootType == "worldStreamingSector" && sector.BufferCount >= 2,
            "Streaming sector did not match the expected RED4 document.");
        var ep1Listing = await client.OpenAsync(ep1, token);
        Require(ep1Listing.Entries.Count == 717, "Expansion archive inventory differs from the original reader.");
        var json = await client.ReadAsync(ep1, 15467194099957894677UL, token);
        Require(json.RootType == "JsonResource" && Flatten(json.Properties).Any(p => p.Name == "femaleVariant" && p.Value == "[Pet]"),
            "Expansion JSON did not match the expected RED4 document.");
        Console.WriteLine($"Archive entries: {mainListing.Entries.Count}, {ep1Listing.Entries.Count}");
        Console.WriteLine($"CR2W roots: {areaDoc.RootType}, {sector.RootType}, {json.RootType}");
    }
    Require(before.SequenceEqual(new[] { Fingerprint(main), Fingerprint(ep1) }), "Sandbox changed a real archive.");
    Console.WriteLine("PASS original Core/RED4 archive and CR2W reads with unchanged input hashes and mtimes.");
    return 0;
}

static (DateTime Modified, string Sha256) Fingerprint(string path)
{
    using var input = File.OpenRead(path);
    return (File.GetLastWriteTimeUtc(path), Convert.ToHexString(SHA256.HashData(input)));
}

static IEnumerable<PropertyNode> Flatten(IEnumerable<PropertyNode> nodes) =>
    nodes.SelectMany(node => new[] { node }.Concat(Flatten(node.Children)));

static async Task<int> IsolationProbeAsync()
{
    Console.WriteLine("READ_SELECTED=True");
    var options = JsonSerializer.Deserialize<ProbeOptions>(await Console.In.ReadLineAsync() ?? "")
        ?? throw new InvalidDataException("Missing Linux probe options.");
    var checks = new Dictionary<string, bool>
    {
        ["DENIED_CANARY"] = FileDenied(() => File.ReadAllText(options.Canary)),
        ["DENIED_SECOND"] = FileDenied(() => File.ReadAllText(options.Second)),
        ["DENIED_SELECTED_WRITE"] = FileDenied(() => File.WriteAllText("/input/selected.archive", "forbidden")),
        ["DENIED_PROTECTED_WRITE"] = FileDenied(() => File.WriteAllText(options.Protected, "forbidden")),
        ["DENIED_NESTED_PID"] = NativeProbe.Unshare(0x20000000) == -1 && Marshal.GetLastPInvokeError() == 1,
        ["DENIED_TCP4"] = await NetworkDeniedAsync(options.Address4, options.Tcp4, SocketType.Stream),
        ["DENIED_TCP6"] = await NetworkDeniedAsync(options.Address6, options.Tcp6, SocketType.Stream),
        ["DENIED_UDP4"] = await NetworkDeniedAsync(options.Address4, options.Udp4, SocketType.Dgram),
        ["DENIED_UDP6"] = await NetworkDeniedAsync(options.Address6, options.Udp6, SocketType.Dgram),
        ["SECRET_ABSENT"] = Environment.GetEnvironmentVariable("WK_SANDBOX_TEST_SECRET") is null
    };
    foreach (var (name, pass) in checks)
        Console.WriteLine($"{name}={pass}");
    return checks.Values.All(pass => pass) ? 0 : 1;
}

static async Task<bool> NetworkDeniedAsync(string host, int port, SocketType type)
{
    var address = IPAddress.Parse(host);
    using var socket = new Socket(address.AddressFamily, type, type == SocketType.Stream ? ProtocolType.Tcp : ProtocolType.Udp);
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
    try { await socket.ConnectAsync(new IPEndPoint(address, port), timeout.Token); }
    catch (SocketException error) when (error.SocketErrorCode is SocketError.NetworkUnreachable or SocketError.HostUnreachable or SocketError.AccessDenied)
    { return true; }
    return false;
}

static bool FileDenied(Action action)
{
    try { action(); }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return true; }
    return false;
}

static IPAddress HostAddress(AddressFamily family) => NetworkInterface.GetAllNetworkInterfaces()
    .SelectMany(network => network.GetIPProperties().UnicastAddresses)
    .Select(unicast => unicast.Address)
    .First(address => address.AddressFamily == family && !IPAddress.IsLoopback(address) && !address.IsIPv6LinkLocal);

static async Task ProveTcpAsync(TcpListener server, CancellationToken token)
{
    var endpoint = (IPEndPoint)server.LocalEndpoint;
    using var client = new TcpClient(endpoint.AddressFamily);
    await client.ConnectAsync(endpoint.Address, endpoint.Port, token);
    using var accepted = await server.AcceptTcpClientAsync(token);
    Require(accepted.Connected, "TCP host positive control failed.");
}

static async Task ProveUdpAsync(UdpClient server, CancellationToken token)
{
    var endpoint = (IPEndPoint)server.Client.LocalEndPoint!;
    using var client = new UdpClient(endpoint.AddressFamily);
    await client.SendAsync(new byte[] { 1 }, endpoint, token);
    Require((await server.ReceiveAsync(token)).Buffer.SequenceEqual(new byte[] { 1 }), "UDP host positive control failed.");
}

static Process StartDescendant(string entry, string mode = "--descendant", bool redirect = true)
{
    var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, RedirectStandardOutput = redirect };
    info.ArgumentList.Add(entry);
    info.ArgumentList.Add(mode);
    return Process.Start(info) ?? throw new InvalidOperationException("Could not start the descendant probe.");
}

static ProbeIdentity ProcessIdentity(int pid)
{
    var stat = File.ReadAllText($"/proc/{pid}/stat");
    var fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
    return new(pid, int.Parse(fields[1]), fields[19]);
}

static bool Running(int pid)
{
    var stat = $"/proc/{pid}/stat";
    try
    {
        var data = File.ReadAllText(stat);
        return data[data.LastIndexOf(')') + 2] != 'Z';
    }
    catch (FileNotFoundException) { return false; }
    catch (DirectoryNotFoundException) { return false; }
    catch (IOException) when (!Directory.Exists($"/proc/{pid}")) { return false; }
}

static void Require(bool condition, string failure)
{
    if (!condition)
        throw new InvalidOperationException(failure);
}

internal sealed record ProbeIdentity(int Pid, int Parent, string Start);

internal sealed record ProbeOptions(string Canary, string Second, string Protected, string Address4, string Address6,
    int Tcp4, int Tcp6, int Udp4, int Udp6);

internal sealed class ObservedLauncher(IWorkerSandboxLauncher launcher) : IWorkerSandboxLauncher
{
    internal TaskCompletionSource<SandboxSessionInfo> Started { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal void Reset() => Started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async ValueTask<IWorkerSandboxSession> StartAsync(WorkerSandboxRequest request, CancellationToken token)
    {
        var session = await launcher.StartAsync(request, token);
        Started.SetResult(session.Info);
        return session;
    }
}

internal static class NativeProbe
{
    [DllImport("libc", EntryPoint = "unshare", SetLastError = true)]
    internal static extern int Unshare(int flags);

    [DllImport("libc", EntryPoint = "prctl")]
    internal static extern int SetDumpable(int option, nuint value, nuint unused1, nuint unused2, nuint unused3);

    [DllImport("libc", EntryPoint = "abort")]
    internal static extern void Abort();
}
