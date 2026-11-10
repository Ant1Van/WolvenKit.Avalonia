using WolvenKit.Contracts;
namespace WolvenKit.Application;

public sealed record ArchiveDescriptor(string Id, string Path, string Name, int EntryCount, string Stamp);
public sealed record ResourceKey(string ArchiveId, ulong Hash);
public sealed record WorkspaceResource(ArchiveDescriptor Archive, ResourceEntry Entry, string? KnownRootType)
{
    public override string ToString() => $"{DisplayName} · {Archive.Name}";
    public ResourceKey Key => new(Archive.Id, Entry.Hash);
    public string DisplayName => Entry.DisplayName;
    public string DisplayPath => $"{Archive.Name} · {Entry.Name}";
}
public sealed record WorkspacePage(int MatchCount, int Offset, IReadOnlyList<WorkspaceResource> Entries,
    IReadOnlyList<VirtualDirectory> Directories, int DirectoryCount);
public enum DocumentState { Loading, Ready, Error, Stale, Closed }
public sealed class ReadOnlyDocument(ResourceKey key, string name)
{
    public Guid Id { get; } = Guid.NewGuid();
    public ResourceKey Key { get; } = key;
    public string Name { get; } = name;
    public override string ToString() => Title;
    public string Title => Name.Split('\\', '/').Last();
    public DocumentState State { get; internal set; } = DocumentState.Loading;
    public ResourceDocument? Content { get; internal set; }
    public string? Error { get; internal set; }
    internal int SerializedBytes { get; set; }
}
