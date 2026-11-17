using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using WolvenKit.Application;
using static WolvenKit.Sandbox.Windows.WindowsArchiveStaging;

[SupportedOSPlatform("windows")]
internal static partial class W3Probe
{
    private static async Task<int> RunW5Async(string image, DirectoryInfo root, SecurityIdentifier identity,
        IntPtr sid, string? selection)
    {
        var smoke = await RunPhaseAsync("W5 native ABI and known answer", async token =>
        {
            var reply = await ExchangeArchiveProbeAsync<W5Request, W5CodecResult>(image, sid, "w5-codec", "W5",
                new(null, null), token);
            Require(reply is
                {
                    CompressedBytes: 6, DecodedBytes: 4096, Sha256: W5CodecSmoke.ExpectedSha256,
                    InvalidInputsRejected: true, LiveAllocationBytes: 0
                }, "The W5 worker did not report the expected native smoke result.");
            Console.WriteLine($"W5_CODEC: {JsonSerializer.Serialize(reply)}");
        });
        if (smoke != 0 || string.IsNullOrWhiteSpace(selection))
        {
            Console.WriteLine($"BLOCKED: W5 real resource and CR2W phase: {(smoke == 0 ? "No local reference archive was selected." : "Native smoke did not pass.")}");
            return Combine([smoke, 2]);
        }

        string path;
        try { path = ValidateW4SourcePath(selection); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            Console.WriteLine("BLOCKED: W5 real resource and CR2W phase: The selected local archive was not found.");
            return 2;
        }

        var input = root.CreateSubdirectory("input");
        Grant(input, identity, FileSystemRights.Traverse, InheritanceFlags.None);
        var canary = Path.Combine(root.FullName, "private-canary.txt");
        File.WriteAllText(canary, "w5-private");
        var staged = Path.Combine(input.FullName, "selected.archive");
        await using var source = OpenW4Source(path);
        var before = ReadW4FileStamp(source, path);
        string? sha256 = null;
        var resource = await RunPhaseAsync("W5 real resource and CR2W", async token =>
        {
            if (before.Bytes != 307_200)
                throw new ProbeBlockedException("The selected file size differs from the W4 reference.");
            sha256 = await StageW4ArchiveAsync(source, staged, identity, token);
            Console.WriteLine($"W5_INPUT: {JsonSerializer.Serialize(new { Archive = Path.GetFileName(path), before.Bytes, Sha256 = sha256 })}");
            if (sha256 != W5ArchiveSmoke.ArchiveSha256)
                throw new ProbeBlockedException("The selected archive SHA-256 differs from the W4 reference.");

            var reply = await ExchangeArchiveProbeAsync<W5Request, W5ArchiveReply>(image, sid, "w5-resource", "W5",
                new(staged, canary), token);
            Require(reply.WriteDenied && reply.PrivateReadDenied, "The staged archive write or private canary read was allowed.");
            W5ArchiveSmoke.Validate(reply.Resource);
            Console.WriteLine($"W5_RESOURCE: {JsonSerializer.Serialize(reply.Resource)}");
        });
        if (sha256 is null)
            return resource;

        var unchanged = await RunPhaseAsync("W5 source identity, bytes, last write and DACL unchanged", async token =>
        {
            await using var reopened = OpenW4Source(ValidateW4SourcePath(path));
            Require(before == ReadW4FileStamp(source, path) && before == ReadW4FileStamp(reopened, path),
                "The selected source identity, size, last write or DACL changed.");
            source.Position = 0;
            Require(sha256 == Convert.ToHexString(await SHA256.HashDataAsync(source, token)),
                "The selected source SHA-256 changed.");
        });
        return Combine([resource, unchanged]);
    }

    private static async Task<int> RunW5ChildAsync(Stream input, Stream output, string mode)
    {
        var request = await FrameProtocol.ReadAsync<W5Request>(input, CancellationToken.None)
            ?? throw new InvalidDataException("Missing W5 diagnostic request.");
        if (mode == "w5-codec" && request is { Archive: null, Canary: null })
        {
            await FrameProtocol.WriteAsync(output, W5CodecSmoke.Run(), CancellationToken.None);
            return 0;
        }
        if (mode != "w5-resource" || request is not { Archive: { } archive, Canary: { } canary })
            throw new InvalidDataException("Unexpected W5 diagnostic request.");

        var writeDenied = Denied(() => { using var file = File.Open(archive, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); });
        var privateReadDenied = Denied(() => { using var file = File.OpenRead(canary); });
        var resource = W5ArchiveSmoke.Read(archive);
        await FrameProtocol.WriteAsync(output, new W5ArchiveReply(resource, writeDenied, privateReadDenied),
            CancellationToken.None);
        return 0;
    }

    private sealed record W5Request(string? Archive, string? Canary);
    private sealed record W5ArchiveReply(W5ResourceResult Resource, bool WriteDenied, bool PrivateReadDenied);
}
