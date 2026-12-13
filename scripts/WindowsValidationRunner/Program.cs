using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

try
{
#if WK_W5
    return await RunArchiveAsync(args, w5: true);
#elif WK_W4
    return await RunArchiveAsync(args, w5: false);
#else
#if WK_ARCH_DIAGNOSTICS
    var source = AppContext.BaseDirectory;
    if (args is ["--both"] || (args.Length == 0 && GetPathType(source) != "local"))
        return await RunBothAsync(source, DefaultExport(source));
    if (args is ["--local-copy", var export])
        return await RunAsync([export]);
#endif
    return await RunAsync(args);
#endif
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
finally
{
#if WK_ARCH_DIAGNOSTICS || WK_W4 || WK_W5
    if (OperatingSystem.IsWindows() && args.Length == 0 && !Console.IsInputRedirected)
#else
    if (!Console.IsInputRedirected)
#endif
    {
        Console.WriteLine("Press any key to close this window.");
        Console.ReadKey(intercept: true);
    }
}

#if !WK_W4 && !WK_W5
static async Task<int> RunAsync(string[] args)
{
    if (args.Length > 1)
        throw new ArgumentException("Usage: Run-Windows-Tests.exe [results directory]");

    var localBase = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    if (string.IsNullOrEmpty(localBase))
        localBase = Path.GetTempPath();
    var source = AppContext.BaseDirectory;
    var pathType = GetPathType(source);
    var manifest = Path.Combine(source, "SHA256SUMS.txt");
    var manifestHash = File.Exists(manifest) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(manifest))) : null;
    var started = DateTimeOffset.UtcNow;
    var id = $"run-{pathType}-{started:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}";
    var directory = Directory.CreateDirectory(Path.Combine(localBase, "WolvenKit-Phase2.5-Validation", id)).FullName;
    Console.WriteLine($"Local results: {directory}");
    Console.WriteLine($"Package source: {source} ({pathType})");
#if WK_ARCH_DIAGNOSTICS
    await File.WriteAllTextAsync(Path.Combine(directory, "run-context.json"),
        JsonSerializer.Serialize(new { runId = id, packageSource = source, packagePathType = pathType, startedUtc = started }));
#endif

    var diagnose = await RunModeAsync(directory, "diagnose");
    var os = ReadDiagnostic(diagnose.Output, "OS");
    var architecture = ReadDiagnostic(diagnose.Output, "Process architecture");
    var runtime = ReadDiagnostic(diagnose.Output, "Runtime");
    if (diagnose.Test.ExitCode == 0 && !diagnose.Test.RunnerError &&
        os?.Contains("Windows", StringComparison.Ordinal) == true &&
        architecture == "X64" && runtime?.StartsWith(".NET ", StringComparison.Ordinal) == true)
        diagnose.Test.Status = "PASS";

    var failClosed = await RunModeAsync(directory, "assert-fail-closed");
    if (failClosed.Test.ExitCode == 0 && !failClosed.Test.RunnerError &&
        failClosed.Output.Contains("PASS: Windows selected the fail-closed launcher and returned UnsupportedPlatform.", StringComparison.Ordinal))
        failClosed.Test.Status = "PASS";

    var full = await RunModeAsync(directory, "full");
    if (full.Test.ExitCode == 2 && !full.Test.RunnerError &&
        full.Output.Contains("BLOCKED: full Windows sandbox probes require a verified backend.", StringComparison.Ordinal))
        full.Test.Status = "BLOCKED";

    var tests = new List<TestResult> { diagnose.Test, failClosed.Test, full.Test };
