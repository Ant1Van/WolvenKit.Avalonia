using System.Globalization;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using WolvenKit.Application;
using static WolvenKit.Sandbox.Windows.WindowsArchiveStaging;
using WolvenKit.WindowsValidation;

[SupportedOSPlatform("windows")]
internal static partial class W3Probe
{
    private static async Task<int> RunW4Async(string image, DirectoryInfo root, SecurityIdentifier identity,
        IntPtr sid, string selection)
    {
        string path;
        try { path = ValidateW4SourcePath(selection); }
        catch (FileNotFoundException) { throw new ProbeBlockedException("The selected local archive was not found."); }
        catch (DirectoryNotFoundException) { throw new ProbeBlockedException("The selected local archive directory was not found."); }

        var data = root.CreateSubdirectory("input");
        Grant(data, identity, FileSystemRights.Traverse, InheritanceFlags.None);
        var canary = Path.Combine(root.FullName, "private-canary.txt");
        File.WriteAllText(canary, "w4-private");
        var staged = Path.Combine(data.FullName, "selected.archive");
        await using var source = OpenW4Source(path);
        var before = ReadW4FileStamp(source, path);
        string sha256;
        using (var copyDeadline = new CancellationTokenSource(TimeSpan.FromMinutes(2)))
        {
            try { sha256 = await StageW4ArchiveAsync(source, staged, identity, copyDeadline.Token); }
            catch (OperationCanceledException) when (copyDeadline.IsCancellationRequested)
            {
                throw new ProbeBlockedException("The staging deadline expired.");
            }
        }
        Console.WriteLine($"W4_INPUT: {JsonSerializer.Serialize(new { Archive = Path.GetFileName(path), before.Bytes, Sha256 = sha256 })}");

        var index = await RunPhaseAsync("W4 real archive index, access and IPC", async token =>
        {
            Require(File.ReadAllText(canary) == "w4-private", "The broker could not read its private canary.");
            using (File.Open(staged, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) { }
            var reply = await ExchangeW4Async(image, sid, new(staged, canary), token);
            Require(reply.Summary is not null, $"ArchiveReader did not return an index: {reply.Rejection}");
            ValidateW4Index(reply.Summary!);
            Require(reply.WriteDenied && reply.PrivateReadDenied, "The archive write or private read was not denied.");
            Console.WriteLine($"W4_INDEX: {JsonSerializer.Serialize(reply.Summary)}");
        });
        var unchanged = await RunPhaseAsync("W4 source identity, bytes, last write and DACL unchanged", async token =>
        {
            await using var reopened = OpenW4Source(ValidateW4SourcePath(path));
            Require(before == ReadW4FileStamp(source, path) && before == ReadW4FileStamp(reopened, path),
                "The selected source identity, size, last write or DACL changed.");
            source.Position = 0;
            var after = Convert.ToHexString(await SHA256.HashDataAsync(source, token));
            Require(sha256 == after, "The selected source SHA-256 changed.");
        });
        var missing = await RunPhaseAsync("W4 missing source rejected", _ =>
        {
            try { ValidateW4SourcePath(Path.Combine(root.FullName, "missing.archive")); }
            catch (FileNotFoundException) { return Task.CompletedTask; }
            throw new InvalidDataException("The broker accepted a nonexistent archive.");
        });
        var damaged = await RunPhaseAsync("W4 damaged header rejected", async token =>
        {
            const string name = "windows-smoke.archive";
            var bytes = CoreRed4Smoke.ReadFixture(AppContext.BaseDirectory, name);
            bytes.AsSpan(0, sizeof(uint)).Clear();
            var damagedPath = Path.Combine(data.FullName, "damaged.archive");
            await File.WriteAllBytesAsync(damagedPath, bytes, token);
            GrantW4ArchiveRead(damagedPath, identity);
            var reply = await ExchangeW4Async(image, sid, new(damagedPath, canary), token);
            Require(reply.Summary is null && reply.Rejection == "This file is not a Cyberpunk 2077 archive." &&
                reply.WriteDenied && reply.PrivateReadDenied, "The worker did not reject the damaged header as expected.");
        });
        var timeout = await RunPhaseAsync("W4 timeout and Job cleanup",
            token => CheckTerminationAsync(image, sid, cancel: false, descendant: false, token));
        return Combine([index, unchanged, missing, damaged, timeout]);
    }

    private static Task<W4IndexReply> ExchangeW4Async(string image, IntPtr sid, W4IndexRequest request,
        CancellationToken token) =>
        ExchangeArchiveProbeAsync<W4IndexRequest, W4IndexReply>(image, sid, "w4-index", "W4", request, token);

    private static async Task<TReply> ExchangeArchiveProbeAsync<TRequest, TReply>(string image, IntPtr sid,
        string mode, string milestone, TRequest request, CancellationToken token) where TReply : class
    {
        await using var worker = await StartReadyAsync(image, sid, mode, token);
        Require(worker.Info.Backend == "windows-appcontainer", $"The {milestone} Worker is outside the expected backend.");
        RequireCandidateMembers(worker, $"{mode} ready");
        Console.WriteLine($"{milestone}_WORKER: backend={worker.Info.Backend} pid={worker.Info.HostWorkerProcessId} sid={new SecurityIdentifier(sid).Value}");
        await FrameProtocol.WriteAsync(worker.Input, request, token).WaitAsync(token);
        var reply = await FrameProtocol.ReadAsync<TReply>(worker.Output, token).WaitAsync(token);
        var exit = await worker.Completion.WaitAsync(token);
        Console.WriteLine($"{milestone}_WORKER_EXIT: {exit.ExitCode}");
        Console.Error.Write(await worker.Diagnostics.WaitAsync(token));
        Require(reply is not null && exit.ExitCode == 0, $"The {milestone} Worker failed to return a complete reply.");
        Require(await FrameProtocol.ReadAsync<TReply>(worker.Output, token).WaitAsync(token) is null,
            $"The {milestone} Worker did not close IPC after its reply.");
        if (milestone == "W5")
            Require(worker.ReadJobPids().Length == 0, "The Job retained a process after the W5 Worker exited.");
        await worker.TerminateAsync(token);
        Require(worker.ReadJobPids().Length == 0, $"The Job retained a {milestone} Worker process.");
        return reply!;
    }

    private static async Task<int> RunW4ChildAsync(Stream input, Stream output)
    {
        var request = await FrameProtocol.ReadAsync<W4IndexRequest>(input, CancellationToken.None)
            ?? throw new InvalidDataException("Missing W4 index request.");
        var writeDenied = Denied(() => { using var file = File.Open(request.Archive, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); });
        var privateReadDenied = Denied(() => { using var file = File.OpenRead(request.Canary); });
        ArchiveIndexSummary? summary = null;
        string? rejection = null;
        try { summary = ArchiveIndexSmoke.Read(request.Archive); }
        catch (InvalidDataException error) { rejection = error.Message; }
        await FrameProtocol.WriteAsync(output, new W4IndexReply(summary, rejection, writeDenied, privateReadDenied),
            CancellationToken.None);
        return 0;
    }

    private static void ValidateW4Index(ArchiveIndexSummary index)
    {
        Require(index.Version == 12 && index.UniqueEntries > 0 && index.DeclaredEntries >= index.UniqueEntries &&
            index.Segments > 0 && index.Samples is not null &&
            index.Samples.Length == Math.Min(index.UniqueEntries, ArchiveIndexSmoke.SampleLimit),
            "The W4 index counts or sample length are invalid.");
        ulong? previous = null;
        foreach (var sample in index.Samples!)
        {
            if (sample is null || !ulong.TryParse(sample.DepotHash, NumberStyles.None, CultureInfo.InvariantCulture, out var hash) ||
                hash <= previous || sample.IndexSha1 is not { Length: 40 } || !sample.IndexSha1.All(char.IsAsciiHexDigit))
                throw new InvalidDataException("The W4 index sample has an invalid or unordered entry.");
            previous = hash;
        }
    }

    private sealed record W4IndexRequest(string Archive, string Canary);
    private sealed record W4IndexReply(ArchiveIndexSummary? Summary, string? Rejection, bool WriteDenied, bool PrivateReadDenied);
}
