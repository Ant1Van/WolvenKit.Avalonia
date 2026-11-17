using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using WolvenKit.Application;
using WolvenKit.Sandbox.Mac;
using Xunit;
using Xunit.Abstractions;

namespace WolvenKit.Sandbox.Tests;

public class MacRuntimeTests(ITestOutputHelper output)
{
    private static string Fixture(string relative) =>
        Path.Combine(Environment.GetEnvironmentVariable("WK_TEST_FIXTURES") ??
            throw new InvalidOperationException("Set WK_TEST_FIXTURES."), relative);

    [Fact]
    public async Task RealSandboxDeniesExistingFilesWritesNetworkAndInheritedSecrets()
    {
        using var files = new TestDeployment();
        var selected = Path.Combine(files.Root, "arc é \"quoted\" \\ path.archive");
        var other = Path.Combine(files.Root, "other.archive");
        var protectedFile = Path.Combine(files.Root, "protected.txt");
        File.WriteAllText(selected, "safe fixture");
        File.WriteAllText(selected + ".secret", "canary");
        File.WriteAllText(other, "second archive");
        File.WriteAllText(protectedFile, "unchanged");
        Assert.Equal("canary", File.ReadAllText(selected + ".secret"));
        Assert.Equal("second archive", File.ReadAllText(other));
        using (File.OpenWrite(selected)) { }
        using (File.OpenWrite(protectedFile)) { }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var tcp4 = new TcpListener(IPAddress.Loopback, 0);
        using var tcp6 = new TcpListener(IPAddress.IPv6Loopback, 0);
        using var udp4 = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var udp6 = new UdpClient(new IPEndPoint(IPAddress.IPv6Loopback, 0));
        tcp4.Start();
        tcp6.Start();
        await ProveTcpAsync(tcp4, timeout.Token);
        await ProveTcpAsync(tcp6, timeout.Token);
        await ProveUdpAsync(udp4, timeout.Token);
        await ProveUdpAsync(udp6, timeout.Token);

        const string sentinel = "WK_SANDBOX_TEST_SECRET";
        var previous = Environment.GetEnvironmentVariable(sentinel);
        Environment.SetEnvironmentVariable(sentinel, "synthetic canary");
        try
        {
            var deployment = DeploymentValidator.CreateCurrent(Fixture("sandbox/SandboxProbe.dll"));
            await using var session = await SandboxPlatformFactory.CreateCurrent().StartAsync(
                new(deployment, new(selected), WorkerPolicy.Default), timeout.Token);
            var options = new
            {
                Other = other, Protected = protectedFile,
                Tcp4 = ((IPEndPoint)tcp4.LocalEndpoint).Port, Tcp6 = ((IPEndPoint)tcp6.LocalEndpoint).Port,
                Udp4 = ((IPEndPoint)udp4.Client.LocalEndPoint!).Port, Udp6 = ((IPEndPoint)udp6.Client.LocalEndPoint!).Port
            };
            using var writer = new StreamWriter(session.Input, leaveOpen: true);
            await writer.WriteLineAsync(JsonSerializer.Serialize(options).AsMemory(), timeout.Token);
            await writer.FlushAsync(timeout.Token);
            using var reader = new StreamReader(session.Output, leaveOpen: true);
            var result = await reader.ReadToEndAsync(timeout.Token);
            output.WriteLine(result);
            Assert.True((await session.Completion.WaitAsync(timeout.Token)).ExitCode == 0,
                result + await session.Diagnostics.WaitAsync(timeout.Token));
            foreach (var marker in new[] { "READ_SELECTED", "DENIED_WRITE", "DENIED_OTHER_READ", "DENIED_EXEC",
                "DENIED_SECOND_ARCHIVE", "DENIED_PROTECTED_WRITE", "DENIED_TCP4", "DENIED_TCP6", "DENIED_UDP4", "DENIED_UDP6", "SECRET_ABSENT" })
                Assert.Contains(marker + "=True", result);
            Assert.Equal("safe fixture", File.ReadAllText(selected));
            Assert.Equal("unchanged", File.ReadAllText(protectedFile));
        }
        finally { Environment.SetEnvironmentVariable(sentinel, previous); }
    }

