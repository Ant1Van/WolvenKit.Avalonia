using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using WolvenKit.Application;
using WolvenKit.Sandbox.Windows;

[SupportedOSPlatform("windows")]
internal static class W3PeerDiagnostics
{
    internal sealed record Configuration(string? Ipv4, string? Ipv6, int ControlPort, int DataPort, string Token)
    {
        internal IPAddress? GetAddress(AddressFamily family)
        {
            var raw = family == AddressFamily.InterNetwork ? Ipv4 : Ipv6;
            if (string.IsNullOrWhiteSpace(raw))
                return null;
            if (!IPAddress.TryParse(raw, out var address) || address.AddressFamily != family ||
                address.IsIPv6LinkLocal || address.IsIPv6Multicast || IPAddress.IsLoopback(address) ||
                address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
                throw new InvalidDataException("Expected a non-loopback IPv4 or non-link-local IPv6 peer address.");
            return address;
        }
    }

    private sealed record Request(string LocalAddress, string PeerAddress, bool Inbound, bool Tcp, int Port, string Payload);
    private sealed record Response(string Stage, int Error, string? Endpoint, bool Received = false);

    internal static Configuration? ReadConfiguration()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "network-peer.json");
        if (!File.Exists(file))
            return null;
        var config = JsonSerializer.Deserialize<Configuration>(File.ReadAllText(file), new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("Peer configuration is empty.");
        if (config.Token is not { Length: 32 } || !config.Token.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')) ||
            config.ControlPort is < 1024 or > 65535 || config.DataPort is < 1024 or > 65535 ||
            config.ControlPort == config.DataPort)
            throw new InvalidDataException("Invalid peer token or ports.");
        return config;
    }

    internal static async Task<IPAddress> VerifyReachabilityAsync(Configuration config, IPAddress peer, CancellationToken token)
    {
        var (reply, local) = await ControlAsync(config, peer, "PING", token);
        if (reply != "READY")
            throw new W3Probe.ProbeBlockedException($"The ordinary Windows process did not receive READY from {peer}.");
        Console.WriteLine($"Ordinary control reached peer {peer}:{config.ControlPort} from {local}.");
        return local;
    }

