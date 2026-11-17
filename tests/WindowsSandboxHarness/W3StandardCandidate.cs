using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Sandbox.Windows;
using WolvenKit.WindowsValidation;
using static WolvenKit.Sandbox.Windows.WindowsSandboxNative;

[SupportedOSPlatform("windows")]
internal static partial class W3Probe
{
    private const int CommitRequest = 224 * 1024 * 1024;
    private const int StrictCommit = 192 * 1024 * 1024;
    private const int ForcedExit = unchecked((int)0xE0574B01);

    private static async Task<int> RunStandardCandidateAsync(string image, DirectoryInfo root, SecurityIdentifier identity, IntPtr sid)
    {
        Console.WriteLine("Standard candidate: DETACHED_PROCESS, exact Job accounting, zero additional capabilities.");
        var outcomes = new List<int>
        {
            await RunPhaseAsync("detached CLR and exact membership", async token =>
            {
                await using var worker = await StartReadyAsync(image, sid, "hold", token);
                RequireCandidateMembers(worker, "detached ready");
            }),
            await RunPhaseAsync("files and IPC handles", token => CheckIsolationAsync(image, root, identity, sid, token)),
            await RunPhaseAsync("synthetic ADS staging", token => CheckSyntheticAdsAsync(image, root, identity, sid, token)),
            await RunPhaseAsync("synthetic reparse rejection", token => CheckSyntheticReparseAsync(image, root, identity, sid, token)),
            await RunPhaseAsync("representative package access", token => ReportAccessAsync(image, root, sid, token)),
            await RunPhaseAsync("launch rejection", token => CheckLaunchRejectionAsync(image, sid, token)),
            await RunPhaseAsync("oversized IPC", token => CheckOversizedAsync(image, sid, token)),
            await RunPhaseAsync("malformed IPC", token => CheckMalformedCandidateAsync(image, sid, token)),
            await RunPhaseAsync("cancellation", token => CheckTerminationAsync(image, sid, true, false, token)),
            await RunPhaseAsync("timeout", token => CheckTerminationAsync(image, sid, false, false, token)),
            await RunPhaseAsync("WorkerClient cancellation", token => CheckClientLifecycleAsync(image, root, sid, true, token)),
            await RunPhaseAsync("WorkerClient timeout", token => CheckClientLifecycleAsync(image, root, sid, false, token)),
            await RunPhaseAsync("controlled outer Job", token => CheckNestedJobAsync(image, identity, token, restrictiveMode: false)),
            await RunPhaseAsync("abrupt broker exit", token => CheckAbruptAsync(image, identity, false, token)),
            await RunPhaseAsync("abrupt worker exit control", token => CheckForcedExitAsync(image, sid, token)),
            await RunPhaseAsync("owned active-process quota", token => CheckOwnedProcessQuotaAsync(image, sid, token)),
            await RunPhaseAsync("owned commit quota", token => CheckOwnedCommitQuotaAsync(image, sid, token)),
            await RunPhaseAsync("native Winsock diagnostics", token => CheckWinsockAsync(image, sid, token)),
            await RunPhaseAsync("WFP event-enumeration access", _ =>
            {
                CheckWfpEventAccess();
                return Task.CompletedTask;
            })
        };
        var loopback = new List<int>();
        foreach (var test in W3NetworkDiagnostics.Cases)
            loopback.Add(await RunPhaseAsync(test.Label, token =>
                W3NetworkDiagnostics.CheckAsync(test, ct => StartReadyAsync(image, sid, "network", ct), token, identity.Value)));
        outcomes.AddRange(loopback);
        outcomes.Add(await RunPeerMatrixAsync(image, sid, identity.Value));
        outcomes.Add(await RunPhaseAsync("Core/RED4 known answer", token => CheckCandidateCoreAsync(image, root, identity, sid, false, token)));
        outcomes.Add(await RunPhaseAsync("Core/RED4 damaged headers", token => CheckCandidateCoreAsync(image, root, identity, sid, true, token)));

        Console.WriteLine("BLOCKED: unattended WER phase: see the independent standard-unattended-crash result.");
        if (loopback.Contains(2))
            Console.WriteLine("BLOCKED: silent network drop attribution phase: no correlated Windows Filtering Platform drop evidence was collected.");
        Console.WriteLine("BLOCKED: shared package exposure review phase: the representative observations require policy review.");
        outcomes.Add(2);
        return Combine(outcomes.ToArray());
    }

