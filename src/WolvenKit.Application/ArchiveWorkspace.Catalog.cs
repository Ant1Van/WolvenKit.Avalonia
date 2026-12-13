using WolvenKit.Contracts;

namespace WolvenKit.Application;

public sealed partial class ArchiveWorkspace
{
    private const long ProjectionBudget = ArchiveProjectionStore.ProjectionBudget;
    private readonly Dictionary<string, CatalogProjection> projections = [];
    public long CatalogBytes { get; private set; }
    public bool SupportsCatalogSnapshots => readerArchives is null && backend is IArchiveCatalogService;

    private sealed record CatalogProjection(string Stamp, CatalogIndex Index, long Bytes, bool Restored);

    private sealed record CatalogSource(ArchiveDescriptor Archive, CatalogProjection? Projection);
    private sealed record CatalogView(long InstallationVersion, CatalogSource[] Sources, ArchiveCoverage? Scan);
    private CatalogView catalogView = new(0, [], null);
    private bool updatingInstallation;
    private ArchiveCoverage? scanCoverage;

    private void PublishCatalogView()
    {
        if (!updatingInstallation)
            Volatile.Write(ref catalogView, new(InstallationVersion,
                sourceOrder.Select(id => new CatalogSource(Get(id), projections.GetValueOrDefault(id))).ToArray(), scanCoverage));
    }

    public Task<WorkspacePage> BrowseCachedDirectoryAsync(ArchiveBrowserScope scope, string? archiveId, string directory,
        int folderOffset, int fileOffset, CancellationToken token = default,
        IReadOnlyList<string>? retainedFolders = null, IReadOnlyList<ulong>? retainedFiles = null, int folderLimit = 100)
    {
        if (folderOffset < 0 || fileOffset is < 0 or > 100_000 || folderLimit is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(folderOffset));
        var view = Volatile.Read(ref catalogView);
        return Task.Run(() =>
        {
            const int pageSize = 100;
            var folders = new SortedSet<string>(StringComparer.Ordinal);
            var files = new List<WorkspaceResource>();
            var existingFolders = retainedFolders?.ToHashSet(StringComparer.Ordinal);
            var existingFiles = retainedFiles?.ToHashSet();
            var pinned = new Dictionary<ulong, WorkspaceResource>();
            var ordinary = 0;
            var hashes = new HashSet<ulong>();
            var count = 0;
            var total = 0;
            var ready = 0;
            var restored = 0;
            foreach (var item in view.Sources)
            {
                token.ThrowIfCancellationRequested();
                var archive = item.Archive;
                if (scope == ArchiveBrowserScope.Game
                    ? archive.Source is not (ArchiveSourceKind.Base or ArchiveSourceKind.Expansion)
                    : archive.Id != archiveId) continue;
                total++;
                if (item.Projection is not { } projection || !FileStampMatches(archive.Path, projection.Stamp)) continue;
                ready++;
                if (projection.Restored) restored++;
                projection.Index.VisitDirectory(directory, path =>
                {
                    if (existingFolders?.Contains(path) != true) folders.Add(path);
                }, entry =>
                {
                    if (!hashes.Add(entry.Hash)) return;
                    count++;
                    if (existingFiles?.Contains(entry.Hash) == true)
                        pinned.Add(entry.Hash, new(archive, entry, null));
                    else if (ordinary++ >= Math.Max(0, fileOffset - (existingFiles?.Count ?? 0)) && files.Count < pageSize)
                        files.Add(new(archive, entry, null));
                }, token);
            }

            var state = ready == total ? ArchiveReadState.Complete :
                view.Scan?.State == ArchiveReadState.Blocked ? ArchiveReadState.Blocked :
                ready == 0 && view.Scan?.State == ArchiveReadState.Failed ? ArchiveReadState.Failed : ArchiveReadState.Partial;
            var detail = state switch
            {
                ArchiveReadState.Blocked => "Unsupported: the archive Worker is unavailable.",
                ArchiveReadState.Failed => view.Scan!.Detail,
                ArchiveReadState.Partial => $"{ready}/{total} source catalogs ready. " +
                    (view.Scan is null ? "Waiting for indexing." : view.Scan.Detail + ". Rescan to retry."),
                _ => ""
            };
            if (restored != 0) detail += (detail.Length == 0 ? "" : " · ") + $"{restored} restored from cache";
            CheckCatalogView(view, token);
            var orderedFiles = retainedFiles is null ? files :
                retainedFiles.Where(pinned.ContainsKey).Select(hash => pinned[hash])
                    .Skip(fileOffset).Concat(files).Take(pageSize).ToList();
            var children = folders.Skip(folderOffset).Take(folderLimit)
                .Select(path => new VirtualDirectory(path, path[(path.LastIndexOf('/') + 1)..], 0)).ToArray();
            return new WorkspacePage(count, fileOffset, orderedFiles, children, folders.Count,
                Coverage: new(state, detail, state == ArchiveReadState.Partial && view.Scan is null), HasMore: fileOffset + orderedFiles.Count < count);
        }, token);
    }

