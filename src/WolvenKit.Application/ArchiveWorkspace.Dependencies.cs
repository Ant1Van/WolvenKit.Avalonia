using System.Diagnostics;
using System.Globalization;
using WolvenKit.Contracts;

namespace WolvenKit.Application;

public sealed partial class ArchiveWorkspace
{
    private const int MaxCachedDependencyIndexes = 8;
    private const string PartialSnapshotNotice = "Local relationship coverage is incomplete. Retry live or rebuild the source snapshot to check omitted resources.";
    private const string BudgetNotice = "The multi-archive scan budget was reached. Search an individual archive to narrow the scope.";
    private readonly Dictionary<string, (string Stamp, ResourceDependencies Index)> dependencyIndexes = [];
    private readonly Dictionary<(ResourceKey Key, string Stamp), DependencyImports> dependencyImports = [];

    public Task<WorkspacePage> BrowseDocumentDependenciesAsync(Guid id, long version, DependencyDirection direction,
        int offset = 0, CancellationToken token = default, ArchiveBrowserScope? scope = null, string? archiveId = null, bool liveOnly = false) => ForegroundAsync(null, async () =>
    {
        var document = CurrentTree(id, version);
        return await BrowseSelectedDependenciesAsync(document.Key, document, direction, offset, scope, archiveId, liveOnly, token);
    }, token);