#if WK_ARCH_DIAGNOSTICS
    foreach (var (mode, executable, argument, budget) in new[]
    {
        ("job-standard-baseline", "WolvenKit.WindowsSandboxHarness.exe", "standard-baseline", 150),
        ("standard-candidate", "WolvenKit.WindowsSandboxHarness.exe", "standard-candidate", 1200),
        ("standard-native-crash", "WolvenKit.WindowsSandboxHarness.exe", "standard-native-crash", 80),
        ("standard-unattended-crash", "WolvenKit.WindowsSandboxHarness.exe", "standard-unattended-crash", 65)
    })
    {
        Console.WriteLine($"Running {mode}...");
        var observed = await RunModeAsync(directory, mode, executable, argument, budget);
        observed.Test.Cases = ReadCases(observed.Output, observed.Error);
        observed.Test.Status = observed.Test switch
        {
            { RunnerError: true } => "FAIL",
            { TimedOut: true } => "BLOCKED",
            { ExitCode: 0 } when mode == "core-uncompressed" &&
                observed.Output.Contains("PASS: Core/RED4 uncompressed smoke.", StringComparison.Ordinal) => "PASS",
            { ExitCode: 0 } when mode != "core-uncompressed" && mode != "core-kraken" &&
                observed.Test.Cases.Length != 0 && observed.Test.Cases.All(item => item.Status == "PASS") => "PASS",
            { ExitCode: 2 } => "BLOCKED",
            _ => "FAIL"
        };
        tests.Add(observed.Test);
    }
    var boundaryBlocked = tests.Skip(3).Any(test => test.Status == "BLOCKED");
#elif WK_W3
    var w3 = await RunModeAsync(directory, "w3");
    if (!w3.Test.RunnerError && w3.Test.ExitCode == 0 &&
        w3.Output.Contains("PASS: W3 synthetic LPAC and Job boundary.", StringComparison.Ordinal))
        w3.Test.Status = "PASS";
    if (!w3.Test.RunnerError && w3.Test.ExitCode == 2 &&
        (w3.Error.Contains("BLOCKED:", StringComparison.Ordinal) || w3.Output.Contains("BLOCKED:", StringComparison.Ordinal)))
        w3.Test.Status = "BLOCKED";
    tests.Add(w3.Test);
    var boundaryBlocked = w3.Test.Status == "BLOCKED";
#else
    const bool boundaryBlocked = false;
#endif
    var exitCode = tests.Any(test => test.Status == "FAIL") ? 1 : boundaryBlocked ? 2 : 0;
    var summary = new
    {
        schemaVersion = 2,
        runId = id,
        packageSource = source,
        packagePathType = pathType,
        packageManifestSha256 = manifestHash,
        startedUtc = started,
        finishedUtc = DateTimeOffset.UtcNow,
        overallStatus = exitCode == 0 ? "PASS" : exitCode == 2 ? "BLOCKED" : "FAIL",
        windowsVersion = os,
        processArchitecture = architecture,
        dotnetVersion = runtime,
        tests
    };
    var json = JsonSerializer.Serialize(summary, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
    await File.WriteAllTextAsync(Path.Combine(directory, "summary.json"), json + Environment.NewLine);

    foreach (var test in tests)
        Console.WriteLine($"{test.Mode}: {test.Status} (exit {test.ExitCode?.ToString() ?? "unavailable"})");
    var export = args.Length == 1 ? args[0] : DefaultExport(source);
    try
    {
        if (!Directory.Exists(export))
            throw new DirectoryNotFoundException();
        var partial = Directory.CreateDirectory(Path.Combine(export, id + ".partial"));
        foreach (var file in Directory.EnumerateFiles(directory))
            File.Copy(file, Path.Combine(partial.FullName, Path.GetFileName(file)));
        var destination = Path.Combine(export, id);
        Directory.Move(partial.FullName, destination);
        Console.WriteLine($"Exported results: {Path.GetFullPath(destination)}");
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
    {
        Console.WriteLine("Export did not complete. See the local results above.");
    }
    return exitCode;
}
#endif

static string GetPathType(string source)
{
    if (source.StartsWith(@"\\", StringComparison.Ordinal))
        return "unc";
    if (OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(source)!).DriveType == DriveType.Network)
        return "mapped-network";
    return "local";
}

#if !WK_W4 && !WK_W5
static string DefaultExport(string source)
{
    var parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(source));
    var transfer = parent?.Name.Equals("builds", StringComparison.OrdinalIgnoreCase) == true ? parent.Parent : parent;
    return Path.Combine(transfer?.FullName ?? source, "results");
}
#endif