    [Fact]
    public async Task DiagnosticDrainIsBoundedAndOwnedSessionDisposesIdempotently()
    {
        using var files = new TestDeployment();
        File.WriteAllText(files.Archive, "diagnostics");
        var deployment = DeploymentValidator.CreateCurrent(Fixture("lifecycle/SandboxLifecycleProbe.dll"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var session = await SandboxPlatformFactory.CreateCurrent().StartAsync(
            new(deployment, new(files.Archive), WorkerPolicy.Default), timeout.Token);
        using var reader = new StreamReader(session.Output, leaveOpen: true);
        Assert.Equal("READY", await reader.ReadLineAsync(timeout.Token));
        Assert.NotEqual(session.Info.HostWorkerProcessId, session.Info.SupervisorProcessId);
        Assert.True((await session.ReadResourceUsageAsync(timeout.Token)).WorkerResidentBytes > 0);
        await Task.WhenAll(session.DisposeAsync().AsTask(), session.DisposeAsync().AsTask()).WaitAsync(timeout.Token);
        Assert.Equal(137, (await session.Completion).ExitCode);
        Assert.Null(MacProcessInspection.ExecutablePath(session.Info.HostWorkerProcessId));
        Assert.Null(MacProcessInspection.ExecutablePath(session.Info.SupervisorProcessId));
        Assert.Equal(8192, (await session.Diagnostics).Length);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.Input.WriteAsync(new byte[] { 1 }.AsMemory()).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.Output.ReadAsync(new byte[1].AsMemory()).AsTask());
    }

    [Fact]
    public async Task MacLifecycleDeniesDescendantsOrAccountsForAndReapsThem()
    {
        using var files = new TestDeployment();
        File.WriteAllText(files.Archive, "descendant");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var deployment = DeploymentValidator.CreateCurrent(Fixture("lifecycle/SandboxLifecycleProbe.dll"));
        await using var session = await SandboxPlatformFactory.CreateCurrent().StartAsync(
            new(deployment, new(files.Archive), WorkerPolicy.Default), timeout.Token);
        using var reader = new StreamReader(session.Output, leaveOpen: true);
        var line = await reader.ReadLineAsync(timeout.Token);
        if (line == "DESCENDANT_EXEC_DENIED")
        {
            Assert.Equal(0, (await session.Completion.WaitAsync(timeout.Token)).ExitCode);
            output.WriteLine("BLOCKED: the existing macOS policy denied launching a descendant.");
            return;
        }
        Assert.StartsWith("DESCENDANT:", line);
        var pid = int.Parse(line!["DESCENDANT:".Length..]);
        using var child = Process.GetProcessById(pid);
        var usage = await session.ReadResourceUsageAsync(timeout.Token);
        Assert.True(usage.IsComplete);
        Assert.True(usage.TreeResidentBytes > usage.WorkerResidentBytes);
        await session.TerminateAsync(timeout.Token);
        await child.WaitForExitAsync(timeout.Token);
        Assert.True(session.Completion.IsCompletedSuccessfully);
        output.WriteLine("PASS: real descendant was accounted for and terminated.");
    }

    private static async Task ProveTcpAsync(TcpListener server, CancellationToken token)
    {
        var endpoint = (IPEndPoint)server.LocalEndpoint;
        using var client = new TcpClient(endpoint.AddressFamily);
        await client.ConnectAsync(endpoint.Address, endpoint.Port, token);
        using var accepted = await server.AcceptTcpClientAsync(token);
        Assert.True(accepted.Connected);
    }

    private static async Task ProveUdpAsync(UdpClient server, CancellationToken token)
    {
        var endpoint = (IPEndPoint)server.Client.LocalEndPoint!;
        using var client = new UdpClient(endpoint.AddressFamily);
        await client.SendAsync(new byte[] { 1 }, endpoint, token);
        Assert.Equal(new byte[] { 1 }, (await server.ReceiveAsync(token)).Buffer);
    }
}