    private async Task<WorkspacePage> BrowseDependenciesAsync(string? id, ArchiveQuery query, string? rootType,
        IReadOnlyList<(DependencyDirection Direction, string Operand)> terms, ReadOnlyDocument? document, CancellationToken token,
        ArchiveBrowserScope? browser = null, string? searchIdentity = null, bool liveOnly = false, ResourceKey? selectedResource = null)
    {
        if (query.Limit is < 1 or > 200 || query.Offset is < 0 or > 100_000)
            throw new ArgumentOutOfRangeException(nameof(query));
        var scope = browser is { } selection ? ScopeLabel(selection) + " archives" : id is null ? "All connected archives" : Get(id).Name;
        var archiveIds = browser is { } scoped ? ScopedSources(scoped) : id is null ? sourceOrder.ToArray() : [id];
        var worker = backend as WorkerClient;
        if ((readerArchives is null && worker is null) || archiveIds.Length == 0)
            return Empty(DependencyAvailability.NoData, "No archive dependency data is available.");
        if (liveOnly && query.Offset == 0)
        {
            foreach (var sourceId in archiveIds) dependencyIndexes.Remove(sourceId);
            foreach (var key in dependencyImports.Keys.Where(key => archiveIds.Contains(key.Key.ArchiveId)).ToArray())
                dependencyImports.Remove(key);
        }
        var combined = new Dictionary<string, IReadOnlyList<ulong>>();
        var dependencyStamps = new Dictionary<string, string>();
        var notices = new List<string>();
        var completed = true;
        var hasData = true;
        var installationVersion = InstallationVersion;
        using var snapshot = liveOnly ? null : await OpenRelationshipsAsync(notices, token, includePublished: selectedResource is null);
        var historical = new Dictionary<string, IReadOnlyList<ulong>>();
        var sqliteOrigins = new HashSet<string>(StringComparer.Ordinal);
        var observed = new Dictionary<(string Id, ulong Hash), RelationshipMatches>();
        var snapshotSources = snapshot is null ? null : archiveIds.ToDictionary(id => id, id => RelationshipSource(Get(id)));
        var hashPath = Get(archiveIds[0]).Path;
        var resolvedTerms = new List<(DependencyDirection Direction, ulong Hash)>();
        foreach (var (direction, operand) in terms)
        {
            var hash = ulong.TryParse(operand, NumberStyles.None, CultureInfo.InvariantCulture, out var numeric) && numeric != 0
                ? numeric
                : readerArchives is not null
                    ? HashDependencyOperand(operand)
                    : await worker!.HashDependencyOperandAsync(hashPath, operand, token);
            resolvedTerms.Add((direction, hash));
        }
        var indexes = new Dictionary<string, ResourceDependencies>();
        var includeReverse = terms.Any(term => term.Direction == DependencyDirection.Using);
        if (includeReverse)
        {
            var scanned = 0L;
            var total = 0L;
            var failed = 0;
            var scanBudget = Stopwatch.StartNew();
            foreach (var sourceId in archiveIds)
            {
                var allComplete = snapshot is not null;
                var allEnumerated = snapshot is not null;
                if (snapshot is not null)
                {
                    foreach (var term in resolvedTerms.Where(term => term.Direction == DependencyDirection.Using).Distinct())
                    {
                        var match = await ReadSnapshotAsync(() => snapshot.Incoming(snapshotSources![sourceId], term.Hash, token), notices, token);
                        if (match is not null) observed[(sourceId, term.Hash)] = match;
                        allComplete &= match?.Evidence == RelationshipEvidence.Complete;
                        allEnumerated &= match?.Evidence is RelationshipEvidence.Complete or RelationshipEvidence.Verified;
                    }
                    if (allEnumerated)
                    {
                        completed &= allComplete;
                        if (!allComplete && !notices.Contains(PartialSnapshotNotice)) notices.Add(PartialSnapshotNotice);
                        sqliteOrigins.Add(sourceId);
                        dependencyStamps[sourceId] = Get(sourceId).Stamp;
                        continue;
                    }
                }
                if (indexes.Count + failed == MaxCachedDependencyIndexes || scanBudget.Elapsed >= TimeSpan.FromSeconds(16))
                {
                    completed = false;
                    if (!notices.Contains(BudgetNotice)) notices.Add(BudgetNotice);
                    continue;
                }
                token.ThrowIfCancellationRequested();
                try
                {
                    var index = await GetDependencyIndexAsync(sourceId, worker, token);
                    indexes.Add(sourceId, index);
                    dependencyStamps[sourceId] = Get(sourceId).Stamp;
                    scanned += index.Scanned;
                    total += index.Total;
                    completed &= index.Complete;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException)
                {
                    failed++;
                    completed = false;
                }
            }
            hasData = scanned != 0 || completed || observed.Values.Any(match => match.Evidence != RelationshipEvidence.Historical);
            notices.Add($"Indexed {scanned:N0}/{total:N0} resources in {indexes.Count}/{archiveIds.Length} archives.");
            if (failed > 0) notices.Add($"{failed} archives could not be indexed.");
            var limitations = indexes.Values.Select(index => index.Limitation).OfType<string>().Distinct().Take(2);
            notices.AddRange(limitations);
        }

        var firstTerm = true;
        foreach (var (direction, hash) in resolvedTerms)
        {
            IReadOnlyList<ulong>? targets = null;
            IReadOnlyList<ulong>? historicalTargets = null;
            if (direction == DependencyDirection.UsedBy)
            {
                ResourceKey? key = selectedResource ?? await ResolveDependencyOriginAsync(hash, archiveIds, worker, token);
                if (key is null) return Empty(DependencyAvailability.NoData, "The dependency source is missing from the connected archives.");
                await EnsureStamp(key.ArchiveId, token);
                if (document is not null && document.Content is null)
                    return Empty(DependencyAvailability.NoData, "The source archive changed. Reload the document.");
                var stamp = Get(key.ArchiveId).Stamp;
                var exactSource = RelationshipSource(Get(key.ArchiveId));
                var saved = snapshot is null ? null : await ReadSnapshotAsync(
                    () => snapshot.Outgoing(exactSource, key.Hash, token), notices, token);
                if (saved?.Evidence == RelationshipEvidence.Complete)
                {
                    targets = saved.Hashes;
                    sqliteOrigins.Add(key.ArchiveId);
                }
                else
                {
                    DependencyImports imports;
                    try { imports = await GetDependencyImportsAsync(key, worker, stamp, token); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException)
                    {
                        imports = new([], true);
                        notices.Add(ex.Message);
                    }
                    targets = imports.Entries.Select(entry => entry.Hash).ToArray();
                    if (saved?.Evidence == RelationshipEvidence.Verified)
                    {
                        targets = targets.Concat(saved.Hashes).Distinct().ToArray();
                        sqliteOrigins.Add(key.ArchiveId);
                    }
                    if (saved?.Evidence == RelationshipEvidence.Historical && imports.Partial)
                        historicalTargets = saved.Hashes.Except(targets).ToArray();
                    completed &= !imports.Partial;
                    hasData &= !imports.Partial || targets.Count != 0;
                    if (imports.Partial) notices.Add("The source import list is partial.");
                }
                await EnsureStamp(key.ArchiveId, token);
                if (stamp != Get(key.ArchiveId).Stamp)
                    return Empty(DependencyAvailability.NoData, "The source archive changed during dependency lookup.");
                dependencyStamps[key.ArchiveId] = stamp;
                notices.Add("Source: " + Get(key.ArchiveId).Name + ".");
            }

            foreach (var sourceId in archiveIds)
            {
                IReadOnlyList<ulong> hashes = targets ?? (indexes.TryGetValue(sourceId, out var index) ? index.FindUsing(hash) : []);
                var match = direction == DependencyDirection.Using ? observed.GetValueOrDefault((sourceId, hash)) : null;
                if (match?.Evidence is RelationshipEvidence.Complete or RelationshipEvidence.Verified)
                {
                    hashes = hashes.Count == 0 ? match.Hashes : hashes.Concat(match.Hashes).Distinct().ToArray();
                    sqliteOrigins.Add(sourceId);
                    dependencyStamps[sourceId] = Get(sourceId).Stamp;
                }
                if (hashes.Count > MaxScopeMatches)
                {
                    completed = false;
                    hashes = hashes.Take(MaxScopeMatches).ToArray();
                }
                combined[sourceId] = firstTerm ? hashes : combined[sourceId].Intersect(hashes).ToArray();
                if (resolvedTerms.Count != 1) continue;
                if (historicalTargets is { Count: > 0 })
                    historical[sourceId] = historicalTargets;
                else if (match?.Evidence == RelationshipEvidence.Historical &&
                    (!indexes.TryGetValue(sourceId, out var live) || !live.Complete))
                    historical[sourceId] = match.Hashes.Except(hashes).ToArray();
            }
            firstTerm = false;
        }

        if (sqliteOrigins.Count > 0) notices.Add($"Verified SQLite data used for {sqliteOrigins.Count} archives.");
        var availability = completed ? DependencyAvailability.Complete :
            hasData ? DependencyAvailability.Partial : DependencyAvailability.NoData;
        WorkspacePage result;
        if (availability == DependencyAvailability.NoData || combined.Values.All(hashes => hashes.Count == 0))
            result = new(0, query.Offset, [], [], 0);
        else if (browser is { } browse)
            result = await BrowseScopeCoreAsync(browse, query, rootType, combined, searchIdentity ?? query.Text, token);
        else if (id is null) result = await BrowseAllCoreAsync(query, rootType, combined, token);
        else
        {
            var page = await Query(id, WithType(id, query with { DependencyHashes = combined[id] }, rootType), token);
            result = new(page.MatchCount, page.Offset, Wrap(id, page.Entries), page.Directories, page.DirectoryCount);
        }
        foreach (var (sourceId, stamp) in dependencyStamps)
        {
            await EnsureStamp(sourceId, token);
            if (stamp != Get(sourceId).Stamp)
                return Empty(DependencyAvailability.NoData, "An archive changed during dependency search. Search again.");
        }
        var suggestions = await HistoricalRowsAsync(historical, query, rootType, token);
        if (suggestions.Count > 0)
        {
            notices.Add($"{suggestions.Count} historical Resources suggestions shown separately from confirmed results.");
            if (availability == DependencyAvailability.NoData) availability = DependencyAvailability.Partial;
        }
        token.ThrowIfCancellationRequested();
        if (installationVersion != InstallationVersion)
            throw new OperationCanceledException("The installation changed during dependency lookup.");
        return result with { Dependencies = new(availability, scope, string.Join(' ', notices)), Historical = suggestions };

        WorkspacePage Empty(DependencyAvailability status, string detail) =>
            new(0, query.Offset, [], [], 0, new(status, scope, detail));
    }