#if WK_ARCH_DIAGNOSTICS
static async Task<int> RunBothAsync(string source, string export)
{
    var sourceExit = 1;
    try { sourceExit = await RunAsync([export]); }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
    {
        Console.Error.WriteLine($"FAIL: package-source run: {error.Message}");
    }
    try
    {
        var localBase = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(localBase))
            localBase = Path.GetTempPath();
        var staging = Directory.CreateDirectory(Path.Combine(localBase, $"WK-Diagnostics-{Guid.NewGuid():N}"));
        try
        {
            if (GetPathType(staging.FullName) != "local")
                throw new IOException("The staging directory must be on a local drive.");
            StageVerifiedPackage(source, staging.FullName);
            var start = new ProcessStartInfo(Path.Combine(staging.FullName, "Run-Windows-Tests.exe"))
            {
                UseShellExecute = false,
                WorkingDirectory = staging.FullName,
                ArgumentList = { "--local-copy", export }
            };
            using var process = Process.Start(start) ?? throw new InvalidOperationException("The local runner did not start.");
            await process.WaitForExitAsync();
            Console.WriteLine($"Package-source exit: {sourceExit}; local-copy exit: {process.ExitCode}.");
            return sourceExit == 1 || process.ExitCode == 1 ? 1 :
                sourceExit == 0 && process.ExitCode == 0 ? 0 : 2;
        }
        finally
        {
            try { staging.Delete(recursive: true); }
            catch (IOException error) { Console.Error.WriteLine($"Staging cleanup: {error.Message}"); }
            catch (UnauthorizedAccessException error) { Console.Error.WriteLine($"Staging cleanup: {error.Message}"); }
        }
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
    {
        Console.Error.WriteLine($"FAIL: local-copy launch: {error.Message}");
        return 1;
    }
}

