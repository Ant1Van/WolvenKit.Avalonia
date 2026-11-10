namespace WolvenKit.Adapters;

/// <summary>Bounds metadata before the original reader may allocate or decode from it.</summary>
public static class ArchivePreflight
{
    public const int MaxEntries = 100_000, MaxResourceBytes = 64 * 1024 * 1024;
    public static void Validate(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new BinaryReader(file);
        if (file.Length < 172 || reader.ReadUInt32() != 0x52414452) throw new InvalidDataException("This file is not a Cyberpunk 2077 archive.");
        if (reader.ReadUInt32() != 12) throw new InvalidDataException("This archive version is not supported.");
        var index = reader.ReadUInt64(); var indexSize = reader.ReadUInt32();
        file.Position = 40; var footerSize = reader.ReadUInt32();
        CheckRange(index, indexSize, (ulong)file.Length);
        if (indexSize < 28 || indexSize > 256 * 1024 * 1024) throw new InvalidDataException("The archive index size is invalid.");
        if (footerSize > 0) ValidateFooter(reader, footerSize);
        file.Position = (long)index + 16;
        var entries = reader.ReadUInt32(); var segments = reader.ReadUInt32(); var dependencies = reader.ReadUInt32();
        if (entries > MaxEntries || segments > 1_000_000 || dependencies > 4_000_000) throw new InvalidDataException("The archive exceeds the reader's limits.");
        var required = 28UL + entries * 56UL + segments * 16UL + dependencies * 8UL;
        if (required > indexSize) throw new InvalidDataException("The archive index is truncated or damaged.");
        for (uint i = 0; i < entries; i++)
        {
            file.Position = (long)index + 28 + i * 56L + 20;
            var start = reader.ReadUInt32(); var end = reader.ReadUInt32(); var depStart = reader.ReadUInt32(); var depEnd = reader.ReadUInt32();
            if (start >= end || end > segments || depStart > depEnd || depEnd > dependencies) throw new InvalidDataException("The resource segment range is invalid.");
        }
        var segmentTable = checked(index + 28 + entries * 56UL);
        for (uint i = 0; i < segments; i++)
        {
            file.Position = checked((long)(segmentTable + i * 16UL));
            var offset = reader.ReadUInt64(); var packed = reader.ReadUInt32(); var raw = reader.ReadUInt32();
            CheckRange(offset, packed, (ulong)file.Length);
            if (packed == 0 || raw == 0 || packed > 32 * 1024 * 1024 || raw > MaxResourceBytes) throw new InvalidDataException("The segment exceeds the size limit.");
            if (packed != raw)
            {
                if (packed < 8) throw new InvalidDataException("The compressed segment header is truncated.");
                file.Position = (long)offset;
                if (reader.ReadUInt32() != 0x4B52414B || reader.ReadUInt32() != raw) throw new InvalidDataException("The compressed segment header is damaged.");
            }
        }
    }
    private static void ValidateFooter(BinaryReader reader, uint length)
    {
        if (length < 20 || length > 1024 * 1024) throw new InvalidDataException("The archive dictionary size is invalid.");
        CheckRange(172, length, (ulong)reader.BaseStream.Length); reader.BaseStream.Position = 172;
        if (reader.ReadUInt32() != 0x4C585253 || reader.ReadUInt32() != 1) throw new InvalidDataException("This archive dictionary is not supported.");
        var size = reader.ReadUInt32(); var packed = reader.ReadUInt32(); var count = reader.ReadUInt32();
        if (size > 1024 * 1024 || packed > length - 20 || count > MaxEntries || size < packed) throw new InvalidDataException("The archive dictionary exceeds the reader's limits.");
    }
    private static void CheckRange(ulong offset, ulong size, ulong length)
    {
        if (offset > length || size > length - offset) throw new InvalidDataException("The data extends beyond the end of the file.");
    }
}
