using WolvenKit.Contracts;
namespace WolvenKit.Application;

public sealed record ArchiveDescriptor(string Id, string Path, string Name, int EntryCount, string Stamp,
    ArchiveSourceKind Source = ArchiveSourceKind.Manual, string? SourcePath = null, int UnresolvedTypes = 0);
public sealed record ResourceKey(string ArchiveId, ulong Hash);
public sealed record WorkspaceResource(ArchiveDescriptor Archive, ResourceEntry Entry, string? KnownRootType, bool HistoricalRelationship = false)
{
    public override string ToString() => $"{DisplayName} · {Archive.Name}";
    public ResourceKey Key => new(Archive.Id, Entry.Hash);
    public string DisplayName => Entry.DisplayName == Entry.Hash.ToString(System.Globalization.CultureInfo.InvariantCulture)
        && !string.IsNullOrEmpty(Entry.Extension) ? Entry.DisplayName + Entry.Extension : Entry.DisplayName;
    public string TypeLabel => Entry.TypeUnresolved ? "Type unresolved" :
        string.IsNullOrEmpty(Entry.Extension) || Entry.Extension == ".bin" ? "Unknown type" : Entry.Extension;
    public string DisplayPath => $"{Archive.Name} · {Entry.Name}" + (HistoricalRelationship ? " · Historical relationship" : "");
}
public sealed record WorkspacePage(int MatchCount, int Offset, IReadOnlyList<WorkspaceResource> Entries,
    IReadOnlyList<VirtualDirectory> Directories, int DirectoryCount, DependencyCoverage? Dependencies = null, ArchiveCoverage? Coverage = null, bool HasMore = false, IReadOnlyList<WorkspaceResource>? Historical = null);
public enum ArchiveBrowserScope { Game, Mods, AllSources, Archive }
public enum ArchiveReadState { Complete, Partial, Failed, Blocked }
public sealed record ArchiveCoverage(ArchiveReadState State, string Detail, bool CanContinue);

public enum DependencyAvailability { Complete, Partial, NoData }
public sealed record DependencyCoverage(DependencyAvailability Availability, string Scope, string Detail);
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
    public long TreeVersion { get; internal set; }
    internal Guid? RemoteId { get; set; }
    internal bool ResolveRemoteNodes { get; set; }
    internal long Generation { get; set; }
    internal int SerializedBytes { get; set; }
}