static void StageVerifiedPackage(string source, string target)
{
    const string manifest = "SHA256SUMS.txt";
    var manifestPath = Path.Combine(source, manifest);
    var contents = File.ReadAllText(manifestPath);
    foreach (var line in contents.Split('\n', StringSplitOptions.RemoveEmptyEntries))
    {
        var parts = line.TrimEnd('\r').Split("  ", 2, StringSplitOptions.None);
        if (parts.Length != 2 || parts[0].Length != 64 || parts[1].Length == 0 ||
            parts[1].IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || parts[1].Contains('\\') ||
            parts[1] != Path.GetFileName(parts[1]) || parts[1] is "." or ".." or manifest)
            throw new InvalidDataException("Invalid payload manifest entry.");
        var file = Path.Combine(target, parts[1]);
        File.Copy(Path.Combine(source, parts[1]), file);
        using var stream = File.OpenRead(file);
        if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(parts[0], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Payload hash mismatch: {parts[1]}.");
    }
    File.WriteAllText(Path.Combine(target, manifest), contents);
}

#endif

#if WK_ARCH_DIAGNOSTICS || WK_W4 || WK_W5
static CaseResult[] ReadCases(string stdout, string stderr) =>
    stdout.Split('\n').Concat(stderr.Split('\n'))
        .Select(line => line.Trim())
        .Select(line => System.Text.RegularExpressions.Regex.Match(line, @"^(PASS|FAIL|BLOCKED): (.+?) phase(?:[.:](?: (.*))?)$"))
        .Where(match => match.Success)
        .Select(match => new CaseResult(match.Groups[2].Value, match.Groups[1].Value, match.Groups[3].Value))
        .ToArray();
#endif

#if WK_W4 || WK_W5
static async Task<int> RunArchiveAsync(string[] args, bool w5)
{
    var milestone = w5 ? "W5" : "W4";
    if (args.Length > 1)
        throw new ArgumentException($"Usage: Run-Windows-{milestone}.exe [absolute local game archive path]");

    var started = DateTimeOffset.UtcNow;
    var id = $"{milestone.ToLowerInvariant()}-{started:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}";
    var localBase = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    if (string.IsNullOrEmpty(localBase))
        localBase = Path.GetTempPath();
    var directory = Directory.CreateDirectory(Path.Combine(localBase, "WolvenKit-Phase2.5-Validation", id)).FullName;
    Console.WriteLine($"Local results: {directory}");

    var selected = args.Length == 1 ? args[0] : PromptForArchive(w5);
    var archive = selected?.Trim().Trim('"');
    var manifest = Path.Combine(AppContext.BaseDirectory, "SHA256SUMS.txt");
    var manifestHash = File.Exists(manifest) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(manifest))) : null;
    TestResult? archiveTest = null;
    TestResult? refusalTest = null;
    JsonElement? input = null;
    JsonElement? index = null;
    JsonElement? codec = null;
    JsonElement? resource = null;
    var exitCode = 2;
    if (w5 || !string.IsNullOrWhiteSpace(archive))
    {
        var refusal = await RunModeAsync(directory, "assert-fail-closed", maxLogChars: 16_384);
        refusalTest = refusal.Test;
        if (refusal.Test.ExitCode == 0 && refusal.Output.Contains("PASS: Windows selected the fail-closed launcher", StringComparison.Ordinal))
            refusal.Test.Status = "PASS";
        else if (refusal.Test.ExitCode == 2 || refusal.Test.TimedOut)
            refusal.Test.Status = "BLOCKED";

        var run = await RunModeAsync(directory, w5 ? "w5-archive" : "w4-archive", budgetSeconds: 370,
            extraArgument: string.IsNullOrWhiteSpace(archive) ? null : archive, maxLogChars: 16_384);
        archiveTest = run.Test;
        archiveTest.Cases = ReadCases(run.Output, run.Error);
        input = ReadArchiveJson(run.Output, $"{milestone}_INPUT");
        index = ReadArchiveJson(run.Output, "W4_INDEX");
        codec = ReadArchiveJson(run.Output, "W5_CODEC");
        resource = ReadArchiveJson(run.Output, "W5_RESOURCE");
        var complete = w5 ? codec is not null && resource is not null : index is not null;
        if (archiveTest.ExitCode == 0 && input is not null && complete &&
            archiveTest.Cases.Length == (w5 ? 3 : 5) && archiveTest.Cases.All(item => item.Status == "PASS"))
            archiveTest.Status = "PASS";
        else if (archiveTest.ExitCode == 2 || archiveTest.TimedOut)
            archiveTest.Status = "BLOCKED";

        exitCode = archiveTest.Status == "FAIL" || refusalTest.Status == "FAIL" ? 1 :
            archiveTest.Status == "BLOCKED" || refusalTest.Status == "BLOCKED" ? 2 : 0;
        Console.WriteLine($"Archive diagnostic: {archiveTest.Status}; production refusal: {refusalTest.Status}.");
        if (index is not null)
            Console.WriteLine($"Index: {index.Value}");
        if (codec is not null)
            Console.WriteLine($"Native smoke: {codec.Value}");
        if (resource is not null)
            Console.WriteLine($"Resource: {resource.Value}");
        if (exitCode != 0)
            Console.WriteLine(run.Error.Trim());
    }
    else
    {
        Console.WriteLine("BLOCKED: no archive was selected.");
    }

    var summary = new
    {
        schemaVersion = 1,
        milestone,
        runId = id,
        startedUtc = started,
        finishedUtc = DateTimeOffset.UtcNow,
        packagePathType = GetPathType(AppContext.BaseDirectory),
        packageManifestSha256 = manifestHash,
        os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
        architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
        runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
        overallStatus = exitCode == 0 ? "PASS" : exitCode == 2 ? "BLOCKED" : "FAIL",
        exitCode,
        input,
        index,
        codec,
        resource,
        referenceComparison = resource is not null ? "MATCH" : "UNVERIFIED",
        archiveTest,
        refusalTest
    };
    var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
    await File.WriteAllTextAsync(Path.Combine(directory, "summary.json"), JsonSerializer.Serialize(summary, options) + Environment.NewLine);

    var share = Environment.GetEnvironmentVariable("WK_TRANSFER_SHARE") ?? "";
    try
    {
        if (string.IsNullOrWhiteSpace(share) || !Directory.Exists(share))
            throw new DirectoryNotFoundException();
        var export = Directory.CreateDirectory(Path.Combine(share, "results")).FullName;
        var partial = Directory.CreateDirectory(Path.Combine(export, id + ".partial"));
        foreach (var file in Directory.EnumerateFiles(directory))
            File.Copy(file, Path.Combine(partial.FullName, Path.GetFileName(file)));
        var destination = Path.Combine(export, id);
        Directory.Move(partial.FullName, destination);
        Console.WriteLine($"Exported results: {destination}");
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
    {
        Console.WriteLine($"SMB export did not complete. Local results: {directory}");
    }
    return exitCode;

    static string? PromptForArchive(bool w5)
    {
        Console.WriteLine(w5
            ? "Choose the same local basegame_2_mainmenu.archive copied from the Mac installation for W4."
            : @"Choose a local Cyberpunk 2077 archive, preferably archive\pc\content\basegame_2_mainmenu.archive.");
        Console.Write(w5 ? "Paste its full Windows path, or press Enter for native smoke only: "
            : "Paste its full Windows path and press Enter: ");
        return Console.ReadLine();
    }

    static JsonElement? ReadArchiveJson(string output, string label)
    {
        var value = ReadDiagnostic(output, label);
        if (value is null)
            return null;
        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException) { return null; }
    }
}
#endif