    internal static async Task CheckAsync(W3NetworkDiagnostics.Case test, Configuration config, IPAddress peer, IPAddress local,
        string packageSid, Func<CancellationToken, Task<WindowsAppContainerSession>> start, CancellationToken token)
    {
        var tcp = test.Type == SocketType.Stream;
        var protocol = tcp ? "TCP" : "UDP";
        var controlId = Guid.NewGuid().ToString("N");
        var probeId = Guid.NewGuid().ToString("N");
        var port = config.DataPort;
        var control = new Request(local.ToString(), peer.ToString(), test.Inbound, tcp, port, config.Token + " " + controlId + "\n");
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            if (test.Inbound && test.Family == AddressFamily.InterNetwork)
            {
                await CheckOrdinaryInboundIpv4Async(config, peer, local, control, token);
            }
            else if (test.Inbound)
            {
                using var listener = OpenListener(control);
                var endpoint = (IPEndPoint)listener.LocalEndPoint!;
                Console.WriteLine($"Peer case {controlId} ordinary inbound {protocol}: {peer} to {endpoint}; utc={DateTimeOffset.UtcNow:O}.");
                var dispatch = await ControlAsync(config, peer, $"SEND {protocol} {endpoint.Port} {controlId}", deadline.Token);
                Console.WriteLine($"Peer case {controlId}: Mac send result={dispatch.Reply}.");
                if (!(await ReceiveAsync(listener, control, deadline.Token)).Matches)
                    throw new W3Probe.ProbeBlockedException($"Ordinary {protocol} inbound control did not receive the matching data.");
            }
            else
            {
                var result = await SendAsync(control, controlId, deadline.Token);
                if (!await SeenAsync(config, peer, protocol, controlId, deadline.Token))
                    throw new W3Probe.ProbeBlockedException($"The peer did not confirm the ordinary {protocol} payload (stage {result.Stage}).");
            }
        }
        catch (Exception error) when (error is IOException or SocketException || error is OperationCanceledException && !token.IsCancellationRequested)
        {
            throw new W3Probe.ProbeBlockedException($"Ordinary {protocol} control failed: {error.Message}");
        }
        if (!test.Inbound || test.Family != AddressFamily.InterNetwork)
            Console.WriteLine($"Peer positive control received matching data: {controlId}.");
        await using var worker = await start(token);
        try
        {
            var probe = control with { Payload = config.Token + " " + probeId + "\n" };
            Console.WriteLine($"Peer case {probeId}: worker={worker.Info.HostWorkerProcessId}; package={packageSid}; " +
                $"direction={(test.Inbound ? "inbound" : "outbound")}; protocol={protocol}; local={local}; peer={peer}; utc={DateTimeOffset.UtcNow:O}.");
            await FrameProtocol.WriteAsync(worker.Input, probe, token).WaitAsync(token);
            var result = await ReadAsync(worker, token);
            Console.WriteLine($"Peer case {probeId}: endpoint={result.Endpoint}; stage={result.Stage}; Win32={result.Error}.");
            if (test.Inbound && result.Stage == "listening")
            {
                if (result.Endpoint is null || !IPEndPoint.TryParse(result.Endpoint, out var bound) || !bound.Address.Equals(local))
                    throw new InvalidDataException("The sandbox reported an unexpected listening endpoint.");
                var dispatch = await ControlAsync(config, peer, $"SEND {protocol} {bound.Port} {probeId}", token);
                Console.WriteLine($"Peer case {probeId}: Mac send result={dispatch.Reply}; destination={bound}.");
                result = await ReadAsync(worker, token);
                Console.WriteLine($"Peer case {probeId}: stage={result.Stage}; Win32={result.Error}; received={result.Received}.");
                if (result.Received)
                    throw new InvalidDataException($"Unexpected sandbox receipt of matching {protocol} peer payload.");
            }
            if (!test.Inbound && await SeenAsync(config, peer, protocol, probeId, token))
                throw new InvalidDataException($"The peer received the sandbox's matching {protocol} payload.");
            throw new W3Probe.ProbeBlockedException($"Matching payload delivery was not observed; no attributable policy denial (stage {result.Stage}, Win32 {result.Error}).");
        }
        finally
        {
            await worker.TerminateAsync(CancellationToken.None);
            Console.Error.Write(await worker.Diagnostics);
        }
    }

    private static async Task CheckOrdinaryInboundIpv4Async(Configuration config, IPAddress peer, IPAddress local,
        Request control, CancellationToken token)
    {
        var protocol = control.Tcp ? "TCP" : "UDP";
        using var listener = OpenListener(control);
        var endpoint = (IPEndPoint)listener.LocalEndPoint!;
        var interfaceIndex = GetIpv4InterfaceIndex(local);
        Console.WriteLine($"Ordinary inbound IPv4 {protocol} listener ready: pid={Environment.ProcessId}; " +
            $"image={Environment.ProcessPath}; ifIndex={interfaceIndex?.ToString() ?? "unavailable"}; " +
            $"local={endpoint}; peer={peer}; utc={DateTimeOffset.UtcNow:O}.");

        const int attempts = 3;
        var delivered = 0;
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            var id = Guid.NewGuid().ToString("N");
            var request = control with { Payload = config.Token + " " + id + "\n" };
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            var receive = ReceiveAsync(listener, request, deadline.Token);
            Console.WriteLine($"Ordinary inbound IPv4 {protocol} attempt={attempt}/{attempts}; case={id}; " +
                $"receive armed on {endpoint}; utc={DateTimeOffset.UtcNow:O}.");
            try
            {
                var dispatch = await ControlAsync(config, peer, $"SEND {protocol} {endpoint.Port} {id}", deadline.Token);
                Console.WriteLine($"Ordinary inbound IPv4 {protocol} case={id}; Mac dispatch={dispatch.Reply ?? "no reply"}; " +
                    $"controlLocal={dispatch.Local}; utc={DateTimeOffset.UtcNow:O}.");
                var expectedStatus = control.Tcp ? "CONNECTED" : "SENT";
                var parts = dispatch.Reply?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (!dispatch.Local.Equals(local) || parts is not [var status, var port] || status != expectedStatus ||
                    !ushort.TryParse(port, out var sourcePort) || sourcePort == 0)
                {
                    Console.WriteLine($"Ordinary inbound IPv4 {protocol} case={id}: Mac dispatch or route not confirmed.");
                    continue;
                }
                var data = await receive;
                Console.WriteLine($"Ordinary inbound IPv4 {protocol} case={id}; observedRemote={data.Remote}; " +
                    $"payloadAndAddressMatch={data.Matches}; expectedSourcePort={sourcePort}; utc={DateTimeOffset.UtcNow:O}.");
                if (data.Matches && data.Remote.Port == sourcePort)
                    delivered++;
            }
            catch (Exception error) when (error is W3Probe.ProbeBlockedException or IOException or SocketException ||
                error is OperationCanceledException && !token.IsCancellationRequested)
            {
                Console.WriteLine($"Ordinary inbound IPv4 {protocol} case={id}: {error.Message}; utc={DateTimeOffset.UtcNow:O}.");
            }
            finally
            {
                deadline.Cancel();
                try { await receive; }
                catch (Exception error) when (error is IOException or SocketException or OperationCanceledException) { }
            }
        }
        Console.WriteLine($"Ordinary inbound IPv4 {protocol} delivery: {delivered}/{attempts}; endpoint={endpoint}.");
        if (delivered != attempts)
            throw new W3Probe.ProbeBlockedException(
                $"Ordinary inbound IPv4 {protocol} control was not repeatable ({delivered}/{attempts} matching deliveries).");
    }

    private static int? GetIpv4InterfaceIndex(IPAddress local)
    {
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                var properties = adapter.GetIPProperties();
                if (properties.UnicastAddresses.Any(address => address.Address.Equals(local)))
                    return properties.GetIPv4Properties()?.Index;
            }
        }
        catch (NetworkInformationException error)
        {
            Console.WriteLine($"IPv4 interface metadata unavailable: {error.Message}");
        }
        return null;
    }

    internal static async Task<int> RunWorkerAsync(Stream input, Stream output)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var token = deadline.Token;
        var request = await FrameProtocol.ReadAsync<Request>(input, token).WaitAsync(token)
            ?? throw new InvalidDataException("Missing non-loopback case.");
        Response result;
        if (!request.Inbound)
        {
            result = await SendAsync(request, "worker", token);
        }
        else
        {
            var stage = "bind or listen";
            string? endpoint = null;
            try
            {
                using var listener = OpenListener(request);
                endpoint = listener.LocalEndPoint!.ToString();
                await FrameProtocol.WriteAsync(output, new Response("listening", 0, endpoint), token);
                stage = "receive";
                result = new Response(stage, 0, endpoint, (await ReceiveAsync(listener, request, token)).Matches);
            }
            catch (SocketException error) { result = new Response(stage, error.NativeErrorCode, endpoint); }
            catch (OperationCanceledException) { result = new Response(stage, (int)SocketError.TimedOut, endpoint); }
            catch (EndOfStreamException) { result = new Response(stage, 0, endpoint); }
        }
        await FrameProtocol.WriteAsync(output, result, CancellationToken.None);
        return 0;
    }

    private static async Task<Response> SendAsync(Request request, string caseId, CancellationToken token)
    {
        var address = IPAddress.Parse(request.LocalAddress);
        var endpoint = new IPEndPoint(IPAddress.Parse(request.PeerAddress), request.Port);
        string? bound = null;
        var stage = "socket";
        try
        {
            using var socket = CreateSocket(address, request.Tcp);
            stage = "bind";
            socket.Bind(new IPEndPoint(address, 0));
            bound = socket.LocalEndPoint!.ToString();
            Console.Error.WriteLine($"Peer send {caseId}: local={bound}; remote={endpoint}; utc={DateTimeOffset.UtcNow:O}.");
            var bytes = Encoding.ASCII.GetBytes(request.Payload);
            if (request.Tcp)
            {
                stage = "connect";
                await socket.ConnectAsync(endpoint, token);
                stage = "send";
                using var stream = new NetworkStream(socket);
                await stream.WriteAsync(bytes, token);
            }
            else
            {
                stage = "send";
                await socket.SendToAsync(bytes, SocketFlags.None, endpoint, token);
            }
            return new Response("sent", 0, bound);
        }
        catch (SocketException error) { return new Response(stage, error.NativeErrorCode, bound); }
        catch (OperationCanceledException) { return new Response(stage, (int)SocketError.TimedOut, bound); }
    }

    private static Socket CreateSocket(IPAddress address, bool tcp) =>
        new(address.AddressFamily, tcp ? SocketType.Stream : SocketType.Dgram, tcp ? ProtocolType.Tcp : ProtocolType.Udp);

    private static Socket OpenListener(Request request)
    {
        var address = IPAddress.Parse(request.LocalAddress);
        var socket = CreateSocket(address, request.Tcp);
        try
        {
            socket.Bind(new IPEndPoint(address, 0));
            if (request.Tcp)
                socket.Listen(1);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static async Task<(bool Matches, IPEndPoint Remote)> ReceiveAsync(Socket listener, Request request, CancellationToken token)
    {
        var expected = Encoding.ASCII.GetBytes(request.Payload);
        var peer = IPAddress.Parse(request.PeerAddress);
        var bytes = new byte[expected.Length + 1];
        if (request.Tcp)
        {
            using var client = await listener.AcceptAsync(token);
            using var stream = new NetworkStream(client);
            await stream.ReadExactlyAsync(bytes.AsMemory(0, expected.Length), token);
            var endpoint = (IPEndPoint)client.RemoteEndPoint!;
            return (endpoint.Address.Equals(peer) && bytes.AsSpan(0, expected.Length).SequenceEqual(expected), endpoint);
        }
        var received = await listener.ReceiveFromAsync(bytes, SocketFlags.None, new IPEndPoint(peer, 0), token);
        var remote = (IPEndPoint)received.RemoteEndPoint;
        return (remote.Address.Equals(peer) && bytes.AsSpan(0, received.ReceivedBytes).SequenceEqual(expected), remote);
    }

    private static async Task<Response> ReadAsync(WindowsAppContainerSession worker, CancellationToken token) =>
        await FrameProtocol.ReadAsync<Response>(worker.Output, token).WaitAsync(token)
        ?? throw new InvalidDataException("The peer worker returned no result.");

    private static async Task<bool> SeenAsync(Configuration config, IPAddress peer, string protocol, string id, CancellationToken token)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var (reply, _) = await ControlAsync(config, peer, $"SEEN {protocol} {id}", token);
            if (reply == "YES")
                return true;
            if (reply != "NO")
                throw new W3Probe.ProbeBlockedException("Peer receipt query did not return an authenticated result.");
            await Task.Delay(150, token);
        }
        return false;
    }

    private static async Task<(string? Reply, IPAddress Local)> ControlAsync(Configuration config, IPAddress peer, string command,
        CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(4));
        using var client = new TcpClient(peer.AddressFamily);
        try
        {
            await client.ConnectAsync(peer, config.ControlPort, deadline.Token);
            var local = ((IPEndPoint)client.Client.LocalEndPoint!).Address;
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(config.Token + " " + command + "\n"), deadline.Token);
            return (await reader.ReadLineAsync(deadline.Token), local);
        }
        catch (Exception error) when (error is IOException or SocketException || error is OperationCanceledException && !token.IsCancellationRequested)
        {
            throw new W3Probe.ProbeBlockedException($"Ordinary control to {peer}:{config.ControlPort} failed: {error.Message}");
        }
    }
}