    private static async Task<int> RunPeerMatrixAsync(string image, IntPtr sid, string packageSid)
    {
        W3PeerDiagnostics.Configuration? config = null;
        var configuration = await RunPhaseAsync("controlled peer configuration", _ =>
        {
            config = W3PeerDiagnostics.ReadConfiguration()
                ?? throw new ProbeBlockedException("No controlled peer configuration was supplied.");
            return Task.CompletedTask;
        });
        var outcomes = new List<int> { configuration };
        foreach (var family in new[] { AddressFamily.InterNetwork, AddressFamily.InterNetworkV6 })
        {
            IPAddress? peer = null;
            IPAddress? local = null;
            var familyLabel = family == AddressFamily.InterNetwork ? "IPv4" : "IPv6";
            var readiness = await RunPhaseAsync($"non-loopback {familyLabel} peer reachability", async token =>
            {
                peer = config?.GetAddress(family) ?? throw new ProbeBlockedException("No peer address configured for this family.");
                local = await W3PeerDiagnostics.VerifyReachabilityAsync(config!, peer, token);
            });
            outcomes.Add(readiness);
            foreach (var test in W3NetworkDiagnostics.Cases.Where(test => test.Family == family))
            {
                var label = "non-" + test.Label;
                outcomes.Add(await RunPhaseAsync(label, token =>
                    readiness == 0
                        ? W3PeerDiagnostics.CheckAsync(test, config!, peer!, local!, packageSid,
                            ct => StartReadyAsync(image, sid, "peer-network", ct), token)
                        : throw new ProbeBlockedException("The ordinary reachability control for this family did not pass.")));
            }
        }
        return Combine(outcomes.ToArray());
    }

    private static int[] RequireCandidateMembers(WindowsAppContainerSession worker, string checkpoint)
    {
        var pids = W3JobDiagnostics.Capture(checkpoint, worker);
        var workerPid = worker.Info.HostWorkerProcessId;
        Require(pids.Contains(workerPid) && pids.Length is 1 or 2, "Unexpected owned Job membership.");
        if (pids.Length == 2)
        {
            var consolePid = pids.Single(pid => pid != workerPid);
            Require(W3JobDiagnostics.IsVerifiedConsoleHost(worker.DiagnosticJob, workerPid, consolePid),
                $"Owned Job member {consolePid} is not a verified console host.");
            Require(pids.ToHashSet().SetEquals(worker.ReadJobPids()), "Owned Job membership changed after console-host verification.");
            Console.WriteLine($"Verified system conhost PID {consolePid}; it remains part of Job accounting and cleanup.");
        }
        return pids;
    }

    private static async Task VerifyAbruptCandidateAsync(Process helper, int[] ids, Task<string> stderr, CancellationToken token)
    {
        var members = new List<Process>();
        try
        {
            foreach (var pid in ids)
                members.Add(Bind(pid));
            Require(members.All(process => !process.HasExited), "An owned member exited before broker termination.");
            helper.Kill();
            await helper.WaitForExitAsync(token);
            Console.Error.Write(await stderr.WaitAsync(token));
            await Task.WhenAll(members.Select(process => process.WaitForExitAsync(token)));
            Console.WriteLine($"Verified exit of all {members.Count} previously identified owned members after the last Job handle closed.");
        }
        finally
        {
            foreach (var process in members)
                process.Dispose();
        }
    }

    private static async Task CheckForcedExitAsync(string image, IntPtr sid, CancellationToken token)
    {
        await using var worker = await StartReadyAsync(image, sid, "candidate-exit", token);
        await FrameProtocol.WriteAsync(worker.Input, "go", token).WaitAsync(token);
        var exit = await worker.Completion.WaitAsync(token);
        Require(exit.ExitCode == ForcedExit, $"Unexpected forced worker exit 0x{exit.ExitCode:X8}.");
        Require(await FrameProtocol.ReadAsync<string>(worker.Output, token).WaitAsync(token) is null, "The pipe stayed open after worker exit.");
        await worker.TerminateAsync(token);
        Require(worker.ReadJobPids().Length == 0, "The Job retained a process after forced exit.");
    }

