namespace WolvenKit.Contracts;

public sealed record ResourceEntry(ulong Hash, string Name, long Size, string Extension)
{
    public string DisplayName => Name.Split('\\', '/').Last();
    public string SizeLabel => Size < 1024 ? $"{Size} B" : Size < 1024 * 1024 ? $"{Size / 1024d:0.0} KiB" : $"{Size / (1024d * 1024):0.0} MiB";
}
public sealed record ArchiveListing(string Name, IReadOnlyList<ResourceEntry> Entries);
public sealed record PropertyNode(string Name, string Type, string Value, IReadOnlyList<PropertyNode> Children,
    string Path = "", PropertyKind Kind = PropertyKind.Scalar, PropertyMetadata? Metadata = null, string NodeId = "");
public sealed record ResourceDocument(string Name, string RootType, IReadOnlyList<PropertyNode> Properties, IReadOnlyList<string> Diagnostics, int BufferCount, int ImportCount, Cr2wMetadata? Metadata = null);
public enum WorkerOperation { OpenArchive, ReadResource, QueryArchive }
public sealed record WorkerRequest(WorkerOperation Operation, ulong Hash = 0, ArchiveQuery? Query = null);
public sealed record WorkerResponse(bool Success, string? Error = null, ArchiveListing? Archive = null, ResourceDocument? Document = null, ArchivePage? Page = null);
public interface IArchiveService : IAsyncDisposable
{
    Task<ArchiveListing> OpenAsync(string path, CancellationToken cancellationToken);
    Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken cancellationToken);
}
