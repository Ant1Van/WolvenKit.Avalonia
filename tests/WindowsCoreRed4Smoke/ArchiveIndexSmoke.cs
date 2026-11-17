using System.Globalization;
using WolvenKit.Adapters;
using WolvenKit.Common.Services;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Archive.IO;

namespace WolvenKit.WindowsValidation;

internal sealed record ArchiveIndexSample(string DepotHash, string IndexSha1);

internal sealed record ArchiveIndexSummary(uint Version, uint DeclaredEntries, int UniqueEntries, int Segments,
    ArchiveIndexSample[] Samples);

internal static class ArchiveIndexSmoke
{
    internal const int SampleLimit = 8;

    internal static ArchiveIndexSummary Read(string path)
    {
        ArchivePreflight.Validate(path);
        using (var file = File.OpenRead(path))
        using (var header = new BinaryReader(file))
        {
            file.Position = Header.SIZE;
            if (header.ReadUInt32() != 0)
                throw new InvalidDataException("Select a stock game archive without a custom dictionary.");
        }

        Archive? archive = null;
        try
        {
            var status = new ArchiveReader().ReadArchive(path, new ProbeHashService(), out archive);
            if (status != EFileReadErrorCodes.NoError || archive.Index.FileEntries.Count == 0)
                throw new InvalidDataException($"ArchiveReader did not return a populated index ({status}).");

            var index = archive.Index;
            var samples = index.FileEntries.Values.OrderBy(entry => entry.Key).Take(SampleLimit)
                .Select(entry => new ArchiveIndexSample(entry.Key.ToString(CultureInfo.InvariantCulture),
                    Convert.ToHexString(entry.SHA1Hash))).ToArray();
            return new(archive.Header.Version, index.FileEntryCount, index.FileEntries.Count,
                index.FileSegments.Count, samples);
        }
        finally { archive?.Dispose(); }
    }

    internal sealed class ProbeHashService(bool inspectResources = false) : IHashService
    {
        public Task Loaded => Task.CompletedTask;
        public void Load() { }
        public bool Contains(ulong key, bool checkUserHashes = true) => false;
        public string? Get(ulong key) => null;
        public IEnumerable<ulong> GetAllHashes() => [];
        public IEnumerable<ulong> GetMissingHashes() => [];

        // A non-null extension suppresses ArchiveReader's resource inspection.
        public string? GetGuessedExtension(ulong key) => inspectResources ? null : ".bin";
    }
}