    private async Task<CatalogProjection> GetProjectionAsync(IArchiveCatalogService reader, string path, string stamp,
        CancellationToken token, bool background = false)
    {
        var generation = Volatile.Read(ref installationGeneration);
        var budget = ProjectionBudget - CatalogBytes;
        using var source = projectionStore is null ? null : ArchiveFileVersion.OpenLocalRegularFile(path);
        var canCache = source is not null && ArchiveFileVersion.Matches(path, source, stamp);
        if (canCache && await Task.Run(() => projectionStore!.Load(path, stamp, budget, token), token) is { } saved)
        {
            var restored = await Task.Run(() => new CatalogIndex(saved.Entries, Path.GetFileName(path)), token);
            CheckProjectionVersion(path, stamp, generation, source, token);
            return new(stamp, restored, saved.Bytes, Restored: true);
        }

        var (entries, estimated) = background
            ? await BackgroundReadAsync(path, read => ReadProjectionAsync(reader, path, budget, read, YieldAtBackgroundPageBoundary), token)
            : await ReadProjectionAsync(reader, path, budget, token);
        CheckProjectionVersion(path, stamp, generation, source, token);
        var index = await Task.Run(() => new CatalogIndex(entries, Path.GetFileName(path)), token);
        if (canCache)
            await Task.Run(() => projectionStore!.Save(path, stamp, entries, token), token);
        CheckProjectionVersion(path, stamp, generation, source, token);
        return new(stamp, index, estimated, Restored: false);
    }

    private void CheckProjectionVersion(string path, string stamp, long generation, FileStream? source,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (generation != Volatile.Read(ref installationGeneration))
            throw new OperationCanceledException("The installation scan changed.");
        if (source is not null ? !ArchiveFileVersion.Matches(path, source, stamp) : Stamp(path) != stamp)
            throw new InvalidDataException("The archive changed before the catalog was published.");
    }

    private static async Task<(List<ResourceEntry> Entries, long Estimated)> ReadProjectionAsync(
        IArchiveCatalogService reader, string path, long budget, CancellationToken token, Action? betweenPages = null)
    {
        var entries = new List<ResourceEntry>();
        var hashes = new HashSet<ulong>();
        var total = -1;
        long estimated = 0;
        do
        {
            var page = await reader.ReadCatalogPageAsync(path, entries.Count, token);
            token.ThrowIfCancellationRequested();
            if (total < 0) total = page.TotalEntries;
            if (total < 0 || total > ArchiveProjectionStore.RowLimit || total > budget / 96 || page.Entries is null ||
                page.TotalEntries != total || page.Offset != entries.Count ||
                page.Entries.Count > 1024 || page.Entries.Count > total - entries.Count ||
                (page.Entries.Count == 0 && entries.Count != total))
                throw new InvalidDataException("The Worker returned a catalog page with an invalid range.");
            foreach (var entry in page.Entries)
            {
                if (!ArchiveProjectionStore.TryAccount(entry, hashes, budget, ref estimated))
                    throw new InvalidDataException("Invalid Worker metadata or the workspace catalog memory budget was reached.");
                entries.Add(entry);
            }
            if (entries.Count < total) betweenPages?.Invoke();
        } while (entries.Count < total);

        return (entries, estimated);
    }

    private void SaveProjection(string id, CatalogProjection projection)
    {
        RemoveProjection(id);
        projections.Add(id, projection);
        CatalogBytes += projection.Bytes;
        PublishCatalogView();
    }

    private void RemoveProjection(string id)
    {
        if (projections.Remove(id, out var previous))
        {
            CatalogBytes -= previous.Bytes;
            PublishCatalogView();
        }
    }

