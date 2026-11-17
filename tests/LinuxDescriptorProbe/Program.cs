using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
{
    Console.Error.WriteLine("BLOCKED: the descriptor probe requires Linux ARM64.");
    return 2;
}

if (args is ["--inspect", var selectedDescriptor, var statusDescriptor, var canaryDescriptor])
{
    var result = new
    {
        Selected = Link(selectedDescriptor),
        Status = Link(statusDescriptor),
        Canary = Link(canaryDescriptor)
    };
    Console.WriteLine(JsonSerializer.Serialize(result));
    return 0;
}

var directory = Directory.CreateTempSubdirectory("wk-fd-proof-");
try
{
    var selected = Path.Combine(directory.FullName, "selected.archive");
    var pinned = Path.Combine(directory.FullName, "pinned.archive");
    var canary = Path.Combine(directory.FullName, "canary");
    File.WriteAllText(selected, "pinned");
    File.WriteAllText(canary, "descriptor canary");
    using var archive = File.OpenHandle(selected, FileMode.Open, FileAccess.Read);
    using var other = File.OpenHandle(canary, FileMode.Open, FileAccess.Read);
    var pipe = new int[2];
    if (Native.Pipe2(pipe, 0x80000) != 0)
        throw new IOException($"pipe2 failed: {Marshal.GetLastPInvokeError()}.");
    using var statusRead = new SafeFileHandle((IntPtr)pipe[0], ownsHandle: true);
    using var statusWrite = new SafeFileHandle((IntPtr)pipe[1], ownsHandle: true);
    foreach (var handle in new[] { archive, other, statusWrite })
    {
        if (Native.Fcntl(handle, 2, 0) != 0)
            throw new IOException($"fcntl failed: {Marshal.GetLastPInvokeError()}.");
    }

    string Number(SafeFileHandle handle) => handle.DangerousGetHandle().ToInt32().ToString();
    var inspection = await RunAsync(Environment.ProcessPath!, [
        Assembly.GetEntryAssembly()!.Location, "--inspect", Number(archive), Number(statusWrite), Number(other)
    ]);
    Console.WriteLine($"Managed exec descriptor inspection: {inspection.Output.Trim()}");
    if (inspection.ExitCode != 0)
        throw new IOException(inspection.Error);
    using var observed = JsonDocument.Parse(inspection.Output);
    var retainedCanary = observed.RootElement.GetProperty("Canary").GetString() == canary;

    File.Move(selected, pinned);
    File.WriteAllText(selected, "replacement");
    var bubblewrap = new ProcessStartInfo("/usr/bin/bwrap")
    {
        UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
    };
    bubblewrap.Environment.Clear();
    foreach (var argument in new[] { "--unshare-user", "--unshare-pid", "--unshare-net", "--die-with-parent",
        "--clearenv", "--ro-bind", "/usr", "/usr", "--symlink", "usr/lib", "/lib", "--proc", "/proc",
        "--info-fd", Number(statusWrite), "--ro-bind-fd", Number(archive), "/input/selected.archive",
        "--", "/usr/bin/cat", "/input/selected.archive" })
        bubblewrap.ArgumentList.Add(argument);
    using var process = Process.Start(bubblewrap) ?? throw new IOException("Could not start Bubblewrap.");
    statusWrite.Dispose();
    using var status = new StreamReader(new FileStream(statusRead, FileAccess.Read));
    var statusTask = status.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEndAsync();
    var error = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
    Console.WriteLine($"Bubblewrap: exit={process.ExitCode}; stdout={await output}; stderr={await error}");
    var metadata = await statusTask.WaitAsync(TimeSpan.FromSeconds(5));
    Console.WriteLine($"Bubblewrap info FD: {metadata.Trim()}");
    if (process.ExitCode != 0 || await output != "pinned" || string.IsNullOrWhiteSpace(metadata))
        return 1;
    if (retainedCanary)
    {
        Console.WriteLine("RED: managed Process.Start inherited the unrelated descriptor.");
        return 1;
    }
    Console.WriteLine("PASS: required descriptors transferred, the unrelated descriptor did not, and the original inode was read.");
    return 0;
}
finally { directory.Delete(recursive: true); }

static string? Link(string descriptor) => new FileInfo($"/proc/self/fd/{descriptor}").LinkTarget;

static async Task<(int ExitCode, string Output, string Error)> RunAsync(string executable, string[] arguments)
{
    var info = new ProcessStartInfo(executable)
    {
        UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
    };
    foreach (var argument in arguments)
        info.ArgumentList.Add(argument);
    using var process = Process.Start(info) ?? throw new IOException("Could not start the descriptor inspection child.");
    var output = process.StandardOutput.ReadToEndAsync();
    var error = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
    return (process.ExitCode, await output, await error);
}

internal static class Native
{
    [DllImport("libc", EntryPoint = "pipe2", SetLastError = true)]
    internal static extern int Pipe2([Out] int[] descriptors, int flags);

    [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    internal static extern int Fcntl(SafeFileHandle descriptor, int command, int value);
}
