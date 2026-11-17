namespace WolvenKit.Contracts;

public sealed record ArchiveQuery(string Text = "", string? Extension = null, string Directory = "", bool Recursive = true,
    int Offset = 0, int Limit = 100, int FolderOffset = 0, IReadOnlyList<ulong>? Hashes = null, string? SourcePath = null,
    IReadOnlyList<ulong>? DependencyHashes = null, bool FoldersOnly = false, bool IncludeDirectories = true);
public sealed record VirtualDirectory(string Path, string Name, int ResourceCount);
public sealed record ArchivePage(string Name, int TotalEntries, int MatchCount, int Offset,
    IReadOnlyList<ResourceEntry> Entries, IReadOnlyList<VirtualDirectory> Directories, int DirectoryCount, int UnresolvedTypes = 0);
public interface IArchiveQueryService : IArchiveService
{
    Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token);
    Task ReleaseAsync(CancellationToken token = default);
}

public sealed record ArchiveProjectionPage(int Offset, int TotalEntries, IReadOnlyList<ResourceEntry> Entries);
public interface IArchiveCatalogService
{
    Task<ArchiveProjectionPage> ReadCatalogPageAsync(string path, int offset, CancellationToken token);
}
