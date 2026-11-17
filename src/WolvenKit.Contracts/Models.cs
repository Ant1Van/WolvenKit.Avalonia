namespace WolvenKit.Contracts;

public sealed record ResourceEntry(ulong Hash, string Name, long Size, string Extension, bool TypeUnresolved = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Name.Split('\\', '/').Last();
    [System.Text.Json.Serialization.JsonIgnore]
    public string SizeLabel => Size < 1024 ? $"{Size} B" : Size < 1024 * 1024 ? $"{Size / 1024d:0.0} KiB" : $"{Size / (1024d * 1024):0.0} MiB";
}
public sealed record ArchiveListing(string Name, IReadOnlyList<ResourceEntry> Entries);
public sealed record PropertyNode(string Name, string Type, string Value, IReadOnlyList<PropertyNode> Children,
    string Path = "", PropertyKind Kind = PropertyKind.Scalar, PropertyMetadata? Metadata = null, string NodeId = "", int ChildCount = 0);
public sealed record ResourceDocument(string Name, string RootType, IReadOnlyList<PropertyNode> Properties, IReadOnlyList<string> Diagnostics, int BufferCount, int ImportCount, Cr2wMetadata? Metadata = null);
public enum WorkerOperation { OpenArchive, ReadResource, QueryArchive, OpenDocument, DocumentChildren, CloseDocument, SearchDocument, ReadDependencies, IndexDependencies, HashDependencyOperand, DigestSegment, ReadCatalogProjection, ReadRelationshipBatch }
public sealed record WorkerRequest(WorkerOperation Operation, ulong Hash = 0, ArchiveQuery? Query = null,
    Guid DocumentId = default, string NodeId = "root", int Offset = 0, int Limit = 100, string? PropertyQuery = null, string? DependencyOperand = null, bool DecompressSegment = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool Profile = false);
public sealed record WorkerResponse(bool Success, string? Error = null, ArchiveListing? Archive = null, ResourceDocument? Document = null, ArchivePage? Page = null,
    OpenedDocument? Opened = null, DocumentPage? Children = null, bool OperationRejected = false, PropertySearchResult? PropertySearch = null,
    DependencyImports? Imports = null, DependencyIndex? DependencyIndex = null, ulong? DependencyHash = null, SegmentDigest? Digest = null, ArchiveProjectionPage? Projection = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ReaderTimings? Timings = null, RelationshipBatch? Relationships = null);
public sealed record ReaderTimings(double ArchiveMs, double DictionariesMs, double ExtractMs, double DecodeMs, double RootPageMs, double TotalMs);
public sealed record SegmentDigest(long Length, string Sha256);
public interface IArchiveService : IAsyncDisposable
{
    Task<ArchiveListing> OpenAsync(string path, CancellationToken cancellationToken);
    Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken cancellationToken);
}