    private async Task<ArchivePage> QueryProjectionAsync(string id, IArchiveCatalogService reader, ArchiveQuery query,
        CancellationToken token)
    {
        var archive = Get(id);
        if (!projections.TryGetValue(id, out var projection) || projection.Stamp != archive.Stamp)
        {
            var generation = Volatile.Read(ref installationGeneration);
            projection = await GetProjectionAsync(reader, archive.Path, archive.Stamp, token);
            lock (installationGate)
            {
                CheckProjectionVersion(archive.Path, archive.Stamp, generation, null, token);
                archives[id] = archive with { EntryCount = projection.Index.Count, UnresolvedTypes = projection.Index.UnresolvedTypes };
                SaveProjection(id, projection);
            }
        }
        return await Task.Run(() => query.DependencyHashes is { } hashes
            ? projection.Index.QueryRelationships(query with { DependencyHashes = null }, hashes, token)
            : projection.Index.Query(query, token), token);
    }

    public async Task<ArchiveCoverage> IndexInstallationAsync(Action<int, int>? progress = null, CancellationToken token = default,
        bool pauseForDocuments = true)
    {
        if (backend is not IArchiveCatalogService reader)
            return new(ArchiveReadState.Failed, "This Worker has no catalog projection support.", false);

        var (generation, ids) = await Locked(() => Task.FromResult((installationGeneration,
            sourceOrder.Select(Get).Where(archive => archive.Source != ArchiveSourceKind.Manual)
                .OrderBy(archive => archive.Source is not (ArchiveSourceKind.Base or ArchiveSourceKind.Expansion)).ToArray())), token);
        var read = 0;
        var failures = new List<string>();
        foreach (var descriptor in ids)
        {
            var interruptions = 0;
            while (true)
            {
                var id = descriptor.Id;
                token.ThrowIfCancellationRequested();
                try
                {
                    var admitted = await BackgroundArchiveAsync(async () =>
                    {
                        if (generation != Volatile.Read(ref installationGeneration))
                            throw new OperationCanceledException("The installation scan changed.");
                        if (pauseForDocuments && documents.Count != 0) return false;
                        await EnsureStamp(id, token);
                        var archive = Get(id);
                        if (!projections.ContainsKey(id))
                        {
                            var projection = await GetProjectionAsync(reader, archive.Path, archive.Stamp, token, background: true);
                            lock (installationGate)
                            {
                                CheckProjectionVersion(archive.Path, archive.Stamp, generation, null, token);
                                archives[id] = archive with { EntryCount = projection.Index.Count, UnresolvedTypes = projection.Index.UnresolvedTypes };
                                SaveProjection(id, projection);
                            }
                        }
                        return true;
                    }, token);
                    if (!admitted)
                        return new(ArchiveReadState.Partial, $"{read}/{ids.Length} archives indexed. Paused while a resource document is open.", true);
                    read++;
                    progress?.Invoke(read, ids.Length);
                    break;
                }
                catch (BackgroundYieldException) { continue; }
                catch (BackgroundPreemptedException)
                {
                    if (++interruptions == 2)
                        return new(ArchiveReadState.Partial,
                            $"{read}/{ids.Length} archives indexed. Paused after repeated interactive work. Rescan to resume.", false);
                    continue;
                }
                catch (WorkerSandboxException error) when (error.Reason is SandboxFailureReason.UnsupportedPlatform or SandboxFailureReason.Unavailable or SandboxFailureReason.CleanupFailed)
                {
                    var blocked = new ArchiveCoverage(ArchiveReadState.Blocked, $"{read}/{ids.Length} archives indexed. {error.Message}", false);
                    await PublishScanCoverageAsync(generation, blocked, token);
                    return blocked;
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException)
                {
                    failures.Add($"{descriptor.Name}: {error.Message}");
                    break;
                }
            }
        }

        var failed = ids.Length - read;
        var restored = Volatile.Read(ref catalogView).Sources.Count(item =>
            item.Archive.Source != ArchiveSourceKind.Manual && item.Projection is { Restored: true });
        var detail = $"{read}/{ids.Length} archives indexed";
        if (restored > 0) detail += $" · {restored} restored from cache";
        if (failed != 0) detail += $". {failed} unavailable. " + string.Join(" · ", failures.Take(3));
        var result = new ArchiveCoverage(failed == 0 ? ArchiveReadState.Complete : read == 0 ? ArchiveReadState.Failed : ArchiveReadState.Partial,
            detail, false);
        await PublishScanCoverageAsync(generation, result, token);
        return result;
    }

    private Task<bool> PublishScanCoverageAsync(long generation, ArchiveCoverage coverage, CancellationToken token) => Locked(() =>
    {
        if (generation != Volatile.Read(ref installationGeneration))
            throw new OperationCanceledException("The installation scan changed.");
        scanCoverage = coverage;
        PublishCatalogView();
        return Task.FromResult(true);
    }, token);
}
