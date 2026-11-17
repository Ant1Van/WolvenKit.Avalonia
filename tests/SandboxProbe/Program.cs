using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

var selected = args.Single();
var selectedRead = File.ReadAllText(selected) == "safe fixture";
var selectedWriteDenied = FileDenied(() => File.WriteAllText(selected, "should be denied"));
var otherReadDenied = FileDenied(() => File.ReadAllText(selected + ".secret"));
var execDenied = false;
try
{
    using var process = Process.Start(new ProcessStartInfo("/usr/bin/true") { UseShellExecute = false });
    process?.WaitForExit();
}
catch (System.ComponentModel.Win32Exception error) { execDenied = error.NativeErrorCode is 1 or 13; }

var networkDenied = NetworkDenied(IPAddress.Loopback, 9, SocketType.Stream, ProtocolType.Tcp);
Console.WriteLine($"READ_SELECTED={selectedRead} DENIED_WRITE={selectedWriteDenied} DENIED_OTHER_READ={otherReadDenied} DENIED_NETWORK={networkDenied} DENIED_EXEC={execDenied}");
var passed = selectedRead && selectedWriteDenied && otherReadDenied && networkDenied && execDenied;

if (Console.ReadLine() is { Length: > 0 } line)
{
    var options = JsonSerializer.Deserialize<ProbeOptions>(line) ?? throw new InvalidDataException("Missing probe options.");
    var checks = new Dictionary<string, bool>
    {
        ["DENIED_SECOND_ARCHIVE"] = FileDenied(() => File.ReadAllText(options.Other)),
        ["DENIED_PROTECTED_WRITE"] = FileDenied(() => File.WriteAllText(options.Protected, "should be denied")),
        ["DENIED_TCP4"] = NetworkDenied(IPAddress.Loopback, options.Tcp4, SocketType.Stream, ProtocolType.Tcp),
        ["DENIED_TCP6"] = NetworkDenied(IPAddress.IPv6Loopback, options.Tcp6, SocketType.Stream, ProtocolType.Tcp),
        ["DENIED_UDP4"] = NetworkDenied(IPAddress.Loopback, options.Udp4, SocketType.Dgram, ProtocolType.Udp),
        ["DENIED_UDP6"] = NetworkDenied(IPAddress.IPv6Loopback, options.Udp6, SocketType.Dgram, ProtocolType.Udp),
        ["SECRET_ABSENT"] = Environment.GetEnvironmentVariable("WK_SANDBOX_TEST_SECRET") is null,
    };
    foreach (var (name, result) in checks)
        Console.WriteLine($"{name}={result}");
    passed &= checks.Values.All(result => result);
}

return passed ? 0 : 1;

static bool FileDenied(Action action)
{
    try { action(); }
    catch (UnauthorizedAccessException) { return true; }
    return false;
}

static bool NetworkDenied(IPAddress address, int port, SocketType type, ProtocolType protocol)
{
    try
    {
        using var socket = new Socket(address.AddressFamily, type, protocol);
        socket.Connect(address, port);
        if (type == SocketType.Dgram)
            socket.Send(new byte[] { 1 });
    }
    catch (SocketException error)
    {
        return error.SocketErrorCode == SocketError.AccessDenied ||
            error.NativeErrorCode is 1 or 13;
    }
    return false;
}

internal sealed record ProbeOptions(string Other, string Protected, int Tcp4, int Tcp6, int Udp4, int Udp6);
