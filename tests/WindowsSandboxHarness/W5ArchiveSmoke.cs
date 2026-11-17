using System.Globalization;
using System.Security.Cryptography;
using WolvenKit.Adapters;
using WolvenKit.Codec;
using WolvenKit.Core.Compression;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;

internal static class W5ArchiveSmoke
{
    internal const string ArchiveSha256 = "F92A1433E1D6EFBA79D70E9C04182A157B37618EB3080D46B5D5D97A2609BC3A";
    private const string ResourceSha256 = "0F25D5A37B7BD3869450B5467E7319457773589A1B64910882F2872184D2DE99";
    private const string ResourceIndexSha1 = "8D4B809E2429B51B6B8E89B24D1C012CF2744BE7";
    private const ulong DepotHash = 3455029899320304452;
    private const int SegmentIndex = 166;
    private const int PackedBytes = 190;
    private const int DecodedBytes = 317;
    private const int KarkHeaderBytes = 8;
    private const byte KrakenType = 6;

    internal static void Validate(W5ResourceResult? resource)
    {
        if (resource is not
            {
                DepotHash: "3455029899320304452", SegmentIndex: SegmentIndex, PackedBytes: PackedBytes,
                PayloadBytes: PackedBytes - KarkHeaderBytes, DecodedBytes: DecodedBytes, KrakenType: KrakenType,
                Sha256: ResourceSha256, RootType: nameof(gameAreaResource), CookingPlatform: "PLATFORM_Mac",
                CookedDataCount: 0, IndexSha1: ResourceIndexSha1
            })
            throw new InvalidDataException("The W5 IPC result differs from the reference resource.");
    }

    internal static W5ResourceResult Read(string path)
    {
        using var source = File.OpenRead(path);
        if (source.Length != 307_200 || Convert.ToHexString(SHA256.HashData(source)) != ArchiveSha256)
            throw new InvalidDataException("The archive bytes differ from the W4 reference.");

        ArchivePreflight.Validate(path);
        NativeCodecBackendFactory.CreateCurrent().EnsureInstalled();
        var status = new ArchiveReader().ReadArchive(path,
            new WolvenKit.WindowsValidation.ArchiveIndexSmoke.ProbeHashService(inspectResources: true), out var archive);
        using var ownedArchive = archive;
        if (status != EFileReadErrorCodes.NoError)
            throw new InvalidDataException($"ArchiveReader rejected the reference archive ({status}).");
        if (!archive.Index.FileEntries.TryGetValue(DepotHash, out var entry) ||
            entry.SegmentsStart != SegmentIndex || entry.SegmentsEnd != SegmentIndex + 1)
            throw new InvalidDataException("The expected single-segment resource was not found.");

        var segment = archive.Index.FileSegments[SegmentIndex];
        if (segment.Offset != 378 || segment.ZSize != PackedBytes || segment.Size != DecodedBytes)
            throw new InvalidDataException("The resource segment differs from the W4 reference.");
        using (var view = archive.GetViewStream(segment.Offset, segment.ZSize))
        using (var header = new BinaryReader(view))
        {
            if (header.ReadUInt32() != Oodle.KARK || header.ReadUInt32() != DecodedBytes ||
                header.ReadByte() != 0x8C || header.ReadByte() != KrakenType)
                throw new InvalidDataException("The target segment is missing its expected compressed Kraken header.");
        }

        using var decoded = new MemoryStream(DecodedBytes);
        archive.CopyFileToStream(decoded, DepotHash, decompressBuffers: false);
        var bytes = decoded.GetBuffer().AsSpan(0, checked((int)decoded.Length));
        var sha256 = Convert.ToHexString(SHA256.HashData(bytes));
        if (bytes.Length != DecodedBytes || sha256 != ResourceSha256 ||
            !SHA1.HashData(bytes).AsSpan().SequenceEqual(entry.SHA1Hash))
            throw new InvalidDataException($"The decoded resource does not match the macOS reference ({bytes.Length} bytes, SHA-256 {sha256}).");

        decoded.Position = 0;
        using var reader = new CR2WReader(decoded);
        status = reader.ReadFile(out var file, parseBuffer: true);
        using var ownedFile = file;
        if (status != EFileReadErrorCodes.NoError || file?.RootChunk is not gameAreaResource root ||
            root.CookingPlatform.ToString() != "PLATFORM_Mac" || root.CookedData.Count != 0)
            throw new InvalidDataException($"The CR2W resource does not match the macOS reference ({status}).");

        return new(DepotHash.ToString(CultureInfo.InvariantCulture), SegmentIndex, PackedBytes,
            PackedBytes - KarkHeaderBytes, DecodedBytes, KrakenType, sha256, Convert.ToHexString(entry.SHA1Hash),
            root.GetType().Name, root.CookingPlatform.ToString(), root.CookedData.Count);
    }
}

internal sealed record W5ResourceResult(string DepotHash, int SegmentIndex, int PackedBytes, int PayloadBytes,
    int DecodedBytes, byte KrakenType, string Sha256, string IndexSha1, string RootType,
    string CookingPlatform, int CookedDataCount);
