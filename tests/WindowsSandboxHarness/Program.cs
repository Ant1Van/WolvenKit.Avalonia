using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using WolvenKit.Application;
using WolvenKit.Sandbox;
using WolvenKit.Sandbox.Windows;

if (args is ["diagnose"])
{
    Console.WriteLine($"OS: {RuntimeInformation.OSDescription}");
    Console.WriteLine($"Process architecture: {RuntimeInformation.ProcessArchitecture}");
    Console.WriteLine($"Runtime: {RuntimeInformation.FrameworkDescription}");
    Console.WriteLine(WindowsSandboxRequirements.Unavailable);
    return 0;
}

if (args is ["w5-reference", var referencePath] && OperatingSystem.IsMacOS())
{
    Console.WriteLine(JsonSerializer.Serialize(W5ArchiveSmoke.Read(referencePath)));
    return 0;
}

if (args.Length > 0 && args[0] is "w5-archive" or "w4-archive" or "w3" or "job-diagnostics" or "job-detached-lpac" or "job-detached-standard" or "standard-baseline" or "standard-candidate" or "standard-native-crash" or "standard-unattended-crash" or "--native-crash-host" or "--quota-hold" or "appcontainer-lpac" or "appcontainer-standard" or "follow-up-lpac" or "follow-up-standard" or "--w3-outer" or "--w3-child" or "--w3-descendant" or "--w3-descendant-bootstrap"
    or "--w3-abrupt" or "--w3-abrupt-root" or "--w3-nested")
{
    if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
    {
        Console.WriteLine("BLOCKED: AppContainer diagnostics require Windows x64.");
        return 2;
    }
    return await W3Probe.RunAsync(args);
}

if (args is ["full"])
{
    Console.WriteLine("BLOCKED: full Windows sandbox probes require a verified backend.");
    foreach (var probe in WindowsSandboxRequirements.ValidationCases)
        Console.WriteLine($"NOT RUN: {probe}");
    return 2;
}

if (args is [var sentinelFixture] && Path.IsPathFullyQualified(sentinelFixture) &&
    File.Exists(sentinelFixture) && File.ReadAllText(sentinelFixture) == "WOLVENKIT_WINDOWS_SYNTHETIC_FIXTURE")
{
    File.WriteAllText(sentinelFixture + ".started", "Unexpected worker process.");
    return 1;
}

if (args is not ["assert-fail-closed"])
{
    Console.Error.WriteLine("Usage: diagnose | assert-fail-closed | w5-archive [local game archive] | w4-archive <local game archive> | job-diagnostics | appcontainer-lpac | appcontainer-standard | w3 | full");
    return 1;
}

if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
{
    Console.WriteLine("BLOCKED: the Windows fail-closed runtime probe requires Windows x64.");
    return 2;
}

var directory = Directory.CreateTempSubdirectory("wk-win-sandbox-");
try
{
    var selected = Path.Combine(directory.FullName, "selected.archive");
    File.WriteAllText(selected, "WOLVENKIT_WINDOWS_SYNTHETIC_FIXTURE");
    var deployment = DeploymentValidator.CreateCurrent(Assembly.GetEntryAssembly()!.Location);
    var launcher = SandboxPlatformFactory.CreateCurrent();
    if (launcher is not WindowsWorkerSandboxLauncher)
    {
        Console.Error.WriteLine("FAIL: the platform factory did not select the Windows launcher.");
        return 1;
    }

    try
    {
        await using var unexpected = await launcher.StartAsync(new(deployment, new(selected), WorkerPolicy.Default), default);
        Console.Error.WriteLine("FAIL: the Windows launcher returned a session.");
        return 1;
    }
    catch (WorkerSandboxException error) when (error.Reason == SandboxFailureReason.UnsupportedPlatform)
    {
        await Task.Delay(250);
        if (File.Exists(selected + ".started"))
        {
            Console.Error.WriteLine("FAIL: the unsandboxed worker sentinel ran.");
            return 1;
        }
        Console.WriteLine("PASS: Windows selected the fail-closed launcher and returned UnsupportedPlatform.");
        return 0;
    }
}
finally { directory.Delete(recursive: true); }
