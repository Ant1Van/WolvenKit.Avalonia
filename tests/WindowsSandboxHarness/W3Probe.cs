using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WolvenKit.Application;
using WolvenKit.Sandbox.Windows;
using WolvenKit.WindowsValidation;
using static WolvenKit.Sandbox.Windows.WindowsSandboxNative;

[SupportedOSPlatform("windows")]
internal static partial class W3Probe
{
    private static readonly WorkerPolicy Policy = new(TimeSpan.FromSeconds(15));
    private static bool standard;
    private static bool detached;
    private static bool candidate;
    private static string Model => standard ? "Standard AppContainer" : "LPAC";
    private const string HarnessName = "WolvenKit.WindowsSandboxHarness";
    private const string W5CodecAsset = "native/win-x64/wkcodec.dll";

    internal static async Task<int> RunAsync(string[] args)
    {
        var archiveRun = args is ["w4-archive", _] or ["w5-archive", _] or ["w5-archive"];
        candidate = archiveRun || args is ["standard-baseline" or "standard-candidate" or "standard-native-crash" or "standard-unattended-crash"] ||
            args is ["--w3-abrupt-root" or "--w3-outer", _, "candidate-detached"];
        detached = archiveRun || args is ["standard-candidate" or "standard-native-crash" or "standard-unattended-crash"] || args is ["job-detached-lpac" or "job-detached-standard"] ||
            args is ["--w3-abrupt-root" or "--w3-outer", _, "detached" or "standard-detached" or "candidate-detached"];
        if (candidate || args is ["appcontainer-standard" or "follow-up-standard" or "job-detached-standard"] ||
            args is ["--w3-abrupt" or "--w3-abrupt-root" or "--w3-nested" or "--w3-child", _, "standard" or "standard-detached"])
        {
            standard = true;
        }
        if (args.Length == 3 && (standard || detached))
            args = args[..2];
        try
        {
            return args switch
            {
                ["w4-archive", var path] => await RunParentAsync(archivePath: path),
                ["w5-archive", var path] => await RunParentAsync(archivePath: path, w5: true),
                ["w5-archive"] => await RunParentAsync(w5: true),
                ["w3"] => await RunParentAsync(),
                ["standard-baseline"] => await RunParentAsync(jobOnly: true),
                ["standard-candidate"] => await RunParentAsync(interactiveCrash: false),
                ["standard-native-crash"] => await RunParentAsync(crashOnly: true),
                ["standard-unattended-crash"] => await RunParentAsync(crashOnly: true, unattendedCrash: true),
                ["--native-crash-host"] => await RunNativeCrashFixtureAsync(
                    Console.OpenStandardInput(), Console.OpenStandardOutput(), announceReady: true),
                ["--quota-hold"] => await Console.In.ReadLineAsync() == "done" ? 0 : 1,
                ["job-diagnostics" or "job-detached-lpac" or "job-detached-standard"] => await RunParentAsync(jobOnly: true),
                ["appcontainer-lpac" or "appcontainer-standard"] => await RunParentAsync(comparison: true),
                ["follow-up-lpac" or "follow-up-standard"] => await RunParentAsync(comparison: true, interactiveCrash: false),
                ["--w3-outer", var sid] => await RunJobHelperAsync(sid, nested: false, descendant: false, outer: true),
                ["--w3-child", var mode] => await RunChildAsync(mode),
                ["--w3-descendant"] when InProbe => await RunDescendantAsync(),
                ["--w3-descendant-bootstrap"] when InProbe => W3NativeDiagnostics.BootstrapExitCode,
                ["--w3-abrupt", var sid] => await RunJobHelperAsync(sid, nested: false, descendant: true),
                ["--w3-abrupt-root", var sid] => await RunJobHelperAsync(sid, nested: false, descendant: false),
                ["--w3-nested", var sid] => await RunJobHelperAsync(sid, nested: true, descendant: false),
                _ => 1
            };
        }
        catch (Win32Exception error)
        {
            Console.Error.WriteLine($"BLOCKED: {error.Message}");
            return 2;
        }
        catch (ProbeBlockedException error)
        {
            Console.Error.WriteLine($"BLOCKED: {error.Message}");
            return 2;
        }
        catch (Exception error)
        {
            var detail = error is IOException or UnauthorizedAccessException
                ? $"{error.GetType().Name} (0x{error.HResult:X8})"
                : error.Message;
            Console.Error.WriteLine($"FAIL: {detail}");
            return 1;
        }
    }

    private static bool InProbe => Environment.GetEnvironmentVariable(WindowsAppContainerLauncher.DiagnosticProbeEnvironmentVariable) == "1";

    private static async Task<int> RunParentAsync(bool jobOnly = false, bool comparison = false, bool interactiveCrash = true,
        bool crashOnly = false, bool unattendedCrash = false, string? archivePath = null, bool w5 = false)
    {
        using var user = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
            throw new ProbeBlockedException("Run the Windows diagnostic harness from a non-elevated account.");
        Console.WriteLine($"Windows: {RuntimeInformation.OSDescription}");
        Console.WriteLine($"Edition: {Microsoft.Win32.Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID", "unavailable")}");
        Console.WriteLine($"Architecture: {RuntimeInformation.ProcessArchitecture}; Runtime: {RuntimeInformation.FrameworkDescription}; Elevated: false");

