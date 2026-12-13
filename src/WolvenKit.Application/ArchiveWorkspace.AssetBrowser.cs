using System.Diagnostics;
using WolvenKit.Contracts;

namespace WolvenKit.Application;

public sealed partial class ArchiveWorkspace
{
    private const int MaxScopeMatches = 32_000;
    private const int MaxScopeDirectories = 4_096;
    private const int ScopeBatchSize = 200;
    private ScopeScan? resourceScan;
    private readonly Dictionary<string, ScopeScan> folderScans = [];

    private long scopeScanEpoch;
    private long activeScopeScanEpoch;

    public Task<WorkspacePage> BrowseScopedAsync(ArchiveBrowserScope scope, ArchiveQuery query, string? rootType = null,
        CancellationToken token = default)
    {
        if (scope == ArchiveBrowserScope.Archive)
            throw new ArgumentOutOfRangeException(nameof(scope));
        var (text, refinements) = ResourceDependencies.Parse(query.Text);
        var needsDependencies = !query.FoldersOnly && refinements.Count != 0;
        async Task<WorkspacePage> Browse()
        {
            if (needsDependencies)
            {
                if (readerArchives is not null)
                    return await WithSearchDeadline(query, token, search =>
                        BrowseReaderSearchDependenciesAsync(scope, query with { Text = text }, rootType, refinements, search));
                return await WithSearchDeadline(query, token, search =>
                    BrowseDependenciesAsync(null, query with { Text = text }, rootType, refinements, null, search, scope, query.Text));
            }
            return await BrowseScopeCoreAsync(scope, query, rootType, null, query.Text, token);
        }
        var cold = Volatile.Read(ref catalogView).Sources.FirstOrDefault(item =>
            IsInScope(scope, item.Archive) && item.Projection is null);
        return needsDependencies || cold is not null ? ForegroundAsync(cold?.Archive.Path, Browse, token) : Locked(Browse, token);
    }

    // A search of published metadata must not reserve the Worker or wait for an in-flight archive.
    public Task<WorkspacePage> BrowseReadyAsync(ArchiveBrowserScope scope, string? archiveId, ArchiveQuery query,
        string? rootType = null, CancellationToken token = default)
    {
        if (RequiresDependencySearch(query))
            throw new ArgumentException("Dependency search requires the archive Worker.", nameof(query));
        var view = Volatile.Read(ref catalogView);
        return WithSearchDeadline(query, token, search => Task.Run(async () =>
        {
            WorkspacePage result;
            if (scope != ArchiveBrowserScope.Archive)
                result = await BrowseScopeCoreAsync(scope, query, rootType, null, query.Text, search, view);
            else
            {
                var source = view.Sources.Single(item => item.Archive.Id == archiveId);
                var archive = source.Archive;
                if (source.Projection is not { } projection || !FileStampMatches(archive.Path, projection.Stamp))
                {
                    CheckCatalogView(view, search);
                    var blocked = view.Scan?.State == ArchiveReadState.Blocked;
                    return new WorkspacePage(0, query.Offset, [], [], 0, Coverage: new(
                        blocked ? ArchiveReadState.Blocked : ArchiveReadState.Partial,
                        blocked ? view.Scan!.Detail : "The selected archive catalogue is not ready.", !blocked), HasMore: !blocked);
                }
                var page = projection.Index.Query(WithType(archive.Id, query, rootType) with
                {
                    SourcePath = archive.SourcePath ?? Path.GetFileName(archive.Path)
                }, search);
                if (!FileStampMatches(archive.Path, projection.Stamp)) throw new ArchiveChangedDuringBrowseException();
                var coverage = query.Extension is { Length: > 0 } && page.UnresolvedTypes != 0
                    ? new ArchiveCoverage(ArchiveReadState.Partial, $"{page.UnresolvedTypes} resource types are unresolved in this archive.", false)
                    : null;
                result = new(page.MatchCount, page.Offset, Wrap(archive, page.Entries), page.Directories, page.DirectoryCount,
                    Coverage: coverage, HasMore: page.Offset + page.Entries.Count < page.MatchCount);
            }
            CheckCatalogView(view, search);
            return result;
        }, search));
    }

