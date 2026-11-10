namespace WolvenKit.Contracts;

public sealed record ArchiveQuery(string Text = "", string? Extension = null, string Directory = "", bool Recursive = true,
    int Offset = 0, int Limit = 100, int FolderOffset = 0, IReadOnlyList<ulong>? Hashes = null);
public sealed record VirtualDirectory(string Path, string Name, int ResourceCount);
public sealed record ArchivePage(string Name, int TotalEntries, int MatchCount, int Offset,
    IReadOnlyList<ResourceEntry> Entries, IReadOnlyList<VirtualDirectory> Directories, int DirectoryCount);
public interface IArchiveQueryService : IArchiveService
{
    Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token);
    Task ReleaseAsync(CancellationToken token = default);
}
