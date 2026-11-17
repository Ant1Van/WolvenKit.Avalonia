using System.Security.Cryptography;
using WolvenKit.Common.FNV1A;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;
using static WolvenKit.RED4.Types.Enums;

if (args is not [var outputDirectory])
    throw new ArgumentException("Supply the build-time fixture output directory.");

const string depotPath = "base\\synthetic\\windows_smoke.areas";
const float radius = 12.5f;
const uint indexHeaderLength = 16;
const uint indexTablesLength = 12 + 56 + 16;
var root = new gameAreaResource { CookingPlatform = ECookingPlatform.PLATFORM_PC };
root.CookedData.Add(new gameCookedAreaData { Radius = radius });

using var resourceStream = new MemoryStream();
using (var writer = new CR2WWriter(resourceStream, System.Text.Encoding.UTF8, leaveOpen: true))
    writer.WriteFile(new CR2WFile { RootChunk = root });

var resource = resourceStream.ToArray();
resourceStream.Position = 0;
using (var reader = new CR2WReader(resourceStream))
{
    var status = reader.ReadFile(out var file);
    using (file)
    {
        if (status != EFileReadErrorCodes.NoError || file?.RootChunk is not gameAreaResource actual ||
            actual.CookingPlatform != ECookingPlatform.PLATFORM_PC || actual.CookedData.Count != 1 ||
            (float)actual.CookedData[0].Radius != radius)
            throw new InvalidDataException($"Original CR2WWriter round trip failed ({status}).");
    }
}

var resourceSize = checked((uint)resource.Length);
var hash = FNV1A64HashAlgorithm.HashString(depotPath);
using var index = new MemoryStream();
using (var writer = new BinaryWriter(index, System.Text.Encoding.UTF8, leaveOpen: true))
{
    writer.Write(1u); // File entries
    writer.Write(1u); // File segments
    writer.Write(0u); // Dependencies
    writer.Write(hash);
    writer.Write(0L); // Fixed FILETIME
    writer.Write(0u); // Inline buffer count
    writer.Write(0u); // First segment
    writer.Write(1u); // End segment (exclusive)
    writer.Write(0u); // First dependency
    writer.Write(0u); // End dependency (exclusive)
    writer.Write(SHA1.HashData(resource));
    writer.Write((ulong)Header.EXTENDED_SIZE);
    writer.Write(resourceSize);
    writer.Write(resourceSize);
}

var table = index.ToArray();
if (table.Length != indexTablesLength)
    throw new InvalidDataException("Unexpected index table size.");

var indexOffset = (ulong)Header.EXTENDED_SIZE + resourceSize;
var indexLength = indexHeaderLength + indexTablesLength;
Directory.CreateDirectory(outputDirectory);
File.WriteAllBytes(Path.Combine(outputDirectory, "windows-smoke.cr2w"), resource);
using (var output = File.Create(Path.Combine(outputDirectory, "windows-smoke.archive")))
using (var writer = new BinaryWriter(output))
{
    writer.Write(Header.MAGIC);
    writer.Write(12u);
    writer.Write(indexOffset);
    writer.Write(indexLength);
    writer.Write(0UL); // Debug position
    writer.Write(0u); // Debug size
    writer.Write(indexOffset + indexLength);
    writer.Write(new byte[Header.EXTENDED_SIZE - Header.SIZE]); // No custom footer
    writer.Write(resource);
    writer.Write(8u);
    writer.Write(indexTablesLength + 8);
    writer.Write(WolvenKit.Core.CRC.Crc64.Compute(table));
    writer.Write(table);
}

Console.WriteLine($"Original CR2WWriter round trip: {resourceSize} bytes, depot hash {hash}, radius {radius}.");