    private void CheckCatalogView(CatalogView snapshot, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var current = Volatile.Read(ref catalogView);
        if (snapshot.InstallationVersion != InstallationVersion || (!ReferenceEquals(snapshot, current) &&
            !snapshot.Sources.Select(item => (item.Archive.Id, item.Archive.Stamp))
                .SequenceEqual(current.Sources.Select(item => (item.Archive.Id, item.Archive.Stamp)))))
            throw new OperationCanceledException("The archive sources changed while reading the catalog.");
    }

    public static bool RequiresDependencySearch(ArchiveQuery query) =>
        !query.FoldersOnly && ResourceDependencies.Parse(query.Text).Item2.Count != 0;

    private static bool IsInScope(ArchiveBrowserScope scope, ArchiveDescriptor archive) => scope switch
    {
        ArchiveBrowserScope.Game => archive.Source is ArchiveSourceKind.Base or ArchiveSourceKind.Expansion,
        ArchiveBrowserScope.Mods => archive.Source is ArchiveSourceKind.RedMod or ArchiveSourceKind.LegacyMod,
        ArchiveBrowserScope.AllSources => true,
        _ => false
    };

    private string[] ScopedSources(ArchiveBrowserScope scope) =>
        sourceOrder.Where(id => IsInScope(scope, Get(id))).ToArray();

