using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using WolvenKit.Sandbox.Windows;

internal static class W6DesktopRunner
{
    private static readonly string ResultsShare =
        Environment.GetEnvironmentVariable("WK_RESULTS_SHARE") ?? Path.Combine(Path.GetTempPath(), "wk-w6-results");

    public static async Task<int> Main()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            return 2;
        var id = $"w6-{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}";
        string? results = null;
        string? failure = null;
        string? manifestHash = null;
        var desktopExit = -1;
        var elevated = false;
        try
        {
            using var owner = WindowsIdentity.GetCurrent();
            elevated = new WindowsPrincipal(owner).IsInRole(WindowsBuiltInRole.Administrator);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!Path.IsPathFullyQualified(local) || local.StartsWith(@"\\", StringComparison.Ordinal))
                throw new IOException("W6 requires local application data.");
            WindowsVerifiedPayload.RequirePlainPath(local);
            var baseDirectory = Directory.CreateDirectory(Path.Combine(local, "WolvenKit-Phase2.5-Validation"));
            WindowsVerifiedPayload.RequirePlainPath(baseDirectory.FullName);
            var run = new DirectoryInfo(Path.Combine(baseDirectory.FullName, id));
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            acl.AddAccessRule(new FileSystemAccessRule(owner.User!, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            run.Create(acl);
            results = run.FullName;
            if (elevated)
                throw new InvalidOperationException("Run W6 from a standard user session without elevation.");
            var payload = run.CreateSubdirectory("payload");
            try
            {
                using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("W6.Payload.SHA256SUMS")
                    ?? throw new InvalidDataException("The W6 package manifest is missing.");
                using var manifest = new MemoryStream();
                resource.CopyTo(manifest);
                var bytes = manifest.ToArray();
                manifestHash = Convert.ToHexString(SHA256.HashData(bytes));
                manifest.Position = 0;
                WindowsVerifiedPayload.Copy(manifest, Path.Combine(AppContext.BaseDirectory, "payload"), payload.FullName, default);
                File.Copy(Path.Combine(payload.FullName, "SwitchFixture.archive"), Path.Combine(results, "SwitchFixture.archive"));
                File.WriteAllText(Path.Combine(results, "InvalidProject.cpmodproj"), "Invalid W6 test metadata.");
                desktopExit = await RunDesktopAsync(payload.FullName, results);
                if (desktopExit != 0)
                    failure = $"Desktop exited with code {desktopExit}.";
            }
            finally
            {
                payload.Delete(recursive: true);
            }
        }
        catch (Exception error)
        {
            failure = $"{error.GetType().Name}: {error.Message}";
        }

        if (results is not null)
        {
            try
            {
                var summary = JsonSerializer.Serialize(new
                {
                    runId = id, windows = Environment.OSVersion.Version.ToString(), runtime = Environment.Version.ToString(),
                    elevated, manifestHash, desktopExit, failure, functionalChecks = "See operator observations and Desktop log."
                }, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(Path.Combine(results, "summary.json"), summary);
                await Task.Run(() => Export(results, id)).WaitAsync(TimeSpan.FromSeconds(8));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or TimeoutException)
            {
                File.WriteAllText(Path.Combine(results, "export-error.txt"), error.Message);
            }
        }
        if (failure is not null)
            _ = MessageBoxW(IntPtr.Zero, $"{failure}\n\nLocal results: {results ?? "Unavailable"}", "WolvenKit W6 Diagnostic", 0x10);
        return failure is null ? 0 : 1;
    }

    private static async Task<int> RunDesktopAsync(string payload, string results)
    {
        var start = new ProcessStartInfo(Path.Combine(payload, "WolvenKit.Desktop.W6.exe"))
        {
            WorkingDirectory = payload,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        using var desktop = Process.Start(start) ?? throw new IOException("Could not start the W6 Desktop.");
        await Task.WhenAll(
            CaptureAsync(desktop.StandardError, Path.Combine(results, "desktop.stderr.txt")),
            CaptureAsync(desktop.StandardOutput, Path.Combine(results, "desktop.stdout.txt")),
            desktop.WaitForExitAsync());
        return desktop.ExitCode;
    }

    private static async Task CaptureAsync(StreamReader input, string path)
    {
        var buffer = new char[1024];
        const int maxCharacters = 32_768;
        var retained = 0;
        using var log = new StreamWriter(path);
        int read;
        while ((read = await input.ReadAsync(buffer)) != 0)
        {
            var keep = Math.Min(read, maxCharacters - retained);
            if (keep == 0)
                continue;
            retained += keep;
            await log.WriteAsync(buffer.AsMemory(0, keep));
            await log.FlushAsync();
        }
    }

    private static void Export(string results, string id)
    {
        var target = Directory.CreateDirectory(Path.Combine(ResultsShare, id)).FullName;
        foreach (var name in new[] { "desktop.stdout.txt", "desktop.stderr.txt", "summary.json" })
        {
            var source = Path.Combine(results, name);
            if (File.Exists(source))
                File.Copy(source, Path.Combine(target, name));
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