    private static async Task CheckMalformedCandidateAsync(string image, IntPtr sid, CancellationToken token)
    {
        foreach (var variant in new[] { "invalid length", "invalid JSON", "truncated body" })
        {
            await using var worker = await StartReadyAsync(image, sid, "candidate-malformed", token);
            await FrameProtocol.WriteAsync(worker.Input, variant, token).WaitAsync(token);
            var rejected = false;
            try { await FrameProtocol.ReadAsync<string>(worker.Output, token).WaitAsync(token); }
            catch (InvalidDataException) when (variant != "truncated body") { rejected = true; }
            catch (EndOfStreamException) when (variant == "truncated body") { rejected = true; }
            Require(rejected, $"The broker accepted a {variant} response.");
            await worker.TerminateAsync(token);
            Require(worker.ReadJobPids().Length == 0, "Malformed IPC left a process in the Job.");
            Console.WriteLine($"Rejected {variant}; verified empty Job.");
        }
    }

    private static async Task CheckOwnedProcessQuotaAsync(string image, IntPtr sid, CancellationToken token)
    {
        async Task<uint> Probe(uint limit, bool strict)
        {
            await using var worker = await StartReadyAsync(image, sid, "hold", token, activeProcessLimit: limit);
            var original = RequireCandidateMembers(worker, "before owned process quota probe");
            var actual = worker.ReadJobLimits();
            Require((actual.LimitFlags & 8) != 0 && actual.ActiveProcessLimit == limit, "Owned process limit readback mismatch.");
            if (strict && original.Length != limit)
                throw new ProbeBlockedException("The strict owned Job did not reach the expected starting population.");
            var options = new ProcessStartInfo(image)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true, ArgumentList = { "--quota-hold" }
            };
            using var contender = Process.Start(options) ?? throw new InvalidOperationException("Could not start the quota fixture.");
            try
            {
                var assigned = AssignProcessToJobObject(worker.DiagnosticJob, contender.SafeHandle);
                var error = Marshal.GetLastPInvokeError();
                Console.WriteLine($"Owned process limit={limit}; attempted PID={contender.Id}; assigned={assigned}; Win32={error}.");
                if (strict)
                {
                    Require(!assigned, "The owned Job accepted a second process past its configured limit.");
                    if (error != 1816)
                        throw new ProbeBlockedException($"Owned Job assignment was rejected with Win32 {error}; quota causation was not proven.");
                    Require(original.ToHashSet().SetEquals(worker.ReadJobPids()), "Membership changed after quota rejection.");
                }
                else if (!assigned || !worker.ReadJobPids().Contains(contender.Id))
                    throw new ProbeBlockedException($"The default-cap positive control could not join the owned Job (Win32 {error}).");
            }
            finally
            {
                if (!contender.HasExited)
                {
                    try { contender.Kill(); }
                    catch (InvalidOperationException) when (contender.HasExited) { }
                }
                await contender.WaitForExitAsync(token);
            }
            await worker.TerminateAsync(token);
            Require(worker.ReadJobPids().Length == 0, "Quota test left a process in the Job.");
            return (uint)original.Length;
        }