    private async Task<WorkspacePage> BrowseScopeCoreAsync(ArchiveBrowserScope scope, ArchiveQuery query, string? rootType,
        IReadOnlyDictionary<string, IReadOnlyList<ulong>>? dependencies, string searchIdentity, CancellationToken token, CatalogView? view = null)
    {
        if (readerArchives is not null)
        {
            var sources = ScopedSources(scope).Select(Get).ToArray();
            return await Task.Run(() => BrowseReaderAssets(sources, scope, query, rootType, token, dependencies), token);
        }
        if (query.Limit is < 1 or > 200 || query.Offset is < 0 or > MaxScopeMatches || query.FolderOffset is < 0 or > MaxScopeDirectories)
            throw new ArgumentOutOfRangeException(nameof(query));
        var published = view?.Sources.Where(item => IsInScope(scope, item.Archive)).ToArray();
        var ids = published?.Select(item => item.Archive.Id).ToArray() ?? ScopedSources(scope);
        var scanQuery = query with
        {
            Offset = 0, FolderOffset = 0, Limit = ScopeBatchSize,
            IncludeDirectories = query.FoldersOnly, SourcePath = null
        };
        var scan = published is null ? GetScopeScan(scope, scanQuery, rootType, searchIdentity, ids, dependencies)
            : new ScopeScan((scope, scanQuery, rootType, searchIdentity), ids, dependencies);
        var coldSources = 0;
        var duration = Stopwatch.StartNew();
        var target = query.Offset + query.Limit;
        var requests = 0;
        while (scan.Archive < ids.Length && !scan.LimitReached && scan.Blocked is null &&
            (query.FoldersOnly || scan.Matches.Count < target))
        {
            token.ThrowIfCancellationRequested();
            var id = ids[scan.Archive];
            var source = published?[scan.Archive];
            var archive = source?.Archive ?? Get(id);
            var cold = source is null ? !projections.ContainsKey(id) : source.Projection is null ||
                !FileStampMatches(archive.Path, source.Projection.Stamp);
            if (source is not null && cold)
            {
                // Later archive winners and page offsets depend on all earlier sources.
                scan.Blocked = view!.Scan?.State == ArchiveReadState.Blocked ? view.Scan.Detail : null;
                break;
            }
            if ((cold && coldSources >= 8) || requests >= 256 ||
                (requests > 0 && duration.Elapsed >= TimeSpan.FromSeconds(8)))
                break;
            if (dependencies is not null && (!dependencies.TryGetValue(id, out var hashes) || hashes.Count == 0))
            {
                scan.NextArchive();
                continue;
            }

            try
            {
                var request = WithType(id, scanQuery with
                {
                    Offset = query.FoldersOnly ? 0 : scan.ArchiveOffset,
                    FolderOffset = query.FoldersOnly ? scan.ArchiveOffset : 0,
                    DependencyHashes = dependencies?[id]
                }, rootType);
                requests++;
                if (cold && scan.ArchiveOffset == 0) coldSources++;
                var page = source is null ? await Query(id, request, token) : source.Projection!.Index.Query(
                    request with { SourcePath = archive.SourcePath ?? Path.GetFileName(archive.Path) }, token);
                token.ThrowIfCancellationRequested();
                if (source is null) archive = Get(id);
                var stamp = archive.Stamp;
                if (!FileStampMatches(archive.Path, stamp) ||
                    (scan.Stamps.TryGetValue(id, out var previous) && previous != stamp))
                {
                    if (source is null) ClearScopeScans();
                    throw new ArchiveChangedDuringBrowseException();
                }
                scan.Stamps[id] = stamp;
                if (scan.ReadSources.Add(id)) scan.UnresolvedTypes += page.UnresolvedTypes;
                if (query.FoldersOnly) AddFolderPage(scan, page);
                else AddMatchPage(scan, archive, page);
            }
            catch (WorkerSandboxException error) when (error.Reason is SandboxFailureReason.UnsupportedPlatform or SandboxFailureReason.Unavailable or SandboxFailureReason.CleanupFailed)
            {
                scan.Blocked = error.Message;
                scanCoverage = new(ArchiveReadState.Blocked, error.Message, false);
                PublishCatalogView();
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException)
            {
                scan.FailedSources++;
                if (scan.Failures.Count < 4) scan.Failures.Add($"{archive.Name}: {error.Message}");
                scan.NextArchive();
            }
        }

        // Folder paths are appended in discovery order; later archives can add paths without shifting displayed pages.
        var folders = scan.Folders.Skip(query.FolderOffset).Take(query.Limit).ToArray();
        var entries = scan.Matches.Skip(query.Offset).Take(query.Limit).ToArray();
        var canContinue = scan.Archive < ids.Length && !scan.LimitReached && scan.Blocked is null;
        var typesPartial = query.Extension is { Length: > 0 } && scan.UnresolvedTypes != 0;
        var state = scan.Blocked is not null ? ArchiveReadState.Blocked :
            scan.FailedSources != 0 && scan.ReadSources.Count == 0 && !canContinue ? ArchiveReadState.Failed :
            canContinue || scan.LimitReached || scan.FailedSources != 0 || typesPartial ? ArchiveReadState.Partial : ArchiveReadState.Complete;
        var detail = $"{scan.ReadSources.Count}/{ids.Length} {ScopeLabel(scope)} archives read";
        var restored = published is null ? scan.ReadSources.Count(id => projections.GetValueOrDefault(id) is { Restored: true }) :
            published.Count(item => item.Projection is { Restored: true } && scan.ReadSources.Contains(item.Archive.Id));
        if (published is not null && published.Any(item => scan.Stamps.TryGetValue(item.Archive.Id, out var stamp) &&
            !FileStampMatches(item.Archive.Path, stamp))) throw new ArchiveChangedDuringBrowseException();
        if (restored > 0) detail += $" · {restored} restored from cache";
        if (scan.Blocked is { } blocked) detail += ". Worker blocked: " + blocked;
        if (canContinue) detail += ". More results may be available";
        if (typesPartial) detail += $". {scan.UnresolvedTypes} resource types are unresolved";
        if (scan.LimitReached) detail += ". Result limit reached. Narrow the search or browse a folder.";
        if (scan.FailedSources != 0) detail += $". {scan.FailedSources} unavailable. " + string.Join(" · ", scan.Failures);
        return new(scan.Matches.Count, query.Offset, entries, folders, scan.Folders.Count,
            Coverage: new(state, detail, canContinue), HasMore: canContinue || query.Offset + entries.Length < scan.Matches.Count);
    }

    private ScopeScan GetScopeScan(ArchiveBrowserScope scope, ArchiveQuery query, string? rootType, string identity, string[] ids,
        IReadOnlyDictionary<string, IReadOnlyList<ulong>>? dependencies)
    {
        var epoch = Volatile.Read(ref scopeScanEpoch);
        if (activeScopeScanEpoch != epoch)
        {
            ClearScopeScans();
            activeScopeScanEpoch = epoch;
        }
        var key = (scope, query, rootType, identity);
        // Check fingerprints of sources already consulted by a cached query before reusing its results.
        bool Current(ScopeScan scan) => scan.Key == key && scan.Ids.SequenceEqual(ids) &&
            SameDependencies(scan.Dependencies, dependencies) && scan.Stamps.All(pair => FileStampMatches(Get(pair.Key).Path, pair.Value));
        ScopeScan New() => new(key, ids, dependencies);

        if (!query.FoldersOnly)
        {
            if (resourceScan is null || !Current(resourceScan)) resourceScan = New();
            return resourceScan;
        }
        if (folderScans.TryGetValue(query.Directory, out var cached) && Current(cached)) return cached;
        if (folderScans.Count >= 8) folderScans.Remove(folderScans.Keys.First());
        return folderScans[query.Directory] = New();
    }

