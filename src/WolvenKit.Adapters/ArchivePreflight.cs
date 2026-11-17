using System.Buffers;
using WolvenKit.Core.Compression;
using WolvenKit.RED4.Archive;

namespace WolvenKit.Adapters;

/// <summary>Validates the RED4 tables independently of the cost or validity of any resource payload.</summary>
public static class ArchivePreflight
{
    public const int MaxResourceBytes = 64 * 1024 * 1024;
    // The Worker has a separate, enforced 2 GiB resident limit. Reserve a bounded share for
    // tables and conservatively account for object headers, dictionary entries, and projection.
    private const int TableMemoryBudget = 192 * 1024 * 1024;
    private const int IndexBudget = 256 * 1024 * 1024;
    private const int FooterBudget = 1024 * 1024;
    private const int StoredBufferSize = 64 * 1024;
    private const uint CodecInputLimit = 32 * 1024 * 1024;
    private const uint CodecOutputLimit = 256 * 1024 * 1024;
    private const uint Kark = 0x4B52414B;

    public static void Validate(string path)
    {
        using var source = File.OpenRead(path);
        using var reader = new BinaryReader(source);
        var (header, _) = ReadHeader(reader);
        ReadIndex(reader, header, null);
    }

    internal static Archive Open(string path, FileStream source)
    {
        using var reader = new BinaryReader(source, System.Text.Encoding.UTF8, leaveOpen: true);
        var (header, footerSize) = ReadHeader(reader);
        var archive = new Archive(path) { Header = header };
        try
        {
            ReadIndex(reader, header, archive);
            if (footerSize != 0)
            {
                // Upstream LXRS v1 footer. Read only the declared, validated footer bytes.
                source.Position = Header.EXTENDED_SIZE;
                var bytes = reader.ReadBytes(checked((int)footerSize));
                if (bytes.Length != footerSize) throw new EndOfStreamException();
                using var view = new BinaryReader(new MemoryStream(bytes, writable: false));
                var footer = new LxrsFooter([]);
                footer.Read(view);
                foreach (var name in footer.FileInfos) WolvenKit.RED4.Types.Pools.ResourcePathPool.AddOrGetHash(name);
            }
            return archive;
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    private static (Header Header, uint FooterSize) ReadHeader(BinaryReader reader)
    {
        var source = reader.BaseStream;
        if (source.Length < Header.EXTENDED_SIZE || reader.ReadUInt32() != Header.MAGIC)
            throw new InvalidDataException("This file is not a Cyberpunk 2077 archive.");
        if (reader.ReadUInt32() != 12) throw new InvalidDataException("This archive version is not supported.");
        var header = new Header
        {
            IndexPosition = reader.ReadUInt64(),
            IndexSize = reader.ReadUInt32(),
            DebugPosition = reader.ReadUInt64(),
            DebugSize = reader.ReadUInt32(),
            Filesize = reader.ReadUInt64()
        };
        if (header.IndexPosition < Header.EXTENDED_SIZE || header.IndexSize is < 28 or > IndexBudget)
            throw new InvalidDataException("The archive index size or position is invalid.");
        CheckRange(header.IndexPosition, header.IndexSize, (ulong)source.Length);
        var footerSize = reader.ReadUInt32();
        if (footerSize == 0) return (header, 0);
        if (footerSize is < 20 or > FooterBudget || Header.EXTENDED_SIZE + (ulong)footerSize > header.IndexPosition)
            throw new InvalidDataException("The archive dictionary size is invalid.");
        CheckRange(Header.EXTENDED_SIZE, footerSize, (ulong)source.Length);
        source.Position = Header.EXTENDED_SIZE;
        if (reader.ReadUInt32() != LxrsFooter.s_magic || reader.ReadUInt32() != 1)
            throw new InvalidDataException("This archive dictionary is not supported.");
        var size = reader.ReadUInt32();
        var packed = reader.ReadUInt32();
        var count = reader.ReadUInt32();
        if (size > FooterBudget || packed > footerSize - 20 || count > size || size < packed)
            throw new InvalidDataException("The archive dictionary exceeds the reader's limits.");
        return (header, footerSize);
    }

    // RED4 v12 table order and first-hash-wins from pinned ArchiveReader.ReadIndex.
    private static void ReadIndex(BinaryReader reader, Header header, Archive? archive)
    {
        var source = reader.BaseStream;
        var length = (ulong)source.Length;
        source.Position = checked((long)header.IndexPosition);
        var tableOffset = reader.ReadUInt32();
        var tableSize = reader.ReadUInt32();
        var crc = reader.ReadUInt64();
        var entries = reader.ReadUInt32();
        var segments = reader.ReadUInt32();
        var dependencies = reader.ReadUInt32();
        if (28UL + entries * 56UL + segments * 16UL + dependencies * 8UL > header.IndexSize)
            throw new InvalidDataException("The archive index is truncated or damaged.");
        if (entries * 384UL + segments * 24UL + dependencies * 16UL > TableMemoryBudget)
            throw new InvalidDataException("The archive tables exceed the Worker metadata budget.");

        var index = archive?.Index;
        if (index is not null)
        {
            index.FileTableOffset = tableOffset;
            index.FileTableSize = tableSize;
            index.Crc = crc;
            index.FileEntryCount = entries;
            index.FileSegmentCount = segments;
            index.ResourceDependencyCount = dependencies;
            index.FileEntries.EnsureCapacity((int)entries);
            index.FileSegments.EnsureCapacity((int)segments);
            index.Dependencies.EnsureCapacity((int)dependencies);
        }

        ulong referencedSegments = 0;
        Span<byte> digest = stackalloc byte[20];
        for (var i = 0U; i < entries; i++)
        {
            var hash = reader.ReadUInt64();
            var time = reader.ReadInt64();
            var flags = reader.ReadUInt32();
            var start = reader.ReadUInt32();
            var end = reader.ReadUInt32();
            var depStart = reader.ReadUInt32();
            var depEnd = reader.ReadUInt32();
            source.ReadExactly(digest);
            if (start >= end || end > segments || depStart > depEnd || depEnd > dependencies)
                throw new InvalidDataException("The resource segment range is invalid.");
            referencedSegments += end - start;
            if (referencedSegments > IndexBudget / 16)
                throw new InvalidDataException("Overlapping resource ranges exceed the index traversal budget.");
            if (index is null || index.FileEntries.ContainsKey(hash)) continue;
            var entry = new FileEntry(hash, DateTime.FromFileTime(time), flags, start, end, depStart, depEnd, digest.ToArray())
                { Archive = archive! };
            index.FileEntries.Add(hash, entry);
            archive!.Files.Add(hash, entry);
        }

        for (var i = 0U; i < segments; i++)
        {
            var offset = reader.ReadUInt64();
            var packed = reader.ReadUInt32();
            var raw = reader.ReadUInt32();
            CheckRange(offset, packed, length);
            if (packed == 0 || raw == 0) throw new InvalidDataException("An archive segment has an empty range.");
            index?.FileSegments.Add(new(offset, packed, raw));
        }
        for (var i = 0U; i < dependencies; i++)
        {
            var hash = reader.ReadUInt64();
            index?.Dependencies.Add(new(hash));
        }
    }

    /// <summary>Streams stored data; admits compressed allocations only within the existing native guard.</summary>
    public static void CopySegment(Stream source, Stream output, ulong offset, uint packed, uint raw, bool decompress,
        CancellationToken token = default)
    {
        CheckRange(offset, packed, (ulong)source.Length);
        if (packed == 0 || raw == 0) throw new InvalidDataException("An archive segment has an empty range.");
        source.Position = checked((long)offset);
        if (!decompress || packed == raw)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(StoredBufferSize);
            try
            {
                for (var remaining = packed; remaining > 0;)
                {
                    token.ThrowIfCancellationRequested();
                    var count = (int)Math.Min(remaining, StoredBufferSize);
                    source.ReadExactly(buffer.AsSpan(0, count));
                    output.Write(buffer, 0, count);
                    remaining -= (uint)count;
                }
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
            return;
        }

        token.ThrowIfCancellationRequested();
        if (packed <= 8 || packed - 8 > CodecInputLimit || raw > CodecOutputLimit)
            throw new InvalidDataException("The compressed segment exceeds the guarded codec budget.");
        using var reader = new BinaryReader(source, System.Text.Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != Kark || reader.ReadUInt32() != raw)
            throw new InvalidDataException("The compressed segment header is damaged.");
        var input = new byte[packed - 8];
        source.ReadExactly(input);
        var decoded = new byte[raw];
        if (Oodle.Decompress(input, decoded) != raw)
            throw new InvalidDataException("The compressed segment did not decode to the indexed length.");
        token.ThrowIfCancellationRequested();
        output.Write(decoded);
    }

    internal static void CheckRange(ulong offset, ulong size, ulong length)
    {
        if (offset > length || size > length - offset)
            throw new InvalidDataException("The data extends beyond the end of the file.");
    }
}