        Console.WriteLine($"OS architecture: {RuntimeInformation.OSArchitecture}; Image: {Environment.ProcessPath}; " +
            $"Path type: {(AppContext.BaseDirectory.StartsWith(@"\\", StringComparison.Ordinal) ? "UNC" : "local or mapped drive")}.");
        Console.WriteLine($"Update build revision: {Microsoft.Win32.Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR", "unavailable")}.");

        var milestone = w5 ? "W5" : archivePath is null ? "W3" : "W4";
        var profile = $"WolvenKit.{milestone}.{Guid.NewGuid():N}";
        var code = CreateAppContainerProfile(profile, profile, $"WolvenKit {milestone} {Model} validation", IntPtr.Zero, 0, out var sid);
        if (code < 0)
            throw new ProbeBlockedException($"CreateAppContainerProfile failed (HRESULT 0x{code:X8}).");
        DirectoryInfo? root = null;
        try
        {
            var localProfile = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!Path.IsPathFullyQualified(localProfile) || localProfile.StartsWith(@"\\", StringComparison.Ordinal) ||
                new DriveInfo(Path.GetPathRoot(localProfile)!).DriveType == DriveType.Network)
                throw new ProbeBlockedException("A local user-profile staging directory is required.");
            root = Directory.CreateDirectory(Path.Combine(localProfile, $"wk-{milestone.ToLowerInvariant()}-{Guid.NewGuid():N}"));
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            acl.AddAccessRule(new FileSystemAccessRule(user.User!, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            root.SetAccessControl(acl);
            var sidIdentity = new SecurityIdentifier(sid);
            Grant(root, sidIdentity, FileSystemRights.Traverse, InheritanceFlags.None);
            var deployment = root.CreateSubdirectory("runtime");
            StageRuntime(deployment, includeFixtures: !candidate, includeNativeCrash: crashOnly, includeW5Codec: w5);
            Grant(deployment, sidIdentity, FileSystemRights.ReadAndExecute,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
            var image = Path.Combine(deployment.FullName, HarnessName + ".exe");

            if (w5)
                return await RunW5Async(image, root, sidIdentity, sid, archivePath);
            if (archivePath is not null)
                return await RunW4Async(image, root, sidIdentity, sid, archivePath);

            if (unattendedCrash)
                return await RunPhaseAsync("unattended native crash", token =>
                    CheckUnattendedCrashAsync(image, sid, sidIdentity.Value, token));

            if (crashOnly)
                return await RunPhaseAsync("debugger-observed native crash", token =>
                    CheckNativeCrashUnderDebuggerAsync(image, sid, token));

            if (jobOnly)
            {
                Console.WriteLine($"Job model: {Model}; console launch: {(detached ? "DETACHED_PROCESS" : "CREATE_NO_WINDOW")}.");
                var owned = await RunPhaseAsync("owned Job identity", async token =>
                {
                    await using var worker = await StartReadyAsync(image, sid, "hold", token);
                    if (candidate)
                        RequireCandidateMembers(worker, "Standard baseline membership");
                    else
                        RequireSingleWorker(worker, "owned Job identity");
                });
                if (candidate)
                    return owned;
                if (detached)
                {
                    var cancel = await RunPhaseAsync("detached cancellation", token =>
                        CheckTerminationAsync(image, sid, cancel: true, descendant: false, token));
                    var timeout = await RunPhaseAsync("detached timeout", token =>
                        CheckTerminationAsync(image, sid, cancel: false, descendant: false, token));
                    var abrupt = await RunPhaseAsync("detached abrupt parent", token =>
                        CheckAbruptAsync(image, sidIdentity, descendant: false, token));
                    return Combine([owned, cancel, timeout, abrupt]);
                }

                var outer = await RunPhaseAsync("controlled outer Job", token =>
                    CheckNestedJobAsync(image, sidIdentity, token, restrictiveMode: false));
                var restrictive = await RunPhaseAsync("restrictive outer Job", token =>
                    CheckNestedJobAsync(image, sidIdentity, token));
                return Combine([owned, outer, restrictive]);
            }

            if (candidate)
                return await RunStandardCandidateAsync(image, root, sidIdentity, sid);

            Console.WriteLine($"AppContainer model: {Model}; worker staging is local to the user profile.");
            var outcomes = new List<int>
            {
                await RunPhaseAsync("CLR startup", async token =>
                {
                    await using var worker = await StartReadyAsync(image, sid, "hold", token, observeJob: false);
                }),
                await RunPhaseAsync("Core/RED4 uncompressed", token => CheckCoreAsync(image, sid, token)),
                await RunPhaseAsync("native Winsock diagnostics", token => CheckWinsockAsync(image, sid, token)),
                await RunPhaseAsync("filesystem and IPC handles", token => CheckIsolationAsync(image, root, sidIdentity, sid, token)),
                await RunPhaseAsync("launch rejection", token => CheckLaunchRejectionAsync(image, sid, token)),
                await RunPhaseAsync("oversized IPC", token => CheckOversizedAsync(image, sid, token)),
                await RunPhaseAsync("worker cancellation", token => CheckTerminationAsync(image, sid, true, false, token)),
                await RunPhaseAsync("worker timeout", token => CheckTerminationAsync(image, sid, false, false, token)),
                await RunPhaseAsync("worker abrupt parent", token => CheckAbruptAsync(image, sidIdentity, false, token))
            };
            if (interactiveCrash)
                outcomes.Add(await RunPhaseAsync("worker crash", token => CheckCrashAsync(image, sid, token)));
            else
            {
                Console.WriteLine("BLOCKED: worker crash phase: the native Fail Fast dialog requires a separate interactive run.");
                outcomes.Add(2);
            }
            foreach (var test in W3NetworkDiagnostics.Cases)
                outcomes.Add(await RunPhaseAsync(test.Label, token =>
                    W3NetworkDiagnostics.CheckAsync(test, ct => StartReadyAsync(image, sid, "network", ct), token)));
            Console.WriteLine("BLOCKED: non-loopback transport phase: no controlled peer was configured.");
            if (comparison)
                outcomes.Add(2);
            outcomes.AddRange([
                await RunPhaseAsync("native descendant bootstrap", token => CheckNativeDescendantAsync(image, sid, token)),
                await RunPhaseAsync("descendant cancellation", token => CheckTerminationAsync(image, sid, true, true, token)),
                await RunPhaseAsync("descendant timeout", token => CheckTerminationAsync(image, sid, false, true, token)),
                await RunPhaseAsync("descendant abrupt parent", token => CheckAbruptAsync(image, sidIdentity, true, token)),
                await RunPhaseAsync("nested Job", token => CheckNestedJobAsync(image, sidIdentity, token))
            ]);
            if (outcomes.Contains(1))
                return 1;
            if (outcomes.Contains(2))
                return 2;
            Console.WriteLine(comparison ? $"PASS: {Model} diagnostic cases." : "PASS: W3 synthetic LPAC and Job boundary.");
            return 0;
        }
        finally
        {
            try { root?.Delete(recursive: true); }
            finally
            {
                FreeSid(sid);
                code = DeleteAppContainerProfile(profile);
                if (code < 0)
                    throw new InvalidOperationException($"DeleteAppContainerProfile failed (HRESULT 0x{code:X8}).");
            }
        }
    }

    private static async Task<int> RunPhaseAsync(string label, Func<CancellationToken, Task> run)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            await run(deadline.Token);
            Console.WriteLine($"PASS: {label} phase.");
            return 0;
        }
        catch (Exception error) when (error is ProbeBlockedException or Win32Exception or OperationCanceledException)
        {
            Console.Error.WriteLine($"BLOCKED: {label} phase: {DescribePhaseError(error)}");
            return 2;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"FAIL: {label} phase: {DescribePhaseError(error)}");
            return 1;
        }
    }

    private static string DescribePhaseError(Exception error) => error is IOException or UnauthorizedAccessException
        ? $"{error.GetType().Name} (0x{error.HResult:X8})"
        : error.Message;

    private static void StageRuntime(DirectoryInfo directory, bool includeFixtures, bool includeNativeCrash, bool includeW5Codec)
    {
        var source = AppContext.BaseDirectory;
        using var deps = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(source, HarnessName + ".deps.json")));
        var root = deps.RootElement;
        var name = root.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
        var assets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            HarnessName + ".exe", HarnessName + ".deps.json", HarnessName + ".runtimeconfig.json"
        };
        foreach (var library in root.GetProperty("targets").GetProperty(name).EnumerateObject())
            foreach (var kind in new[] { "runtime", "native" })
                if (library.Value.TryGetProperty(kind, out var group))
                    foreach (var asset in group.EnumerateObject())
                        assets.Add(Path.GetFileName(asset.Name));
        if (includeNativeCrash)
        {
            if (!File.Exists(Path.Combine(source, NativeCrashLibrary)))
                throw new ProbeBlockedException("The native crash fixture DLL is absent from the package.");
            assets.Add(NativeCrashLibrary);
        }
        if (includeW5Codec)
            assets.Add(W5CodecAsset);
        var manifest = includeFixtures ? null : File.ReadLines(Path.Combine(source, "SHA256SUMS.txt"))
            .Select(line => line.Split("  ", 2, StringSplitOptions.None))
            .ToDictionary(parts => parts[1], parts => parts[0], StringComparer.OrdinalIgnoreCase);
        foreach (var asset in assets)
        {
            var destination = Path.Combine(directory.FullName, asset);
            if (asset == W5CodecAsset)
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(Path.Combine(source, asset), destination);
            if (manifest is null)
                continue;
            using var staged = File.OpenRead(destination);
            if (!manifest.TryGetValue(asset, out var expected) ||
                !Convert.ToHexString(SHA256.HashData(staged)).Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Staged runtime asset failed package verification: {asset}.");
        }
        if (!includeFixtures)
            return;
        foreach (var fixture in new[] { "windows-smoke.archive", "windows-smoke.cr2w" })
        {
            var input = Path.Combine(source, fixture);
            if (File.Exists(input))
                File.Copy(input, Path.Combine(directory.FullName, fixture));
        }
    }

    private static void Grant(DirectoryInfo path, SecurityIdentifier sid, FileSystemRights rights, InheritanceFlags inheritance)
    {
        var acl = path.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(sid, rights, inheritance, PropagationFlags.None, AccessControlType.Allow));
        path.SetAccessControl(acl);
    }

    private static async Task CheckWinsockAsync(string image, IntPtr sid, CancellationToken token)
    {
        var host = W3NativeDiagnostics.ProbeWinsock();
        WriteWinsockResult("Host", host);
        await using var session = await StartReadyAsync(image, sid, "winsock", token);
        var sandboxWinsock = await FrameProtocol.ReadAsync<W3NativeDiagnostics.WinsockResult>(session.Output, token).WaitAsync(token);
        var exit = await session.Completion.WaitAsync(token);
        Require(sandboxWinsock is not null && exit.ExitCode == 0, $"Native Winsock probe returned no valid result (exit {exit.ExitCode}).");
        WriteWinsockResult(Model, sandboxWinsock!);
        if (host.Startup != 0 || host.Version != 0x0202 || host.Sockets.Length != 4 || host.Sockets.Any(item => item.Error != 0))
            throw new ProbeBlockedException("The native Winsock host positive control did not complete successfully.");
        if (sandboxWinsock!.Startup != 0 || sandboxWinsock.Version != 0x0202)
            throw new ProbeBlockedException($"Winsock did not initialize in {Model} (Win32 {sandboxWinsock.Startup}).");
        if (sandboxWinsock.Sockets.Length != 4 || sandboxWinsock.Sockets.Any(item => item.Error != 0))
            throw new ProbeBlockedException($"Winsock initialized in {Model}, but some socket types could not be created.");
        Console.WriteLine("Native Winsock initialized and created all four socket types.");
    }

    private static void WriteWinsockResult(string label, W3NativeDiagnostics.WinsockResult result)
    {
        var version = result.Version is ushort negotiated ? $"0x{negotiated:X4}" : "unavailable";
        Console.WriteLine($"{label} native Winsock: ws2_32.dll already loaded={result.ModuleWasLoaded}; " +
            $"WSAStartup(2.2)={result.Startup}; negotiated version={version}.");
        foreach (var socket in result.Sockets)
            Console.WriteLine($"{label} WSASocketW {socket.Family}/{socket.Type}: error={socket.Error}.");
    }

    private static async Task CheckNativeDescendantAsync(string image, IntPtr sid, CancellationToken token)
    {
        W3NativeDiagnostics.ReportProcessPolicies("Host");
        await using var session = await StartReadyAsync(image, sid, "native-descendant", token);
        try
        {
            var pids = W3JobDiagnostics.Capture("before native descendant launch", session);
            var limits = session.ReadJobLimits();
            Console.WriteLine($"Owned Job: LimitFlags=0x{limits.LimitFlags:X}; ActiveProcessLimit={limits.ActiveProcessLimit}; " +
                $"ActiveProcesses={limits.ActiveProcesses}; active limit={(limits.LimitFlags & 0x8) != 0}; " +
                $"breakaway={(limits.LimitFlags & 0x800) != 0}; silent breakaway={(limits.LimitFlags & 0x1000) != 0}.");
            Require((limits.LimitFlags & 0x1800) == 0, "Unexpected breakaway policy in the owned Job.");
            Require(pids.SequenceEqual([session.Info.HostWorkerProcessId]) && limits.ActiveProcesses == 1 && (limits.LimitFlags & 0x8) != 0,
                "Unexpected Job accounting or missing active process limit before the descendant probe.");
            await FrameProtocol.WriteAsync(session.Input, "probe", token).WaitAsync(token);
            var start = await FrameProtocol.ReadAsync<W3NativeDiagnostics.DescendantStart>(session.Output, token).WaitAsync(token)
                ?? throw new InvalidOperationException("Native descendant creation returned no result.");
            if (start.Error is int error)
            {
                var failure = error switch
                {
                    5 => "access denied",
                    1816 => "quota",
                    _ => "other"
                };
                throw new ProbeBlockedException($"{Model} CreateProcessW failed before PID/handle acquisition (Win32 {error}, {failure}).");
            }
            var pid = start.Pid ?? throw new InvalidOperationException("CreateProcessW returned no PID.");
            var descendantPids = W3JobDiagnostics.Capture("suspended native descendant", session);
            if (pid <= 0 || pid == session.Info.HostWorkerProcessId ||
                !descendantPids.ToHashSet().SetEquals([session.Info.HostWorkerProcessId, pid]))
            {
                await FrameProtocol.WriteAsync(session.Input, "abort", token).WaitAsync(token);
                await session.Completion.WaitAsync(token);
                throw new InvalidOperationException("The suspended native descendant was not verified in the owned Job.");
            }
            Console.WriteLine($"Native CreateProcessW returned PID {pid} and handles. Owned Job membership verified before resume.");
            await FrameProtocol.WriteAsync(session.Input, "resume", token).WaitAsync(token);
            var bootstrap = await FrameProtocol.ReadAsync<int?>(session.Output, token).WaitAsync(token);
            if (bootstrap != W3NativeDiagnostics.BootstrapExitCode)
                throw new ProbeBlockedException($"Native descendant did not reach its CLR sentinel (exit {bootstrap:X8}).");
            Require((await session.Completion.WaitAsync(token)).ExitCode == 0, "Native descendant probe worker exited unexpectedly.");
            Console.WriteLine("Native descendant reached the CLR sentinel. Descendant cleanup is tested separately.");
        }
        finally
        {
            await session.TerminateAsync(CancellationToken.None);
            Console.Error.Write(await session.Diagnostics);
        }
    }

    private static async Task CheckIsolationAsync(string image, DirectoryInfo root, SecurityIdentifier identity, IntPtr sid,
        CancellationToken token)
    {
        var allowed = new FileInfo(Path.Combine(root.FullName, "allowed.txt"));
        var canary = Path.Combine(root.FullName, "canary.txt");
        File.WriteAllText(allowed.FullName, "allowed");
        File.WriteAllText(canary, "private");
        Require(File.ReadAllText(canary) == "private", "Host file read control failed.");
        using (File.OpenWrite(canary)) { }
        var acl = allowed.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.Read, AccessControlType.Allow));
        allowed.SetAccessControl(acl);

        var packageCanary = new FileInfo(Path.Combine(root.FullName, "all-application-packages.txt"));
        File.WriteAllText(packageCanary.FullName, "package-canary");
        var packages = new SecurityIdentifier("S-1-15-2-1");
        var canaryAcl = packageCanary.GetAccessControl();
        canaryAcl.AddAccessRule(new FileSystemAccessRule(packages, FileSystemRights.Read, AccessControlType.Allow));
        packageCanary.SetAccessControl(canaryAcl);
        Require(File.ReadAllText(packageCanary.FullName) == "package-canary", "Host package canary control failed.");
        using (File.OpenWrite(allowed.FullName)) { }
        var forbidden = Path.Combine(root.FullName, "forbidden.txt");
        File.WriteAllText(forbidden, "host create control");
        File.Delete(forbidden);

        var attributes = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Inherit = 1 };
        Check(CreatePipe(out var decoy, out var write, ref attributes, 0), "Create inheritable decoy");
        using (decoy)
        using (write)
        {
            Require(GetHandleInformation(decoy.DangerousGetHandle(), out var flags) && (flags & 1) != 0,
                "The host decoy was not inheritable.");
            var saved = Environment.GetEnvironmentVariable("WK_W3_PARENT_CANARY");
            WindowsAppContainerSession started;
            Environment.SetEnvironmentVariable("WK_W3_PARENT_CANARY", "synthetic");
            try { started = await StartReadyAsync(image, sid, "isolation", token, decoy); }
            finally { Environment.SetEnvironmentVariable("WK_W3_PARENT_CANARY", saved); }
            await using var session = started;
            Console.WriteLine("PASS: three IPC handles present, decoy and Job handle absent before resume.");
            var options = new IsolationOptions(allowed.FullName, canary, forbidden, packageCanary.FullName, standard);
            await FrameProtocol.WriteAsync(session.Input, options, token).WaitAsync(token);
            var checks = await FrameProtocol.ReadAsync<Dictionary<string, string>>(session.Output, token).WaitAsync(token);
            var exit = await session.Completion.WaitAsync(token);
            var diagnostics = await session.Diagnostics.WaitAsync(token);
            if (diagnostics.Length != 0)
                Console.Error.Write(diagnostics);
            Require(checks is not null, $"The worker returned no isolation result (exit 0x{exit.ExitCode:X8}).");
            foreach (var (label, status) in checks!)
                Console.WriteLine($"{status}: {label}");
            var expected = new[] { "selected read", "private read denied", "private write denied", "selected write denied",
                "host create denied", "ALL APPLICATION PACKAGES expected access", "environment cleared" };
            Require(expected.ToHashSet().SetEquals(checks!.Keys) &&
                checks.Values.All(status => status == "PASS"), "An AppContainer filesystem or IPC check failed.");
            Require(exit.ExitCode == 0, $"The isolation worker exited with an error (0x{exit.ExitCode:X8}).");
        }
        Require(File.ReadAllText(allowed.FullName) == "allowed" && File.ReadAllText(canary) == "private" &&
            !File.Exists(Path.Combine(root.FullName, "forbidden.txt")), "A protected fixture was modified.");
        Console.WriteLine($"ALL APPLICATION PACKAGES expected access in {Model}: {(standard ? "read allowed" : "read denied")}.");
    }

    private static async Task CheckCoreAsync(string image, IntPtr sid, CancellationToken token)
    {
        await using var session = await StartReadyAsync(image, sid, "core", token);
        var result = await FrameProtocol.ReadAsync<string>(session.Output, token).WaitAsync(token);
        var exit = await session.Completion.WaitAsync(token);
        if (exit.ExitCode != 0 || result is null)
        {
            Console.Error.Write(await session.Diagnostics.WaitAsync(token));
            throw new InvalidOperationException($"Core/RED4 worker failed (0x{exit.ExitCode:X8}). See the worker exception in stderr.");
        }
        Console.WriteLine(result);
    }

    private static async Task<WindowsAppContainerSession> StartReadyAsync(string image, IntPtr sid, string mode, CancellationToken token, SafeFileHandle? decoy = null, bool observeJob = true,
        WorkerPolicy? workerPolicy = null, uint activeProcessLimit = 8)
    {
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(token);
        startup.CancelAfter(Policy.OperationTimeout);
        var collect = observeJob && mode is ("hold" or "native-descendant" or "descendant" or "candidate-client-hold");
        Action<SafeFileHandle, int>? observer = collect
            ? (job, pid) => W3JobDiagnostics.Capture($"{mode} suspended", job, pid) : null;
        var arguments = "--w3-child " + mode + (standard ? " standard" : "");
        var session = StartProbe(image, sid, arguments, startup.Token, decoy, observer, workerPolicy, activeProcessLimit);
        try
        {
            var ready = await FrameProtocol.ReadAsync<string>(session.Output, startup.Token).WaitAsync(startup.Token);
            if (ready != "ready")
            {
                var code = (await session.Completion.WaitAsync(startup.Token)).ExitCode;
                var diagnostics = await session.Diagnostics.WaitAsync(startup.Token);
                Console.Error.WriteLine(diagnostics);
                throw new ProbeBlockedException($"{Model} CLR bootstrap failed before readiness (process exit 0x{code:X8}).");
            }
            if (collect)
                W3JobDiagnostics.Capture($"{mode} ready", session);
            Console.Error.WriteLine($"{Model} readiness PASS: own SID allowed, ALL_APPLICATION_PACKAGES " +
                $"{(standard ? "allowed" : "denied")}, empty capabilities, atomic Job membership.");
            return session;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            await session.DisposeAsync();
            Console.Error.WriteLine(await session.Diagnostics);
            throw new ProbeBlockedException($"{Model} CLR bootstrap did not report readiness within 15 seconds.");
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    private static WindowsAppContainerSession StartProbe(string image, IntPtr sid, string arguments, CancellationToken token,
        SafeFileHandle? decoy = null, Action<SafeFileHandle, int>? observer = null,
        WorkerPolicy? workerPolicy = null, uint activeProcessLimit = 8) =>
        standard
            ? WindowsAppContainerLauncher.StartStandardDiagnostic(image, sid, arguments, workerPolicy ?? Policy, token, decoy, observer, detached, activeProcessLimit)
            : WindowsAppContainerLauncher.StartLegacyLpacDiagnostic(image, sid, arguments, Policy, token, decoy, observer, detached);

    private static async Task CheckLaunchRejectionAsync(string image, IntPtr sid, CancellationToken token)
    {
        try
        {
            await using var unexpected = StartProbe(Path.ChangeExtension(image, ".missing.exe"), sid,
                "--w3-child hold", token);
            throw new InvalidOperationException("A missing executable unexpectedly started.");
        }
        catch (Win32Exception error) when (error.NativeErrorCode is 2 or 3) { }
        Console.WriteLine("PASS: missing image rejected.");

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try
        {
            await using var unexpected = StartProbe(image, sid, "--w3-child hold", cancelled.Token);
            throw new InvalidOperationException("A pre-cancelled launch unexpectedly succeeded.");
        }
        catch (OperationCanceledException) { }
        Console.WriteLine("PASS: startup cancellation rejected.");
    }

    private static async Task CheckTerminationAsync(string image, IntPtr sid, bool cancel, bool descendant, CancellationToken token)
    {
        await using var session = await StartReadyAsync(image, sid, descendant ? "descendant" : "hold", token);
        using var target = descendant ? Bind(await WaitForDescendantAsync(session, token)) : null;
        if (!descendant)
        {
            if (candidate)
                RequireCandidateMembers(session, cancel ? "before cancellation" : "before timeout");
            else
                RequireSingleWorker(session, cancel ? "before cancellation" : "before timeout");
        }
        var usage = await session.ReadResourceUsageAsync(token);
        Require(usage.IsComplete && usage.TreeResidentBytes >= usage.WorkerResidentBytes && usage.WorkerResidentBytes > 0,
            "Could not account for the processes in the Job.");
        if (candidate)
            Console.WriteLine($"Working set: worker={usage.WorkerResidentBytes}; owned tree={usage.TreeResidentBytes}.");
        if (!descendant && !candidate)
            Require(session.ReadJobPids().Length == 1 && usage.TreeResidentBytes == usage.WorkerResidentBytes,
                "The worker-only fixture unexpectedly has multiple processes.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        var pending = FrameProtocol.ReadAsync<string>(session.Output, CancellationToken.None);
        Require(!pending.IsCompleted, "The worker tree did not hold the IPC pipe open.");
        if (cancel)
            deadline.Cancel();
        else
            deadline.CancelAfter(TimeSpan.FromMilliseconds(250));
        try
        {
            await pending.WaitAsync(deadline.Token);
            throw new InvalidOperationException("The held worker returned an unexpected response.");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        Require(target?.HasExited != true, "The descendant exited before Job termination.");
        await session.TerminateAsync(token);
        if (target is not null)
        {
            await target.WaitForExitAsync(token);
            Require(target.ExitCode == 1, $"Unexpected descendant exit after Job termination (0x{target.ExitCode:X8}).");
        }
        Require(await pending.WaitAsync(token) is null, "The worker pipe did not reach EOF after termination.");
        Require(session.ReadJobPids().Length == 0, "The Job retained a process after termination.");
        var exit = await session.Completion.WaitAsync(token);
        Require(exit.ExitCode == 1, $"Unexpected worker exit after Job termination (0x{exit.ExitCode:X8}).");
        Console.WriteLine(descendant
            ? "PASS: worker and descendant exited, IPC reached EOF, and the Job is empty."
            : "PASS: worker exited, IPC reached EOF, and the Job is empty.");
    }

    private static async Task CheckOversizedAsync(string image, IntPtr sid, CancellationToken token)
    {
        await using var oversized = await StartReadyAsync(image, sid, "oversized", token);
        await FrameProtocol.WriteAsync(oversized.Input, "go", token).WaitAsync(token);
        try
        {
            await FrameProtocol.ReadAsync<string>(oversized.Output, token).WaitAsync(token);
            throw new InvalidOperationException("The IPC reader did not reject the oversized frame.");
        }
        catch (InvalidDataException error) when (error.Message == "The worker message exceeds the size limit.") { }
        await oversized.TerminateAsync(token);
        Console.WriteLine("PASS: oversized IPC frame rejected.");
    }

    private static async Task CheckCrashAsync(string image, IntPtr sid, CancellationToken token)
    {
        await using var crashing = await StartReadyAsync(image, sid, "crash", token);
        try
        {
            var armed = await FrameProtocol.ReadAsync<string>(crashing.Output, token).WaitAsync(token);
            if (armed is null && (await crashing.Completion.WaitAsync(token)).ExitCode == 2)
                throw new ProbeBlockedException("The crash fixture could not suppress process error dialogs.");
            Require(armed == "armed", "The crash fixture did not confirm process error dialog suppression.");
            await FrameProtocol.WriteAsync(crashing.Input, "go", token).WaitAsync(token);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(8));
            var exit = await crashing.Completion.WaitAsync(deadline.Token);
            Require(exit.ExitCode == W3NativeDiagnostics.FailFastExitCode, $"Unexpected fail-fast exit 0x{exit.ExitCode:X8}.");
            Require(await FrameProtocol.ReadAsync<string>(crashing.Output, token).WaitAsync(token) is null,
                "The crash did not close the worker IPC stream.");
            Require(crashing.ReadJobPids().Length == 0, "The Job retained a process after the crash.");
            Console.WriteLine($"PASS: crash contained (exit 0x{exit.ExitCode:X8}).");
        }
        finally
        {
            await crashing.TerminateAsync(CancellationToken.None);
            Console.Error.Write(await crashing.Diagnostics);
        }
    }

    private static async Task<int> RunChildAsync(string mode)
    {
        if (!InProbe)
            return 1;
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        await FrameProtocol.WriteAsync(output, "ready", CancellationToken.None);
        switch (mode)
        {
            case "w4-index" when standard:
                Console.SetOut(Console.Error);
                return await RunW4ChildAsync(input, output);
            case "w5-codec" or "w5-resource" when standard:
                Console.SetOut(Console.Error);
                return await RunW5ChildAsync(input, output, mode);
            case "hold":
                return await HoldAsync();
            case "core":
                try
                {
                    await FrameProtocol.WriteAsync(output, CoreRed4Smoke.Read(), CancellationToken.None);
                    return 0;
                }
                catch (Exception error)
                {
                    var detail = error.ToString();
                    Console.Error.WriteLine(detail[..Math.Min(detail.Length, 7600)]);
                    return 1;
                }
            case "candidate-client-hold":
                return await RunCandidateClientHoldAsync(input);
            case "candidate-core":
            case "candidate-damaged":
            case "candidate-commit":
            case "candidate-malformed":
            case "candidate-exit":
            case "candidate-access":
                return await RunCandidateChildAsync(mode, input, output);
            case "debugger-crash":
                return await RunNativeCrashFixtureAsync(input, output, announceReady: false);
            case "unattended-crash":
                return await RunUnattendedCrashFixtureAsync(input, output);
            case "peer-network":
                return await W3PeerDiagnostics.RunWorkerAsync(input, output);
            case "network":
                return await W3NetworkDiagnostics.RunWorkerAsync(input, output);
            case "winsock":
                await FrameProtocol.WriteAsync(output, W3NativeDiagnostics.ProbeWinsock(), CancellationToken.None);
                return 0;
            case "native-descendant":
                Require(await FrameProtocol.ReadAsync<string>(input, CancellationToken.None) == "probe", "No native probe signal.");
                var image = Environment.ProcessPath!;
                var directory = Path.GetDirectoryName(image)!;
                W3NativeDiagnostics.ReportProcessPolicies(Model);
                W3NativeDiagnostics.ReportRuntimeAccess(image, directory);
                return await W3NativeDiagnostics.ProbeDescendantAsync(input, output, image, directory);
            case "descendant":
                var options = new ProcessStartInfo(Environment.ProcessPath!)
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(Environment.ProcessPath!)!,
                    ArgumentList = { "--w3-descendant" }
                };
                Console.Error.WriteLine($"{Model} Process.Start: image={Path.GetFileName(options.FileName)}; " +
                    "argv=--w3-descendant; cwd=staged-runtime; flags=0x00000000; environment=inherited; UseShellExecute=false.");
                Process child;
                try
                {
                    child = Process.Start(options) ?? throw new InvalidOperationException("Process.Start returned no process.");
                }
                catch (Win32Exception error)
                {
                    Console.Error.WriteLine($"{Model} Process.Start failed before returning a process (Win32 {error.NativeErrorCode}).");
                    return 2;
                }
                using (child)
                {
                    Console.Error.WriteLine($"Descendant: Process.Start returned PID {child.Id}.");
                    return await HoldAsync();
                }
            case "oversized":
                Require(await FrameProtocol.ReadAsync<string>(input, CancellationToken.None) == "go", "No frame signal.");
                var header = new byte[4];
                BinaryPrimitives.WriteInt32LittleEndian(header, FrameProtocol.MaxFrameBytes + 1);
                await output.WriteAsync(header);
                await output.FlushAsync();
                return await HoldAsync();
            case "crash":
                if (!W3NativeDiagnostics.ArmCrashProbe())
                    return 2;
                await FrameProtocol.WriteAsync(output, "armed", CancellationToken.None);
                Require(await FrameProtocol.ReadAsync<string>(input, CancellationToken.None) == "go", "No crash signal.");
                W3NativeDiagnostics.RaiseFailFastException(IntPtr.Zero, IntPtr.Zero, 0);
                return 1;
            case "isolation":
                var isolation = await FrameProtocol.ReadAsync<IsolationOptions>(input, CancellationToken.None)
                    ?? throw new InvalidDataException("Missing isolation input.");
                var checks = new Dictionary<string, string>();
                Record("selected read", () => File.ReadAllText(isolation.Allowed) == "allowed");
                Record("private read denied", () => Denied(() => File.ReadAllText(isolation.Canary)));
                Record("private write denied", () => Denied(() => File.WriteAllText(isolation.Canary, "forbidden")));
                Record("ALL APPLICATION PACKAGES expected access", () => isolation.Standard
                    ? File.ReadAllText(isolation.PackageCanary) == "package-canary"
                    : Denied(() => File.ReadAllText(isolation.PackageCanary)));
                Record("selected write denied", () => Denied(() => File.WriteAllText(isolation.Allowed, "forbidden")));
                Record("host create denied", () => Denied(() => File.WriteAllText(isolation.Forbidden, "forbidden")));
                Record("environment cleared", () => Environment.GetEnvironmentVariable("WK_W3_PARENT_CANARY") is null);
                await FrameProtocol.WriteAsync(output, checks, CancellationToken.None);
                return 0;

                void Record(string label, Func<bool> probe)
                {
                    try { checks.Add(label, probe() ? "PASS" : "FAIL"); }
                    catch (Exception error) { RecordFailure(label, error); }
                }

                void RecordFailure(string label, Exception error)
                {
                    checks.Add(label, "FAIL");
                    for (Exception? cause = error; cause is not null; cause = cause.InnerException)
                    {
                        var native = cause is Win32Exception win32 ? $", Win32 {win32.NativeErrorCode}" : "";
                        Console.Error.WriteLine($"{label}: {cause.GetType().Name} (0x{cause.HResult:X8}{native}).");
                    }
                }
            default:
                return 1;
        }
    }

    private static async Task<int> RunDescendantAsync()
    {
        using var output = Console.OpenStandardOutput();
        await FrameProtocol.WriteAsync(output, Environment.ProcessId, CancellationToken.None);
        return await HoldAsync();
    }

    private static async Task<int> HoldAsync()
    {
        await Task.Delay(Timeout.InfiniteTimeSpan);
        return 0;
    }

    private static bool Denied(Action action)
    {
        try { action(); return false; }
        catch (UnauthorizedAccessException) { return true; }
    }

    private static async Task<int> WaitForDescendantAsync(WindowsAppContainerSession session, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        int? pid;
        try
        {
            pid = await FrameProtocol.ReadAsync<int?>(session.Output, deadline.Token).WaitAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            Console.Error.WriteLine($"Descendant handshake timed out; Job member count: {session.ReadJobPids().Length}.");
            await session.TerminateAsync(token);
            Console.Error.Write(await session.Diagnostics.WaitAsync(token));
            throw new ProbeBlockedException("No descendant PID arrived before the handshake deadline.");
        }
        if (pid is null)
        {
            var exit = (await session.Completion.WaitAsync(deadline.Token)).ExitCode;
            Console.Error.Write(await session.Diagnostics.WaitAsync(deadline.Token));
            var message = $"IPC reached EOF before the descendant reported a PID (worker exit 0x{exit:X8}).";
            if (exit == 2)
                throw new ProbeBlockedException(message);
            throw new InvalidOperationException(message);
        }
        Require(pid > 0 && pid != session.Info.HostWorkerProcessId, "Invalid descendant PID.");
        var pids = W3JobDiagnostics.Capture("managed descendant ready", session);
        Require(pids.ToHashSet().SetEquals([session.Info.HostWorkerProcessId, pid.Value]),
            $"Reported descendant PID {pid} or the worker was missing, or the Job contained an unexpected process.");
        return pid.Value;
    }

    private static Process Bind(int pid)
    {
        var process = Process.GetProcessById(pid);
        try
        {
            _ = process.SafeHandle;
            return process;
        }
        catch { process.Dispose(); throw; }
    }

    private static async Task CheckAbruptAsync(string image, SecurityIdentifier identity, bool descendant, CancellationToken token)
    {
        var options = new ProcessStartInfo(image)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(image)!
        };
        options.ArgumentList.Add(descendant ? "--w3-abrupt" : "--w3-abrupt-root");
        options.ArgumentList.Add(identity.Value);
        if (candidate)
            options.ArgumentList.Add("candidate-detached");
        else if (detached)
            options.ArgumentList.Add(standard ? "standard-detached" : "detached");
        else if (standard)
            options.ArgumentList.Add("standard");
        using var helper = Process.Start(options) ?? throw new InvalidOperationException("Could not start the abrupt parent fixture.");
        var stderr = helper.StandardError.ReadToEndAsync();
        try
        {
            var line = await helper.StandardOutput.ReadLineAsync(token);
            if (line is null)
            {
                await helper.WaitForExitAsync(token);
                Console.Error.Write(await stderr.WaitAsync(token));
                var message = $"Abrupt parent returned no PID report (exit 0x{helper.ExitCode:X8}).";
                if (helper.ExitCode == 2)
                    throw new ProbeBlockedException(message);
                throw new InvalidOperationException(message);
            }
            var ids = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
            if (candidate)
            {
                Require(ids.Length is 1 or 2 && ids.Distinct().Count() == ids.Length, "Invalid candidate Job PID report.");
                await VerifyAbruptCandidateAsync(helper, ids, stderr, token);
                return;
            }
            Require(ids.Length == (descendant ? 2 : 1), "Invalid abrupt parent PID report.");
            using var worker = Bind(ids[0]);
            using var child = descendant ? Bind(ids[1]) : null;
            Require(!worker.HasExited && child?.HasExited != true, "An abrupt parent fixture exited early.");
            helper.Kill();
            await helper.WaitForExitAsync(token);
            Console.Error.Write(await stderr.WaitAsync(token));
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            await Task.WhenAll(worker.WaitForExitAsync(deadline.Token), child?.WaitForExitAsync(deadline.Token) ?? Task.CompletedTask);
            Console.WriteLine(descendant
                ? $"PASS: abrupt parent exit terminated the {Model} worker and its descendant."
                : $"PASS: abrupt parent exit terminated the {Model} worker.");
        }
        finally
        {
            if (!helper.HasExited)
                helper.Kill();
        }
    }

    private static async Task CheckNestedJobAsync(string image, SecurityIdentifier identity, CancellationToken token, bool restrictiveMode = true)
    {
        using var restrictive = CreateJobObjectW(IntPtr.Zero, null);
        Check(!restrictive.IsInvalid, "Create restrictive host Job");
        var limits = new JobLimits { Flags = 0x2000 | 0x8, ActiveProcessLimit = restrictiveMode ? 1u : 8u };
        Check(SetInformationJobObject(restrictive, 9, ref limits, (uint)Marshal.SizeOf<JobLimits>()), "Limit restrictive host Job");
        var options = new ProcessStartInfo(image)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        options.ArgumentList.Add(restrictiveMode ? "--w3-nested" : "--w3-outer");
        options.ArgumentList.Add(identity.Value);
        if (candidate)
            options.ArgumentList.Add("candidate-detached");
        else if (standard)
            options.ArgumentList.Add("standard");
        using var helper = Process.Start(options) ?? throw new InvalidOperationException("Could not start the nested Job fixture.");
        var diagnostics = helper.StandardError.ReadToEndAsync();
        try
        {
            Check(AssignProcessToJobObject(restrictive, helper.SafeHandle), "Assign restrictive host Job");
            await helper.StandardInput.WriteLineAsync("go");
            try
            {
                if (!restrictiveMode)
                {
                    var line = await helper.StandardOutput.ReadLineAsync(token);
                    var reported = line?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
                    Require(reported is { Length: > 0 } && reported.Length <= (candidate ? 2 : 1),
                        "The controlled outer Job helper did not report the expected workers.");
                    var pids = W3JobDiagnostics.Capture("controlled outer Job", restrictive, helper.Id);
                    Require(pids.ToHashSet().SetEquals(reported!.Append(helper.Id)), "The controlled outer Job membership was unexpected.");
                }
            }
            finally { helper.StandardInput.Close(); }
            var result = await helper.StandardOutput.ReadToEndAsync(token);
            await helper.WaitForExitAsync(token);
            Require(helper.ExitCode == 0 && result.StartsWith(restrictiveMode ? "PASS: nested Job rejected" : "PASS: controlled outer Job", StringComparison.Ordinal),
                $"The outer Job helper did not complete (exit {helper.ExitCode}).");
            Console.WriteLine(result.Trim());
        }
        finally
        {
            if (!helper.HasExited)
                helper.Kill();
            Console.Error.Write(await diagnostics.WaitAsync(TimeSpan.FromSeconds(5)));
        }
    }

    private static async Task<int> RunJobHelperAsync(string value, bool nested, bool descendant, bool outer = false)
    {
        var identity = new SecurityIdentifier(value);
        var bytes = new byte[identity.BinaryLength];
        identity.GetBinaryForm(bytes, 0);
        var sid = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, sid, bytes.Length);
            using var deadline = new CancellationTokenSource(Policy.OperationTimeout);
            if (nested)
            {
                Require(await Console.In.ReadLineAsync(deadline.Token) == "go", "Missing restrictive Job setup signal.");
                try
                {
                    await using var unexpected = StartProbe(Environment.ProcessPath!, sid,
                        "--w3-child hold", deadline.Token);
                    throw new InvalidOperationException("The restrictive Job unexpectedly permitted launch.");
                }
                catch (Win32Exception error) when (error.NativeErrorCode is 5 or 1450 or 1816 &&
                    error.Message.StartsWith("CreateProcessW", StringComparison.Ordinal))
                {
                    Console.WriteLine($"PASS: nested Job rejected launch (Win32 {error.NativeErrorCode}).");
                    return 0;
                }
            }
            if (outer)
                Require(await Console.In.ReadLineAsync(deadline.Token) == "go", "Missing outer Job setup signal.");
            await using var worker = await StartReadyAsync(Environment.ProcessPath!, sid, descendant ? "descendant" : "hold", deadline.Token);
            if (descendant)
            {
                var child = await WaitForDescendantAsync(worker, deadline.Token);
                Console.WriteLine($"{worker.Info.HostWorkerProcessId} {child}");
            }
            else
            {
                if (candidate)
                    Console.WriteLine(string.Join(' ', RequireCandidateMembers(worker, "before abrupt parent exit")));
                else
                {
                    RequireSingleWorker(worker, outer ? "controlled inner Job" : "before abrupt parent exit");
                    Console.WriteLine(worker.Info.HostWorkerProcessId);
                }
            }
            if (outer)
            {
                await Console.In.ReadToEndAsync(deadline.Token);
                Console.WriteLine("PASS: controlled outer Job member report.");
                return 0;
            }
            return await HoldAsync();
        }
        finally { Marshal.FreeHGlobal(sid); }
    }

    private static int Combine(int[] outcomes) => outcomes.Contains(1) ? 1 : outcomes.Contains(2) ? 2 : 0;

    private static void RequireSingleWorker(WindowsAppContainerSession session, string checkpoint)
    {
        var pids = W3JobDiagnostics.Capture(checkpoint, session);
        Require(pids.SequenceEqual([session.Info.HostWorkerProcessId]), "The worker-only fixture has unexpected Job members.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed record IsolationOptions(string Allowed, string Canary, string Forbidden, string PackageCanary, bool Standard);
    internal sealed class ProbeBlockedException(string message) : Exception(message);
}