    private static bool SameDependencies(IReadOnlyDictionary<string, IReadOnlyList<ulong>>? previous,
        IReadOnlyDictionary<string, IReadOnlyList<ulong>>? current) =>
        previous is null || current is null ? previous is null && current is null :
            previous.Count == current.Count && previous.All(pair =>
                current.TryGetValue(pair.Key, out var values) && pair.Value.SequenceEqual(values));

    private static bool FileStampMatches(string path, string stamp)
    {
        try { return Stamp(path) == stamp; }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    private void AddMatchPage(ScopeScan scan, ArchiveDescriptor archive, ArchivePage page)
    {
        foreach (var entry in page.Entries)
        {
            if (scan.Key.Scope != ArchiveBrowserScope.AllSources && !scan.Hashes.Add(entry.Hash)) continue;
            scan.Matches.Add(new(archive, entry, knownTypes.GetValueOrDefault(new(archive.Id, entry.Hash))));
            scan.ResultBytes += 128 + entry.Name.Length * 2 + entry.Extension.Length * 2;
            if (scan.Matches.Count == MaxScopeMatches || scan.ResultBytes >= 16 * 1024 * 1024)
            {
                scan.LimitReached = true;
                break;
            }
        }
        AdvanceScopePage(scan, page.Offset, page.Entries.Count, page.MatchCount);
    }

    private static void AddFolderPage(ScopeScan scan, ArchivePage page)
    {
        foreach (var directory in page.Directories)
        {
            if (!scan.FolderPaths.Add(directory.Path)) continue;
            scan.Folders.Add(directory);
            if (scan.Folders.Count == MaxScopeDirectories)
            {
                scan.LimitReached = true;
                break;
            }
        }
        AdvanceScopePage(scan, scan.ArchiveOffset, page.Directories.Count, page.DirectoryCount);
    }

    private static void AdvanceScopePage(ScopeScan scan, int start, int count, int total)
    {
        if (count == 0 || start + count >= total) scan.NextArchive();
        else if (start + count > 100_000)
        {
            scan.LimitReached = true;
        }
        else scan.ArchiveOffset = start + count;
    }

    private static string ScopeLabel(ArchiveBrowserScope scope) => scope switch
    {
        ArchiveBrowserScope.Game => "game",
        ArchiveBrowserScope.Mods => "mod",
        _ => "connected"
    };

    private void ClearScopeScans()
    {
        resourceScan = null;
        folderScans.Clear();
    }

    private sealed class ArchiveChangedDuringBrowseException()
        : InvalidOperationException("An archive changed during this browse. Search again or rescan the installation.");

    private sealed class ScopeScan((ArchiveBrowserScope Scope, ArchiveQuery Query, string? RootType, string Identity) key,
        string[] ids, IReadOnlyDictionary<string, IReadOnlyList<ulong>>? dependencies)
    {
        public (ArchiveBrowserScope Scope, ArchiveQuery Query, string? RootType, string Identity) Key { get; } = key;
        public string[] Ids { get; } = ids;
        public IReadOnlyDictionary<string, IReadOnlyList<ulong>>? Dependencies { get; } = dependencies;
        public int Archive { get; private set; }
        public int ArchiveOffset { get; set; }
        public int FailedSources { get; set; }
        public int UnresolvedTypes { get; set; }
        public int ResultBytes { get; set; }
        public string? Blocked { get; set; }
        public bool LimitReached { get; set; }
        public HashSet<string> ReadSources { get; } = [];
        public Dictionary<string, string> Stamps { get; } = [];
        public List<string> Failures { get; } = [];
        public List<WorkspaceResource> Matches { get; } = [];
        public HashSet<ulong> Hashes { get; } = [];
        public List<VirtualDirectory> Folders { get; } = [];
        public HashSet<string> FolderPaths { get; } = new(StringComparer.Ordinal);

        public void NextArchive()
        {
            Archive++;
            ArchiveOffset = 0;
        }
    }
}