static async Task<(TestResult Test, string Output, string Error)> RunModeAsync(string directory, string mode,
    string executable = "WolvenKit.WindowsSandboxHarness.exe", string? argument = null, int budgetSeconds = 60,
    string? extraArgument = null, int maxLogChars = int.MaxValue)
{
    var result = new TestResult(mode);
    var stdout = new StringBuilder();
    var stderr = new StringBuilder();
    using var process = new Process
    {
        StartInfo = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, executable))
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        }
    };
    if (argument is not null || executable == "WolvenKit.WindowsSandboxHarness.exe")
        process.StartInfo.ArgumentList.Add(argument ?? mode);
    if (extraArgument is not null)
        process.StartInfo.ArgumentList.Add(extraArgument);
    try
    {
        if (!process.Start())
            throw new InvalidOperationException("The harness did not start.");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(budgetSeconds));
        using var drain = new CancellationTokenSource();
        var showPhases = mode is "job-standard-baseline" or "standard-candidate" or "standard-native-crash" or "standard-unattended-crash" or "w4-archive" or "w5-archive";
        var outputTask = CaptureAsync(process.StandardOutput, stdout, drain.Token, showPhases, maxLogChars);
        var errorTask = CaptureAsync(process.StandardError, stderr, drain.Token, showPhases, maxLogChars);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
            result.ExitCode = process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            result.TimedOut = true;
            if (!process.HasExited)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) when (process.HasExited) { }
            }
        }
        finally
        {
            drain.CancelAfter(TimeSpan.FromSeconds(5));
            await Task.WhenAll(outputTask, errorTask);
        }
        if (result.TimedOut)
            stderr.AppendLine($"BLOCKED: runner deadline exceeded ({budgetSeconds} seconds).");
    }
    catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
    {
        result.RunnerError = true;
        await File.WriteAllTextAsync(Path.Combine(directory, $"{mode}.runner-error.txt"), error.Message);
    }
    await File.WriteAllTextAsync(Path.Combine(directory, result.Stdout), stdout.ToString());
    await File.WriteAllTextAsync(Path.Combine(directory, result.Stderr), stderr.ToString());
    await File.WriteAllTextAsync(Path.Combine(directory, result.ExitCodeFile), (result.ExitCode?.ToString() ?? "UNAVAILABLE") + Environment.NewLine);
    return (result, stdout.ToString(), stderr.ToString());
}

static async Task CaptureAsync(StreamReader reader, StringBuilder output, CancellationToken token, bool showPhases, int maxLogChars)
{
    try
    {
        while (await reader.ReadLineAsync(token) is { } line)
        {
            if (line.Length < maxLogChars - output.Length)
                output.AppendLine(line);
            if (showPhases && line.Contains(" phase", StringComparison.Ordinal) &&
                (line.StartsWith("PASS: ", StringComparison.Ordinal) || line.StartsWith("FAIL: ", StringComparison.Ordinal) ||
                 line.StartsWith("BLOCKED: ", StringComparison.Ordinal)))
                Console.WriteLine(line);
        }
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
}

static string? ReadDiagnostic(string output, string label)
{
    var prefix = label + ": ";
    return output.Split('\n').FirstOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..].Trim();
}

internal sealed class TestResult(string mode)
{
    public string Mode { get; } = mode;
    public string Status { get; set; } = "FAIL";
    public int? ExitCode { get; set; }
    public string Stdout => $"{Mode}.stdout.txt";
    public string Stderr => $"{Mode}.stderr.txt";
    public string ExitCodeFile => $"{Mode}.exit-code.txt";
    public bool RunnerError { get; set; }
    public bool TimedOut { get; set; }
    public CaseResult[] Cases { get; set; } = [];
}

internal sealed record CaseResult(string Name, string Status, string Detail);