        var population = await Probe(8, strict: false);
        await Probe(population, strict: true);
    }

    private static async Task CheckOwnedCommitQuotaAsync(string image, IntPtr sid, CancellationToken token)
    {
        async Task<int?> Probe(WorkerPolicy policy)
        {
            await using var worker = await StartReadyAsync(image, sid, "candidate-commit", token, workerPolicy: policy);
            var size = (uint)Marshal.SizeOf<JobLimits>();
            Check(QueryJobLimits(worker.DiagnosticJob, 9, out var limits, size, out var length), "Read owned Job commit limit");
            Require(length == size && (limits.Flags & 0x200) != 0 && limits.JobMemory.ToUInt64() == (ulong)policy.ResidentLimitBytes,
                "Owned Job commit limit readback mismatch.");
            await FrameProtocol.WriteAsync(worker.Input, "go", token).WaitAsync(token);
            var error = await FrameProtocol.ReadAsync<int?>(worker.Output, token).WaitAsync(token);
            Require((await worker.Completion.WaitAsync(token)).ExitCode == 0 && error.HasValue, "Commit probe returned no allocation result.");
            Console.WriteLine($"Commit cap={policy.ResidentLimitBytes}; allocation={CommitRequest}; Win32={error}.");
            await worker.TerminateAsync(token);
            Require(worker.ReadJobPids().Length == 0, "Commit quota test left a process in the Job.");
            return error;
        }

        if (await Probe(Policy) != 0)
            throw new ProbeBlockedException("The default-cap commit allocation positive control failed.");
        var strict = await Probe(Policy with { ResidentLimitBytes = StrictCommit });
        Require(strict != 0, "The kernel accepted one allocation larger than the entire Job commit cap.");
        if (strict is not (8 or 1455 or 1816))
            throw new ProbeBlockedException($"Commit failed with an inconclusive Win32 result {strict}.");
    }

    private static async Task CheckClientLifecycleAsync(string image, DirectoryInfo root, IntPtr sid, bool cancel, CancellationToken token)
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(token);
        var policy = new WorkerPolicy(TimeSpan.FromSeconds(cancel ? 15 : 8));
        var launcher = new CandidateLifecycleLauncher(async (request, deadline) =>
        {
            Require(request.Archive.CanonicalPath == Path.Combine(root.FullName, "client-synthetic.archive"),
                "Unexpected lifecycle fixture selection.");
            var worker = await StartReadyAsync(image, sid, "candidate-client-hold", deadline, workerPolicy: request.Policy);
            try
            {
                RequireCandidateMembers(worker, "before WorkerClient request");
                if (cancel)
                    caller.CancelAfter(TimeSpan.FromMilliseconds(750));
                return worker;
            }
            catch
            {
                await worker.DisposeAsync();
                throw;
            }
        });
        var directory = Path.GetDirectoryName(image)!;
        var deployment = new WorkerDeployment(Path.ChangeExtension(image, ".dll"), directory, image, directory);
        await using var client = new WorkerClient(deployment, launcher, policy);
        var observed = false;
        try { await client.OpenAsync(Path.Combine(root.FullName, "client-synthetic.archive"), caller.Token).WaitAsync(token); }
        catch (OperationCanceledException) when (cancel && caller.IsCancellationRequested && !token.IsCancellationRequested) { observed = true; }
        catch (TimeoutException) when (!cancel && !token.IsCancellationRequested) { observed = true; }
        Require(observed && launcher.Session is { VerifiedEmpty: true },
            "WorkerClient did not return the expected error and verify an empty owned Job.");
        Require((await launcher.Session!.Diagnostics.WaitAsync(token)).Contains("Received synthetic WorkerClient request.", StringComparison.Ordinal),
            "WorkerClient teardown occurred before the worker received the request.");
    }

    private sealed class CandidateLifecycleLauncher(Func<WorkerSandboxRequest, CancellationToken, Task<WindowsAppContainerSession>> start)
        : IWorkerSandboxLauncher
    {
        internal CandidateLifecycleSession? Session { get; private set; }

        public async ValueTask<IWorkerSandboxSession> StartAsync(WorkerSandboxRequest request, CancellationToken token)
        {
            Session = new CandidateLifecycleSession(await start(request, token));
            return Session;
        }
    }

    private sealed class CandidateLifecycleSession(WindowsAppContainerSession worker) : IWorkerSandboxSession
    {
        internal bool VerifiedEmpty { get; private set; }
        public SandboxSessionInfo Info => worker.Info;
        public Stream Input => worker.Input;
        public Stream Output => worker.Output;
        public Task<SandboxExit> Completion => worker.Completion;
        public Task<string> Diagnostics => worker.Diagnostics;

        public ValueTask<WorkerResourceUsage> ReadResourceUsageAsync(CancellationToken token) => worker.ReadResourceUsageAsync(token);
        public ValueTask DisposeAsync() => worker.DisposeAsync();

        public async ValueTask TerminateAsync(CancellationToken token)
        {
            await worker.TerminateAsync(token);
            VerifiedEmpty = worker.ReadJobPids().Length == 0 && (await worker.Completion.WaitAsync(token)).ExitCode == 1;
        }
    }

    private static async Task<int> RunCandidateClientHoldAsync(Stream input)
    {
        var request = await FrameProtocol.ReadAsync<WorkerRequest>(input, CancellationToken.None);
        Require(request?.Operation == WorkerOperation.OpenArchive, "Unexpected WorkerClient operation.");
        Console.Error.WriteLine("Received synthetic WorkerClient request.");
        return await HoldAsync();
    }

    private static async Task<int> RunCandidateChildAsync(string mode, Stream input, Stream output)
    {
        var request = await FrameProtocol.ReadAsync<string>(input, CancellationToken.None)
            ?? throw new InvalidDataException("Missing candidate fixture request.");
        switch (mode)
        {
            case "candidate-core":
            case "candidate-damaged":
                try
                {
                    var result = mode == "candidate-core" ? CoreRed4Smoke.Read(request) : CoreRed4Smoke.ReadDamaged(request);
                    await FrameProtocol.WriteAsync(output, result, CancellationToken.None);
                    return 0;
                }
                catch (Exception error)
                {
                    var detail = error.ToString();
                    Console.Error.WriteLine(detail[..Math.Min(detail.Length, 7600)]);
                    return 1;
                }
            case "candidate-commit":
                var allocated = VirtualAlloc(IntPtr.Zero, (nuint)CommitRequest, 0x3000, 4);
                var native = Marshal.GetLastPInvokeError();
                if (allocated != IntPtr.Zero)
                    Check(VirtualFree(allocated, 0, 0x8000), "Release synthetic allocation");
                await FrameProtocol.WriteAsync(output, allocated == IntPtr.Zero ? native : 0, CancellationToken.None);
                return 0;
            case "candidate-exit":
                Environment.Exit(ForcedExit);
                return 1;
            case "candidate-malformed":
                var bytes = new byte[5];
                BinaryPrimitives.WriteInt32LittleEndian(bytes, request switch
                {
                    "invalid length" => 0,
                    "invalid JSON" => 1,
                    "truncated body" => 3,
                    _ => throw new InvalidDataException("Unexpected malformed frame fixture.")
                });
                bytes[4] = (byte)'{';
                await output.WriteAsync(bytes);
                await output.FlushAsync();
                return 0;
            case "candidate-access":
                await FrameProtocol.WriteAsync(output, JsonSerializer.Deserialize<string[]>(request)!.Select(ReadSyntheticAccess).ToArray(),
                    CancellationToken.None);
                return 0;
            default:
                return 1;
        }
    }

    private static void CheckWfpEventAccess()
    {
        var result = FwpmEngineOpen0(IntPtr.Zero, 10, IntPtr.Zero, IntPtr.Zero, out var engine);
        if (result != 0)
            throw new ProbeBlockedException($"The ordinary broker could not open WFP (0x{result:X8}).");
        try
        {
            result = FwpmNetEventCreateEnumHandle0(engine, IntPtr.Zero, out var enumeration);
            if (result != 0)
                throw new ProbeBlockedException($"The ordinary broker could not create a read-only WFP event enumeration (0x{result:X8}).");
            var destroy = FwpmNetEventDestroyEnumHandle0(engine, enumeration);
            Require(destroy == 0, $"WFP event-enumeration cleanup failed (0x{destroy:X8}).");
            Console.WriteLine("Read-only WFP enumeration opened. No system events or policy settings were read or changed.");
        }
        finally
        {
            var close = FwpmEngineClose0(engine);
            Require(close == 0, $"WFP engine cleanup failed (0x{close:X8}).");
        }
    }

    [DllImport("fwpuclnt.dll", ExactSpelling = true)]
    private static extern uint FwpmEngineOpen0(IntPtr server, uint authenticationService, IntPtr authentication,
        IntPtr session, out IntPtr engine);

    [DllImport("fwpuclnt.dll", ExactSpelling = true)]
    private static extern uint FwpmEngineClose0(IntPtr engine);

    [DllImport("fwpuclnt.dll", ExactSpelling = true)]
    private static extern uint FwpmNetEventCreateEnumHandle0(IntPtr engine, IntPtr template, out IntPtr enumeration);

    [DllImport("fwpuclnt.dll", ExactSpelling = true)]
    private static extern uint FwpmNetEventDestroyEnumHandle0(IntPtr engine, IntPtr enumeration);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAlloc(IntPtr address, nuint size, uint allocationType, uint protection);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFree(IntPtr address, nuint size, uint freeType);
}
