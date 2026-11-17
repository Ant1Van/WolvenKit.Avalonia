namespace WolvenKit.Contracts;

public sealed record DependencyRow(ulong Source, IReadOnlyList<ulong> Targets);
public sealed record DependencyIndex(int Version, IReadOnlyList<DependencyRow> Rows, int Scanned, int Total,
    string? Limitation = null)
{
    public const int CurrentVersion = 1;
    public const int MaxScanned = 256;
    public const int MaxEdges = 16_384;
}

public sealed record DependencyImports(IReadOnlyList<ImportMetadata> Entries, bool Partial);

public sealed record RelationshipBatchRow(ulong Hash, IReadOnlyList<ulong> Targets, bool Incomplete);
public sealed record RelationshipBatch(int Offset, int NextOffset, int Total, IReadOnlyList<RelationshipBatchRow> Rows, bool RestartRequired = false);
