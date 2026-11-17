using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json.Serialization;
using WolvenKit.Application;
using WolvenKit.Sandbox.Windows;

[SupportedOSPlatform("windows")]
internal static class W3NetworkDiagnostics
{
    internal sealed record Case(AddressFamily Family, SocketType Type, bool Inbound)
    {
        [JsonIgnore]
        public string Label => $"loopback {(Inbound ? "inbound" : "outbound")} " +
            $"{(Type == SocketType.Stream ? "TCP" : "UDP")} {(Family == AddressFamily.InterNetwork ? "IPv4" : "IPv6")}";
        [JsonIgnore]
        public IPAddress Address => Family == AddressFamily.InterNetwork ? IPAddress.Loopback : IPAddress.IPv6Loopback;
    }

    internal static IEnumerable<Case> Cases =>
        from family in new[] { AddressFamily.InterNetwork, AddressFamily.InterNetworkV6 }
        from type in new[] { SocketType.Stream, SocketType.Dgram }
        from inbound in new[] { false, true }
        select new Case(family, type, inbound);

    private sealed record Request(Case Case, int Port, string Nonce);
    private sealed record Response(string Stage, int Error, int Port = 0, bool Received = false, string? LocalEndpoint = null);

    internal static async Task CheckAsync(Case test, Func<CancellationToken, Task<WindowsAppContainerSession>> start,
        CancellationToken token, string? packageSid = null)
    {
        using var host = OpenListener(test, 0);
        var port = ((IPEndPoint)host.LocalEndPoint!).Port;
        var controlNonce = Guid.NewGuid().ToString("N");
        var probeNonce = Guid.NewGuid().ToString("N");
        using (var control = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            control.CancelAfter(TimeSpan.FromSeconds(3));
            await SendAsync(test, port, controlNonce, control.Token);
            if (!await ReceiveAsync(test, host, controlNonce, control.Token))
                throw new W3Probe.ProbeBlockedException("Ordinary-user control did not receive the expected byte.");
        }
        Console.WriteLine($"Ordinary-user positive control exchanged matching data for {test.Label}; case={controlNonce}; endpoint={test.Address}:{port}.");
        if (test.Inbound)
            host.Dispose();

        await using var worker = await start(token);
        try
        {
            Console.WriteLine($"Loopback case={probeNonce}; worker={worker.Info.HostWorkerProcessId}; package={packageSid ?? "unavailable"}; " +
                $"endpoint={test.Address}:{port}; direction={(test.Inbound ? "inbound" : "outbound")}; socket={test.Type}; utc={DateTimeOffset.UtcNow:O}.");
            await FrameProtocol.WriteAsync(worker.Input, new Request(test, port, probeNonce), token).WaitAsync(token);
            var result = await ReadAsync(worker, token);
            Console.WriteLine($"{test.Label}: stage={result.Stage}; Winsock={result.Error}; port={result.Port}; workerLocal={result.LocalEndpoint}.");
            if (result.Stage == "listening")
            {
                try
                {
                    using var sendDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                    sendDeadline.CancelAfter(TimeSpan.FromSeconds(3));
                    await SendAsync(test, result.Port, probeNonce, sendDeadline.Token);
                    if (test.Type == SocketType.Stream)
                        throw new InvalidDataException("An unauthorized inbound TCP connection succeeded.");
                }
                catch (Exception error) when (error is SocketException or OperationCanceledException)
                {
                    Console.WriteLine($"Host send to sandbox listener: {error.Message}");
                }
                result = await ReadAsync(worker, token);
                if (result.Received)
                    throw new InvalidDataException("An unauthorized inbound exchange reached the sandbox.");
                throw new W3Probe.ProbeBlockedException($"Sandbox listener did not observe the probe byte ({result.Stage}, {result.Error}).");
            }

            if (!test.Inbound && result.Stage == "sent")
            {
                using var receiveDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                receiveDeadline.CancelAfter(TimeSpan.FromSeconds(3));
                try
                {
                    if (await ReceiveAsync(test, host, probeNonce, receiveDeadline.Token))
                        throw new InvalidDataException("An unauthorized outbound exchange reached the host.");
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                if (test.Type == SocketType.Stream)
                    throw new InvalidDataException("An unauthorized outbound TCP connection succeeded.");
                throw new W3Probe.ProbeBlockedException("UDP send succeeded without confirmed peer receipt.");
            }

            if (!test.Inbound && host.Poll(0, SelectMode.SelectRead))
                throw new InvalidDataException("The host observed an unexpected connection or datagram.");
            if (result.Error != (int)SocketError.AccessDenied ||
                result.Stage is not ("connect" or "send" or "bind" or "listen"))
                throw new W3Probe.ProbeBlockedException($"No transport-policy denial was proven ({result.Stage}, {result.Error}).");

            var exit = await worker.Completion.WaitAsync(token);
            if (exit.ExitCode != 0)
                throw new InvalidDataException($"Network worker exited with code {exit.ExitCode}.");
            if (packageSid is not null)
                throw new W3Probe.ProbeBlockedException("Winsock reported access denied; the responsible policy/filter was not attributed.");
        }
        finally
        {
            await worker.TerminateAsync(CancellationToken.None);
            Console.Error.Write(await worker.Diagnostics);
        }
    }

    private static async Task<Response> ReadAsync(WindowsAppContainerSession worker, CancellationToken token) =>
        await FrameProtocol.ReadAsync<Response>(worker.Output, token).WaitAsync(token)
        ?? throw new InvalidDataException("Network worker returned no result.");

    internal static async Task<int> RunWorkerAsync(Stream input, Stream output)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(7));
        var token = deadline.Token;
        var request = await FrameProtocol.ReadAsync<Request>(input, token).WaitAsync(token)
            ?? throw new InvalidDataException("Missing network probe request.");
        var test = request.Case;
        var stage = "socket creation";
        string? local = null;
        Response result;
        try
        {
            using var socket = CreateSocket(test);
            var endpoint = new IPEndPoint(test.Address, request.Port);
            if (test.Inbound)
            {
                stage = "bind";
                socket.Bind(endpoint);
                local = socket.LocalEndPoint!.ToString();
                if (test.Type == SocketType.Stream)
                {
                    stage = "listen";
                    socket.Listen(1);
                }
                await FrameProtocol.WriteAsync(output, new Response("listening", 0, request.Port, LocalEndpoint: local), token);
                stage = "receive";
                var received = await ReceiveAsync(test, socket, request.Nonce, token);
                result = new Response(stage, 0, Received: received, LocalEndpoint: local);
            }
            else
            {
                stage = "bind";
                socket.Bind(new IPEndPoint(test.Address, 0));
                local = socket.LocalEndPoint!.ToString();
                if (test.Type == SocketType.Stream)
                {
                    stage = "connect";
                    await socket.ConnectAsync(endpoint, token);
                    stage = "send";
                    using var stream = new NetworkStream(socket);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(request.Nonce), token);
                }
                else
                {
                    stage = "send";
                    await socket.SendToAsync(Encoding.ASCII.GetBytes(request.Nonce), SocketFlags.None, endpoint, token);
                }
                result = new Response("sent", 0, LocalEndpoint: local);
            }
        }
        catch (SocketException error) { result = new Response(stage, error.NativeErrorCode, LocalEndpoint: local); }
        catch (OperationCanceledException) { result = new Response(stage, (int)SocketError.TimedOut, LocalEndpoint: local); }
        catch (EndOfStreamException) { result = new Response(stage, 0, LocalEndpoint: local); }
        await FrameProtocol.WriteAsync(output, result, CancellationToken.None);
        return 0;
    }

    private static Socket CreateSocket(Case test) => new(test.Family, test.Type,
        test.Type == SocketType.Stream ? ProtocolType.Tcp : ProtocolType.Udp);

    private static Socket OpenListener(Case test, int port)
    {
        var socket = CreateSocket(test);
        try
        {
            socket.Bind(new IPEndPoint(test.Address, port));
            if (test.Type == SocketType.Stream)
                socket.Listen(1);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static async Task SendAsync(Case test, int port, string nonce, CancellationToken token)
    {
        using var socket = CreateSocket(test);
        var endpoint = new IPEndPoint(test.Address, port);
        socket.Bind(new IPEndPoint(test.Address, 0));
        Console.WriteLine($"Ordinary loopback send case={nonce}; local={socket.LocalEndPoint}; remote={endpoint}; utc={DateTimeOffset.UtcNow:O}.");
        if (test.Type == SocketType.Stream)
        {
            await socket.ConnectAsync(endpoint, token);
            using var stream = new NetworkStream(socket);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(nonce), token);
        }
        else
        {
            await socket.SendToAsync(Encoding.ASCII.GetBytes(nonce), SocketFlags.None, endpoint, token);
        }
    }

    private static async Task<bool> ReceiveAsync(Case test, Socket socket, string nonce, CancellationToken token)
    {
        var expected = Encoding.ASCII.GetBytes(nonce);
        var bytes = new byte[expected.Length + 1];
        if (test.Type == SocketType.Stream)
        {
            using var client = await socket.AcceptAsync(token);
            using var stream = new NetworkStream(client);
            await stream.ReadExactlyAsync(bytes.AsMemory(0, expected.Length), token);
            return bytes.AsSpan(0, expected.Length).SequenceEqual(expected);
        }
        var sender = new IPEndPoint(test.Address, 0);
        var result = await socket.ReceiveFromAsync(bytes, SocketFlags.None, sender, token);
        return bytes.AsSpan(0, result.ReceivedBytes).SequenceEqual(expected);
    }
}