    private async Task<IRelationshipSnapshot?> OpenRelationshipsAsync(List<string> notices, CancellationToken token, bool includePublished)
    {
        if (relationships is null) return null;
        try
        {
            var snapshot = await relationships.OpenAsync(token, includePublished);
            if (relationships.Diagnostic is { Length: > 0 } diagnostic) notices.Add(diagnostic);
            return snapshot;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            notices.Add("Relationship database unavailable. Used the live Worker.");
            return null;
        }
    }

    private static async Task<RelationshipMatches?> ReadSnapshotAsync(Func<RelationshipMatches?> read,
        List<string> notices, CancellationToken token)
    {
        try { return await Task.Run(read, token); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            const string note = "A relationship snapshot query failed. Used the live Worker.";
            if (!notices.Contains(note)) notices.Add(note);
            return null;
        }
    }

    private Task<IReadOnlyList<WorkspaceResource>> HistoricalRowsAsync(
        IReadOnlyDictionary<string, IReadOnlyList<ulong>> historical, ArchiveQuery query, string? rootType,
        CancellationToken token) => Task.Run<IReadOnlyList<WorkspaceResource>>(() =>
    {
        if (query.Offset != 0 || historical.Count == 0) return [];
        var suggestions = new List<WorkspaceResource>();
        foreach (var (id, hashes) in historical)
        {
            if (hashes.Count == 0 || !projections.TryGetValue(id, out var projection)) continue;
            var archive = Get(id);
            if (!FileStampMatches(archive.Path, projection.Stamp)) continue;
            var request = WithType(id, query with { Limit = 100 - suggestions.Count, IncludeDirectories = false,
                SourcePath = archive.SourcePath ?? Path.GetFileName(archive.Path) }, rootType);
            var entries = projection.Index.QueryRelationships(request, hashes, token).Entries;
            if (!FileStampMatches(archive.Path, projection.Stamp)) continue;
            suggestions.AddRange(Wrap(archive, entries).Select(row => row with { HistoricalRelationship = true }));
            if (suggestions.Count == 100) break;
        }
        return suggestions;
    }, token);

