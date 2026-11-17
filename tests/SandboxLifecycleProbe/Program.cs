using System.Diagnostics;
using System.Reflection;
using WolvenKit.Application;
using WolvenKit.Sandbox;

var assembly = Assembly.GetEntryAssembly()!.Location;
if (args is [("--abrupt-parent" or "--observe-parent") and var mode, var input])
{
    var deployment = DeploymentValidator.CreateCurrent(assembly);
    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    var session = await SandboxPlatformFactory.CreateCurrent().StartAsync(
        new(deployment, new(input), WorkerPolicy.Default), limit.Token);
    using var transport = new StreamReader(session.Output, leaveOpen: true);
    if (await transport.ReadLineAsync(limit.Token) != "READY")
    {
        await session.DisposeAsync();
        return 2;
    }
    if (mode == "--observe-parent")
    {
        Console.WriteLine($"READY {Environment.ProcessId} {session.Info.SupervisorProcessId} {session.Info.HostWorkerProcessId}");
        Console.Out.Flush();
        await Task.Delay(Timeout.InfiniteTimeSpan);
    }
    Console.WriteLine(session.Info.HostWorkerProcessId);
    Console.Out.Flush();
    Environment.Exit(0);
}

if (args is ["--child"])
{
    var memory = new byte[16 * 1024 * 1024];
    for (var offset = 0; offset < memory.Length; offset += 4096)
        memory[offset] = 1;
    Console.WriteLine("READY");
    await Task.Delay(Timeout.InfiniteTimeSpan);
    GC.KeepAlive(memory);
    return 0;
}

switch (File.ReadAllText(args.Single()).Trim())
{
    case "diagnostics":
        Console.Error.Write(new string('x', 32768));
        Console.WriteLine("READY");
        break;
    case "hold":
        Console.WriteLine("READY");
        break;
    case "descendant":
        var info = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true
        };
        info.ArgumentList.Add(assembly);
        info.ArgumentList.Add("--child");
        try
        {
            using var child = Process.Start(info)!;
            if (await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)) != "READY")
                return 2;
            Console.WriteLine($"DESCENDANT:{child.Id}");
            await child.WaitForExitAsync();
        }
        catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode is 1 or 13)
        {
            Console.WriteLine("DESCENDANT_EXEC_DENIED");
        }
        return 0;
    default:
        return 2;
}

await Task.Delay(Timeout.InfiniteTimeSpan);
return 0;
