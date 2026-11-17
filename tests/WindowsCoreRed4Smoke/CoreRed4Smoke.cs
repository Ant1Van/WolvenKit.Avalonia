using System.Security.Cryptography;
using WolvenKit.Common.Services;
using WolvenKit.RED4.Types.Exceptions;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;
using static WolvenKit.RED4.Types.Enums;

namespace WolvenKit.WindowsValidation;

internal static class CoreRed4Smoke
{
    private const ulong DepotHash = 7339834297750940952;
    private const string DepotPath = @"base\synthetic\windows_smoke.areas";
    private const string ArchiveHash = "BC7B2632BF4CE14C643025A83C74FA98DEC40C2EDF7869A5759C0AB70AD57166";
    private const string ResourceHash = "5160A78611B832BA5EC03B6FDDFAAF14023778F180CBB8D38B081B29D6942EBE";

    internal static readonly string[] FixtureNames = ["windows-smoke.archive", "windows-smoke.cr2w"];

    internal static byte[] ReadFixture(string directory, string name, bool damaged = false)
    {
        using var stream = File.OpenRead(Path.Combine(directory, name));
        return ReadFixture(stream, name, damaged);
    }

    internal static byte[] ReadFixture(Stream stream, string name, bool damaged = false)
    {
        var (length, expected) = (name, damaged) switch
        {
            ("windows-smoke.archive", false) => (696, ArchiveHash),
            ("windows-smoke.cr2w", false) => (424, ResourceHash),
            ("windows-smoke.archive", true) => (696, "3C19B3E66D104A399D6AAC5B15DCECD5DD8DE90038C586B5BEAD3F945523603E"),
            ("windows-smoke.cr2w", true) => (424, "7244C5CD7570D66801AEE97C97A174A22EFFA67BC4EE395D818A5D939B9B858F"),
            _ => throw new InvalidDataException("Unknown smoke fixture.")
        };
        if (stream.Length != length)
            throw new InvalidDataException("Unexpected smoke fixture size.");
        var bytes = new byte[length];
        stream.ReadExactly(bytes);
        VerifyHash(bytes, expected, name);
        return bytes;
    }

    internal static string Read(string? directory = null)
    {
        directory ??= AppContext.BaseDirectory;
        var archivePath = Path.Combine(directory, "windows-smoke.archive");
        var expectedBytes = ReadFixture(directory, "windows-smoke.cr2w");
        ReadFixture(directory, "windows-smoke.archive");

        var status = new ArchiveReader().ReadArchive(archivePath, new FixtureHashService(), out var archive);
        using (archive)
        {
            if (status != EFileReadErrorCodes.NoError || archive.Files.Count != 1 ||
                !archive.Files.TryGetValue(DepotHash, out var entry) || archive.Index.FileSegments.Count != 1)
                throw new InvalidDataException($"Archive index did not contain the expected entry ({status}).");

            var segment = archive.Index.FileSegments[0];
            if (segment.Size != expectedBytes.Length || segment.ZSize != segment.Size)
                throw new InvalidDataException("The expected segment must be uncompressed.");

            using var extracted = new MemoryStream();
            entry.Extract(extracted);
            if (!extracted.ToArray().AsSpan().SequenceEqual(expectedBytes))
                throw new InvalidDataException("Extracted bytes differ from the expected resource.");
            extracted.Position = 0;

            using var reader = new CR2WReader(extracted);
            var readStatus = reader.ReadFile(out var file);
            using (file)
            {
                if (readStatus != EFileReadErrorCodes.NoError || file?.RootChunk is not gameAreaResource area)
                    throw new InvalidDataException($"CR2W read did not return gameAreaResource ({readStatus}).");
                CheckFields(area);
            }
        }

        return $"Archive SHA-256 {ArchiveHash}; resource SHA-256 {ResourceHash}; depot hash {DepotHash}; " +
            "gameAreaResource cookingPlatform=PLATFORM_PC, cookedData.count=1, radius=12.5.";
    }

    internal static string ReadDamaged(string directory)
    {
        ReadFixture(directory, "windows-smoke.archive", damaged: true);
        var bytes = ReadFixture(directory, "windows-smoke.cr2w", damaged: true);
        var rejected = false;
        WolvenKit.RED4.Archive.Archive? archive = null;
        try
        {
            new ArchiveReader().ReadArchive(Path.Combine(directory, "windows-smoke.archive"), new FixtureHashService(), out archive);
        }
        catch (InvalidParsingException error) when (error.Message == "not an ArchiveHeader")
        {
            rejected = true;
        }
        finally { archive?.Dispose(); }
        if (!rejected)
            throw new InvalidDataException("ArchiveReader accepted the damaged archive header.");

        using var reader = new CR2WReader(new MemoryStream(bytes));
        var result = reader.ReadFile(out var file);
        using (file)
        {
            if (result != EFileReadErrorCodes.NoCr2w || file is not null)
                throw new InvalidDataException($"CR2WReader did not reject the damaged header ({result}).");
        }
        return "ArchiveReader and CR2WReader rejected the fixed invalid headers.";
    }

    private static void VerifyHash(byte[] bytes, string expected, string label)
    {
        if (Convert.ToHexString(SHA256.HashData(bytes)) != expected)
            throw new InvalidDataException($"{label} SHA-256 does not match the fixed fixture.");
    }

    private static void CheckFields(gameAreaResource area)
    {
        if (area.CookingPlatform != ECookingPlatform.PLATFORM_PC || area.CookedData.Count != 1 ||
            (float)area.CookedData[0].Radius != 12.5f)
            throw new InvalidDataException("Unexpected cooking platform, cooked area count or radius.");
    }

    internal static void VerifyNegativeControls()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "windows-smoke.archive"));
        bytes[^1] ^= 1;
        ExpectRejection(() => VerifyHash(bytes, ArchiveHash, "Archive"));
        var wrong = new gameAreaResource { CookingPlatform = ECookingPlatform.PLATFORM_PC };
        wrong.CookedData.Add(new gameCookedAreaData { Radius = 15f });
        ExpectRejection(() => CheckFields(wrong));
        Console.WriteLine("PASS: corrupt fixture and wrong field value were rejected.");
    }

    private static void ExpectRejection(Action probe)
    {
        try { probe(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("A negative control unexpectedly passed.");
    }

    private sealed class FixtureHashService : IHashService
    {
        public Task Loaded => Task.CompletedTask;
        public void Load() { }
        public bool Contains(ulong key, bool checkUserHashes = true) => key == DepotHash;
        public string? Get(ulong key) => key == DepotHash ? DepotPath : null;
        public IEnumerable<ulong> GetAllHashes() => [DepotHash];
        public IEnumerable<ulong> GetMissingHashes() => [];
        public string? GetGuessedExtension(ulong key) => key == DepotHash ? ".areas" : null;
    }
}