    private async Task<DependencyImports> GetDependencyImportsAsync(ResourceKey resource, WorkerClient? worker,
        string stamp, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (dependencyImports.TryGetValue((resource, stamp), out var saved)) return saved;
        var path = Get(resource.ArchiveId).Path;
        var imports = readerArchives is not null
            ? await Task.Run(() => ReadDependencyImports(GetReaderArchive(path).Files.GetValueOrDefault(resource.Hash)
                ?? throw new InvalidDataException("The dependency source was not found in the selected archive.")), token)
            : await worker!.ReadDependenciesAsync(path, resource.Hash, token);
        if (!imports.Partial && FileStampMatches(Get(resource.ArchiveId).Path, stamp))
        {
            if (dependencyImports.Count == 32) dependencyImports.Remove(dependencyImports.Keys.First());
            dependencyImports[(resource, stamp)] = imports;
        }
        return imports;
    }

    private async Task<ResourceDependencies> GetDependencyIndexAsync(string id, WorkerClient? worker, CancellationToken token)
    {
        await EnsureStamp(id, token);
        var archive = Get(id);
        if (dependencyIndexes.TryGetValue(id, out var cached) && cached.Stamp == archive.Stamp)
            return cached.Index;

        var index = new ResourceDependencies(readerArchives is not null
            ? await Task.Run(() => ReadDependencyIndex(GetReaderArchive(archive.Path), token), token)
            : await worker!.IndexDependenciesAsync(archive.Path, token));
        await EnsureStamp(id, token);
        token.ThrowIfCancellationRequested();
        if (archive.Stamp != Get(id).Stamp)
            throw new IOException("The archive changed during dependency indexing.");

        if (dependencyIndexes.Count == MaxCachedDependencyIndexes)
            dependencyIndexes.Remove(dependencyIndexes.Keys.First());
        dependencyIndexes[id] = (archive.Stamp, index);
        return index;
    }

}
