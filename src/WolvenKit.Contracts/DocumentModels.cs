namespace WolvenKit.Contracts;

public enum PropertyKind { Scalar, Enum, Object, Array, Handle, Reference, Null, Limit, Error }
public sealed record PropertyMetadata(string RedType, string DeclaringType, int Ordinal, bool IsDynamic, string? ReaderPath,
    ulong? ReferenceHash = null, string? ReferencePath = null, bool CanEdit = false);
public sealed record BufferMetadata(uint Index, uint Flags, uint MemorySize, uint DiskSize, uint Offset);
public sealed record ImportMetadata(ulong Hash, string Path);
public sealed record Cr2wMetadata(uint Version, uint BuildVersion, IReadOnlyList<string> ClassHierarchy,
    IReadOnlyList<BufferMetadata> Buffers, IReadOnlyList<ImportMetadata> Imports, int VerifiedNavigationPaths,
    int UnsetReferenceCount = 0, int HeaderImportCount = 0, bool ImportsPartial = false);

/// <summary>Extracted from ChunkViewModel.XPath, SHA c6065b22f70cb0a53913f5440d112ab1b7dd00a4, lines 1088–1108.
/// Parent access becomes explicit arguments; original branch order/formatting retained.
/// Display path only; RED4 reader paths use ':' array indices separately.</summary>
public static class PropertyPath
{
    public static string Append(string? parentPath, string name, bool isInArray)
    {
        if (parentPath is null) return "root";
        if (isInArray) return $"{parentPath}[{name}]";
        if (name != "") return $"{parentPath}.{name}";
        return parentPath;
    }
}

public enum PropertySearchState { Completed, Partial, Canceled, Error }
public sealed record PropertySearchResult(PropertySearchState State, IReadOnlyList<PropertyNode> Hits, string? Detail = null);

public sealed record DocumentPage(IReadOnlyList<PropertyNode> Nodes, int Total, int Offset, int? NextOffset);
public sealed record OpenedDocument(Guid Id, ResourceDocument Summary, DocumentPage Root);
public interface ILazyArchiveDocuments
{
    Task<OpenedDocument> OpenDocumentAsync(string path, ulong hash, CancellationToken token);
    Task<DocumentPage> GetDocumentPageAsync(string path, Guid id, string node, int offset, int limit, CancellationToken token);
    Task CloseDocumentAsync(string path, Guid id, CancellationToken token);
}
