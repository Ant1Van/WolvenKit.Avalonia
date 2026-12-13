using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using WolvenKit.Contracts;
using WolvenKit.Common;
using WolvenKit.Common.Model;
namespace WolvenKit.Application;

/// <summary>Many bounded catalogs/documents, one active sandbox worker. A path switch never widens its sandbox.</summary>
public sealed partial class ArchiveWorkspace : IAsyncDisposable
{
    private const int MaxDocuments = 8, MaxDocumentBytes = 24 * 1024 * 1024;
    private readonly IArchiveQueryService? backend;
    private readonly IArchiveManager? readerArchives;
    private readonly Func<RedFileSystemModel?>? readerGameRoot;
    private readonly Func<IReadOnlyList<RedFileSystemModel>>? readerModRoots;
    private readonly ArchiveProjectionStore? projectionStore;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, ArchiveDescriptor> archives = [];
    private readonly List<ReadOnlyDocument> documents = [];
    private readonly ConcurrentDictionary<ResourceKey, string> knownTypes = new();
    private readonly LinkedList<(string Key, ArchivePage Page, int Bytes)> pages = [];
    private readonly int cacheCapacity;
    private readonly Action<string>? protectArchive;
    private int disposed;
    private int cachedBytes;
    private readonly List<string> sourceOrder = [];
    private readonly List<string> manualOrder = [];
    private IReadOnlyList<string> redModLoadOrder = [];
    private readonly HashSet<string> pendingArchiveReloads = [];
    private readonly object installationGate = new();
    private readonly Func<string, ArchiveLayout?, CancellationToken, Task<InstallationSources>> scanInstallation;
    private long installationRequest;
    private long installationGeneration;
    private readonly Action<string>? schedulingTrace;
    private readonly ConcurrentDictionary<ResourceKey, byte> readyDocuments = new();
    public bool UsesReaderArchives => readerArchives is not null;
    public long InstallationVersion => Volatile.Read(ref installationGeneration);
    public GameInstallation? Installation { get; private set; }
    public ArchiveWorkspace(IArchiveQueryService? backend, int cacheCapacity = 12, Action<string>? protectArchive = null,
        Func<string, ArchiveLayout?, CancellationToken, Task<InstallationSources>>? scanInstallation = null,
        ArchiveProjectionStore? projectionStore = null, Action<string>? schedulingTrace = null, IRelationshipSnapshots? relationships = null,
        IArchiveManager? readerArchives = null, Func<RedFileSystemModel?>? readerGameRoot = null,
        Func<IReadOnlyList<RedFileSystemModel>>? readerModRoots = null)
    {
        if (backend is null && readerArchives is null) throw new ArgumentNullException(nameof(backend));
        if (cacheCapacity is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(cacheCapacity));
        this.backend = backend; this.cacheCapacity = cacheCapacity; this.protectArchive = protectArchive;
        this.projectionStore = readerArchives is null && ArchiveFileVersion.SupportsNativeVersion ? projectionStore : null;
        this.schedulingTrace = schedulingTrace;
        this.relationships = relationships;
        this.readerArchives = readerArchives;
        this.readerGameRoot = readerGameRoot;
        this.readerModRoots = readerModRoots;
        this.scanInstallation = scanInstallation ?? ((path, layout, token) =>
            Task.Run(() => ArchiveSources.Scan(path, token, layout), token));
    }
    public IReadOnlyList<ArchiveDescriptor> Archives => sourceOrder.Select(Get).ToArray();
    public IReadOnlyList<ReadOnlyDocument> Documents => documents.ToArray();
    public ReadOnlyDocument? ActiveDocument { get; private set; }
    public event Action? DocumentLoading;

    public void RecordReaderType(ResourceKey key, string rootType) => knownTypes[key] = rootType;

    public bool CanExpandDocument(ReadOnlyDocument document) =>
        document.State == DocumentState.Ready &&
        (backend is not WorkerClient worker || HasRemoteDocument(document, worker));

    private static bool HasRemoteDocument(ReadOnlyDocument document, WorkerClient worker) =>
        document.RemoteId.HasValue && worker.HasLiveSession && document.Generation == worker.SessionGeneration;
    public IReadOnlyList<string> InstallationWarnings { get; private set; } = [];
    public int CachedPageCount => pages.Count;
    public int CachedPageBytes => cachedBytes;
    public Task<ArchiveDescriptor> AddAsync(string path, CancellationToken token = default) => Locked(async () =>
    {
        path = Path.GetFullPath(path);
        var existing = archives.Values.FirstOrDefault(a => string.Equals(a.Path, path, PathComparison));
        if (existing is not null && manualOrder.Contains(existing.Id)) return existing;
        if (readerArchives is null && manualOrder.Count >= 8) throw new InvalidOperationException("You can connect up to 8 archives.");
        if (existing is not null && sourceOrder.Contains(existing.Id))
        {
            manualOrder.Add(existing.Id);
            return existing;
        }
        protectArchive?.Invoke(path);
        var generation = Volatile.Read(ref installationGeneration);
        ArchivePage? page = null;
        CatalogProjection? projection = null;
        if (readerArchives is not null)
        {
            await Task.Run(() => readerArchives.LoadArchive(path), token);
            var archive = GetReaderArchive(path);
            page = new(archive.Name, archive.Files.Count, 0, 0, [], [], 0);
        }
        else if (backend is IArchiveCatalogService reader)
            projection = await GetProjectionAsync(reader, path, Stamp(path), token);
        else page = await backend!.QueryAsync(path, new(Limit: 100), token);
        lock (installationGate)
        {
            token.ThrowIfCancellationRequested();
            if (projection is not null)
                CheckProjectionVersion(path, projection.Stamp, generation, null, token);
            var descriptor = new ArchiveDescriptor(existing?.Id ?? Guid.NewGuid().ToString("N"), path, Path.GetFileName(path),
                projection?.Index.Count ?? page!.TotalEntries, projection?.Stamp ?? Stamp(path),
                UnresolvedTypes: projection?.Index.UnresolvedTypes ?? page?.UnresolvedTypes ?? 0);
            archives[descriptor.Id] = descriptor;
            sourceOrder.Add(descriptor.Id);
            ClearScopeScans();
            manualOrder.Add(descriptor.Id);
            if (projection is not null) SaveProjection(descriptor.Id, projection);
            else if (readerArchives is null) Cache(descriptor.Id, new(Limit: 100, SourcePath: Path.GetFileName(path)), page!);
            else PublishCatalogView();
            return descriptor;
        }
    }, token);

    public async Task<IReadOnlyList<ArchiveDescriptor>> AddInstallationAsync(string root, CancellationToken token = default,
        ArchiveLayout? layout = null, Action<GameInstallation>? remember = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        token.ThrowIfCancellationRequested();
        long generation;
        lock (installationGate) generation = ++installationRequest;
        var sources = await scanInstallation(root, layout, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (generation != Volatile.Read(ref installationRequest))
            throw new OperationCanceledException("A newer installation scan superseded this scan.");
        var stamps = sources.Archives.Select(source => (Source: source, Stamp: Stamp(source.Path))).ToArray();

        // The published installation can be compared while the Worker is reading another archive.
        lock (installationGate)
        {
            token.ThrowIfCancellationRequested();
            if (generation != installationRequest)
                throw new OperationCanceledException("A newer installation scan superseded this scan.");
            var current = Volatile.Read(ref catalogView).Sources.Select(item => item.Archive)
                .Where(archive => archive.Source != ArchiveSourceKind.Manual).ToArray();
            if (SupportsCatalogSnapshots && Installation == sources.Installation && InstallationWarnings.SequenceEqual(sources.Warnings) &&
                current.Length == stamps.Length && current.Zip(stamps).All(pair =>
                    pair.First.Path == pair.Second.Source.Path && pair.First.Source == pair.Second.Source.Kind &&
                    pair.First.SourcePath == pair.Second.Source.RelativePath && pair.First.Stamp == pair.Second.Stamp) &&
                redModLoadOrder.SequenceEqual(sources.RedModLoadOrder))
            {
                remember?.Invoke(sources.Installation);
                Interlocked.Increment(ref scopeScanEpoch);
                return current;
            }
        }

        return await ForegroundAsync<IReadOnlyList<ArchiveDescriptor>>(null, () =>
        {
            lock (installationGate)
            {
                token.ThrowIfCancellationRequested();
                if (generation != installationRequest)
                    throw new OperationCanceledException("A newer installation scan superseded this scan.");

                var descriptors = stamps.Select(item =>
                {
                    var (source, stamp) = item;
                    var existing = archives.Values.FirstOrDefault(archive => string.Equals(archive.Path, source.Path, PathComparison));
                    return new ArchiveDescriptor(existing?.Id ?? Guid.NewGuid().ToString("N"), source.Path,
                        $"{source.Kind} · {source.RelativePath}", existing?.Stamp == stamp ? existing.EntryCount : 0,
                        stamp, source.Kind, source.RelativePath, existing?.Stamp == stamp ? existing.UnresolvedTypes : 0);
                }).ToArray();
                foreach (var descriptor in descriptors) protectArchive?.Invoke(descriptor.Path);
                token.ThrowIfCancellationRequested();
                remember?.Invoke(sources.Installation);
                updatingInstallation = true;
                try
                {

                    var installedIds = descriptors.Select(item => item.Id).ToHashSet();
                    foreach (var id in sourceOrder.Where(id => !installedIds.Contains(id)).ToArray())
                    {
                        var previous = Get(id);
                        if (manualOrder.Contains(id))
                        {
                            if (previous.Source != ArchiveSourceKind.Manual)
                                archives[id] = previous with { Source = ArchiveSourceKind.Manual, SourcePath = null, Name = Path.GetFileName(previous.Path) };
                            continue;
                        }

                        Invalidate(id);
                        // A detached source can still back an already-open document. It is excluded from future catalog queries.
                        if (!documents.Any(doc => doc.Key.ArchiveId == id))
                        {
                            archives.Remove(id);
                            pendingArchiveReloads.Remove(id);
                        }
                    }

                    foreach (var descriptor in descriptors)
                    {
                        if (archives.TryGetValue(descriptor.Id, out var previous) && previous.Stamp != descriptor.Stamp)
                        {
                            MarkSourceChanged(descriptor.Id);
                            pendingArchiveReloads.Add(descriptor.Id);
                        }
                        archives[descriptor.Id] = descriptor;
                    }

                    ClearScopeScans();
                    sourceOrder.Clear();
                    sourceOrder.AddRange(descriptors.Select(item => item.Id));
                    sourceOrder.AddRange(manualOrder.Where(id => !installedIds.Contains(id)));
                    redModLoadOrder = sources.RedModLoadOrder;
                    Installation = sources.Installation;
                    InstallationWarnings = sources.Warnings;
                    scanCoverage = null;
                    Interlocked.Increment(ref installationGeneration);
                }
                finally { updatingInstallation = false; }
                PublishCatalogView();
                return Task.FromResult<IReadOnlyList<ArchiveDescriptor>>(descriptors);
            }
        }, token);
    }

    public Task<WorkspaceResource?> ResolveAsync(ulong hash, CancellationToken token = default) =>
        Locked(() => ResolveCoreAsync(hash, token), token);

    private async Task<WorkspaceResource?> ResolveCoreAsync(ulong hash, CancellationToken token, IReadOnlyList<string>? scope = null)
    {
        foreach (var id in scope ?? sourceOrder)
        {
            token.ThrowIfCancellationRequested();
            var lookup = new ArchiveQuery(Text: $"h:{hash}", Limit: 1, IncludeDirectories: false);
            await EnsureStamp(id, token);
            var archive = Get(id);
            // A scope-wide payload decision needs the live candidate, even if a restored index says it is absent.
            var page = backend is WorkerClient worker && projectionStore is not null &&
                projections.GetValueOrDefault(id) is not { Restored: false }
                ? await worker.QueryAsync(archive.Path, lookup, token)
                : await Query(id, lookup, token);
            if (!FileStampMatches(archive.Path, archive.Stamp))
                throw new IOException("An archive changed during resource resolution.");
            if (page.Entries.Count != 0) return Wrap(id, page.Entries)[0];
        }
        return null;
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public Task<WorkspacePage> BrowseAsync(string id, ArchiveQuery query, string? rootType = null, CancellationToken token = default)
    {
        var source = Volatile.Read(ref catalogView).Sources.FirstOrDefault(item => item.Archive.Id == id);
        Task<WorkspacePage> Browse() => WithSearchDeadline(query, token, search => BrowseCoreAsync(id, query, rootType, search));
        return RequiresDependencySearch(query) || source?.Projection is null
            ? ForegroundAsync(source?.Archive.Path, Browse, token) : Locked(Browse, token);
    }

    public Task<WorkspacePage> BrowseAllAsync(ArchiveQuery query, string? rootType = null, CancellationToken token = default) =>
        Locked(() => WithSearchDeadline(query, token, search => BrowseCoreAsync(null, query, rootType, search)), token);

    private async Task<WorkspacePage> BrowseCoreAsync(string? id, ArchiveQuery query, string? rootType, CancellationToken token)
    {
        var (text, refinements) = ResourceDependencies.Parse(query.Text);
        if (refinements.Count != 0)
            return await BrowseDependenciesAsync(id, query with { Text = text }, rootType, refinements, null, token);
        if (id is null) return await BrowseAllCoreAsync(query, rootType, null, token);
        var page = await Query(id, WithType(id, query, rootType), token);
        var coverage = query.Extension is { Length: > 0 } && page.UnresolvedTypes != 0
            ? new ArchiveCoverage(ArchiveReadState.Partial, $"{page.UnresolvedTypes} resource types are unresolved in this archive.", false)
            : null;
        return new(page.MatchCount, page.Offset, Wrap(id, page.Entries), page.Directories, page.DirectoryCount, Coverage: coverage);
    }

    private async Task<WorkspacePage> BrowseAllCoreAsync(ArchiveQuery query, string? rootType,
        IReadOnlyDictionary<string, IReadOnlyList<ulong>>? dependencyHashes, CancellationToken token)
    {
        if (query.Limit is < 1 or > 200 || query.Offset < 0) throw new ArgumentOutOfRangeException(nameof(query));
        var results = new List<WorkspaceResource>(); var total = 0; var skip = query.Offset;
        foreach (var id in sourceOrder.ToArray())
        {
            token.ThrowIfCancellationRequested();
            if (dependencyHashes is not null && (!dependencyHashes.TryGetValue(id, out var hashes) || hashes.Count == 0))
                continue;
            await EnsureStamp(id, token);
            var filtered = WithType(id, query with { Offset = 0, DependencyHashes = dependencyHashes?[id] }, rootType);
            var first = await Query(id, filtered, token); total = checked(total + first.MatchCount);
            if (skip >= first.MatchCount) { skip -= first.MatchCount; continue; }
            if (results.Count < query.Limit)
            {
                var page = skip == 0 ? first : await Query(id, filtered with { Offset = skip }, token);
                results.AddRange(Wrap(id, page.Entries.Take(query.Limit - results.Count))); skip = 0;
            }
        }
        return new WorkspacePage(total, query.Offset, results, [], 0);
    }

    private static async Task<T> WithSearchDeadline<T>(ArchiveQuery query, CancellationToken token,
        Func<CancellationToken, Task<T>> search)
    {
        if (string.IsNullOrWhiteSpace(query.Text)) return await search(token);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var result = await search(deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
        { throw new TimeoutException("The search exceeded its time limit."); }
    }

    public Task<ReadOnlyDocument> OpenDocumentAsync(string id, ResourceEntry entry, CancellationToken token = default) =>
        OpenScheduledAsync(id, entry, null, null, token);

    public Task<ReadOnlyDocument> OpenDocumentAsync(WorkspaceResource selection, CancellationToken token = default) =>
        OpenScheduledAsync(selection.Archive.Id, selection.Entry, selection.Archive.Stamp, selection.Archive.Path, token);

    private Task<ReadOnlyDocument> OpenScheduledAsync(string id, ResourceEntry entry, string? stamp, string? path,
        CancellationToken token)
    {
        Task<ReadOnlyDocument> Open() => OpenCoreAsync(id, entry.Hash, entry.Name, token, stamp);
        return readyDocuments.ContainsKey(new(id, entry.Hash)) ? Locked(Open, token) : ForegroundAsync(path, Open, token);
    }

    private async Task<ReadOnlyDocument> OpenCoreAsync(string id, ulong hash, string name, CancellationToken token,
        string? selectedVersion = null)
    {
        var installation = Volatile.Read(ref installationGeneration);
        var versionBeforeOpen = Get(id).Stamp;
        await EnsureStamp(id, token);
        var archive = Get(id);
        if (archive.Stamp != (selectedVersion ?? versionBeforeOpen))
            throw new DocumentOperationRejectedException("The archive changed after selection. Select the resource again.");
        var fromDisk = projections.GetValueOrDefault(id) is { Restored: true };
        using var source = fromDisk ? ArchiveFileVersion.OpenLocalRegularFile(archive.Path) : null;
        if (fromDisk && (source is null || !ArchiveFileVersion.Matches(archive.Path, source, archive.Stamp)))
            throw new DocumentOperationRejectedException("The archive is no longer available at the selected version.");
        var key = new ResourceKey(id, hash);
        var document = documents.FirstOrDefault(item => item.Key == key);
        var worker = backend as WorkerClient;
        if (document is { State: DocumentState.Ready, Content: not null })
        {
            if (fromDisk) ConfirmRestoredName(archive, name, document.Content.Name);
            ActiveDocument = document;
            return document;
        }
        if (document is null)
        {
            if (documents.Count >= MaxDocuments) throw new InvalidOperationException("Eight documents are open. Close one to continue.");
            document = new(key, name);
            documents.Add(document);
        }
        ActiveDocument = document;
        document.State = DocumentState.Loading;
        document.TreeVersion++;
        document.Content = null;
        document.SerializedBytes = 0;
        document.RemoteId = null;
        document.ResolveRemoteNodes = false;
        document.Error = null;
        DocumentLoading?.Invoke();
        var version = document.TreeVersion;
        try
        {
            ResourceDocument content;
            if (worker is not null)
            {
                var opened = await worker.OpenDocumentAsync(archive.Path, hash, token);
                document.RemoteId = opened.Id;
                document.Generation = worker.SessionGeneration;
                content = opened.Summary with { Properties = DisplayNodes(opened.Root, "root") };
            }
            else
                content = await backend!.ReadAsync(Get(id).Path, hash, token);
            token.ThrowIfCancellationRequested();
            if (installation != Volatile.Read(ref installationGeneration))
                throw new DocumentOperationRejectedException("The installation changed while opening the resource.");
            if (source is not null ? !ArchiveFileVersion.Matches(archive.Path, source, archive.Stamp)
                : !FileStampMatches(archive.Path, archive.Stamp))
                throw new DocumentOperationRejectedException("The archive changed while opening the resource.");
            if (fromDisk) ConfirmRestoredName(archive, name, content.Name);
            if (ActiveDocument != document || document.TreeVersion != version ||
                (worker is not null && !HasRemoteDocument(document, worker)))
                throw new DocumentOperationRejectedException("The document changed while it was opening.");
            AssignContent(document, content);
            readyDocuments[key] = 0;
            schedulingTrace?.Invoke($"workspace-ready generation={document.Generation} tree={document.TreeVersion}");
            if (knownTypes.Count >= 1024) knownTypes.TryRemove(knownTypes.Keys.First(), out _);
            knownTypes[key] = content.RootType;
            if (resourceScan?.Key.RootType is { Length: > 0 }) resourceScan = null;
            return document;
        }
        catch (Exception ex)
        {
            if (worker is not null && document.RemoteId is { } remote)
            {
                try { await worker.CloseDocumentAsync(Get(id).Path, remote, CancellationToken.None); }
                catch (DocumentOperationRejectedException) { }
                document.RemoteId = null;
            }
            document.State = ex is OperationCanceledException ? DocumentState.Stale : DocumentState.Error;
            document.Error = ex is OperationCanceledException ? "Document loading canceled. Select Reload Document to retry." : ex.Message;
            throw;
        }
    }

    private void ConfirmRestoredName(ArchiveDescriptor archive, string selected, string confirmed)
    {
        if (CatalogIndex.Normalize(selected) == CatalogIndex.Normalize(confirmed)) return;
        projectionStore?.Forget(archive.Path);
        Invalidate(archive.Id);
        ClearScopeScans();
        throw new DocumentOperationRejectedException("The Worker could not confirm the cached resource identity. Search again.");
    }

    public async Task<PropertySearchResult> SearchDocumentAsync(Guid id, long treeVersion, string query,
        CancellationToken token = default)
    {
        try
        {
            return await Locked(async () =>
            {
                var document = CurrentTree(id, treeVersion);
                var worker = backend as WorkerClient
                    ?? throw new DocumentOperationRejectedException("Property search requires an active Worker.");
                var path = Get(document.Key.ArchiveId).Path;
                await EnsureStamp(document.Key.ArchiveId, token);
                CurrentTree(id, treeVersion);
                await EnsureRemoteDocumentAsync(document, worker, path, token);
                var result = await worker.SearchDocumentAsync(path, document.RemoteId!.Value, query, token);
                await EnsureStamp(document.Key.ArchiveId, token);
                token.ThrowIfCancellationRequested();
                CurrentTree(id, treeVersion);
                return result;
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new(PropertySearchState.Canceled, []);
        }
        catch (Exception ex)
        {
            return new(PropertySearchState.Error, [], ex.Message);
        }
    }

    public Task<IReadOnlyList<PropertyNode>> RevealPropertyAsync(Guid id, long treeVersion, PropertyNode hit,
        CancellationToken token = default) => Locked<IReadOnlyList<PropertyNode>>(async () =>
    {
        var document = CurrentTree(id, treeVersion);
        await EnsureStamp(document.Key.ArchiveId, token);
        var siblings = CurrentTree(id, treeVersion).Content!.Properties;
        var ancestry = new List<PropertyNode>();
        var parent = "root";
        var segments = hit.NodeId.Split('/');
        if (segments.Length < 2 || segments[0] != parent)
            throw new DocumentOperationRejectedException("The search result has an invalid property ID.");

        foreach (var segment in segments.Skip(1))
        {
            token.ThrowIfCancellationRequested();
            if (!int.TryParse(segment, out var index) || index < 0)
                throw new DocumentOperationRejectedException("The search result has an invalid property index.");
            var childId = parent + "/" + segment;
            PropertyNode? node;
            while (!DocumentNavigation.TryGetChild(siblings, childId, index, out node))
            {
                var marker = siblings.LastOrDefault();
                if (marker is null || !TryGetDocumentContinuation(marker, out var offset, out var nodeId) ||
                    nodeId != parent || offset > index)
                    throw new DocumentOperationRejectedException("The search result is missing from the current tree.");
                await LoadDocumentPageCoreAsync(document, parent, offset, token);
            }

            ancestry.Add(node);
            siblings = node.Children;
            parent = childId;
        }

        if (!SameProperty(hit, ancestry[^1]))
            throw new DocumentOperationRejectedException("The property changed. Search the current document again.");
        return ancestry;
    }, token);

    public Task LoadDocumentPageAsync(Guid id, string nodeId, int offset, CancellationToken token = default,
        long? treeVersion = null) => Locked(async () =>
        {
            await LoadDocumentPageCoreAsync(CurrentTree(id, treeVersion), nodeId, offset, token);
            return true;
        }, token);

    private ReadOnlyDocument CurrentTree(Guid id, long? version)
    {
        if (ActiveDocument is not { Content: not null } document || document.Id != id ||
            (version.HasValue && document.TreeVersion != version.Value))
            throw new DocumentOperationRejectedException("The document tree changed. Select a node in the current tree.");
        return document;
    }

    private async Task LoadDocumentPageCoreAsync(ReadOnlyDocument document, string nodeId, int offset,
        CancellationToken token)
    {
        if (backend is not WorkerClient worker)
            throw new DocumentOperationRejectedException("Document paging is unavailable.");
        var path = Get(document.Key.ArchiveId).Path;
        var version = document.TreeVersion;
        await EnsureStamp(document.Key.ArchiveId, token);
        if (version != document.TreeVersion || document.Content is not { } content)
            throw new DocumentOperationRejectedException("The archive changed. Select Reload Document to open the current version.");

        var ancestry = GetNodeAncestry(content.Properties, nodeId);
        var children = ancestry.Count == 0 ? content.Properties : ancestry[^1].Node.Children;
        if (children is not ObservableCollection<PropertyNode> destination)
            throw new DocumentOperationRejectedException("The requested node is missing from the current tree.");
        var more = destination.LastOrDefault();
        if (more?.NodeId != ContinuationId(nodeId, offset))
            throw new DocumentOperationRejectedException("The requested page is no longer pending.");

        var freshRoot = await EnsureRemoteDocumentAsync(document, worker, path, token);
        var remote = document.RemoteId!.Value;
        var remoteNode = document.ResolveRemoteNodes
            ? await ResolveRemoteNodeAsync(worker, path, remote, ancestry, freshRoot, token)
            : nodeId;
        var page = await worker.GetDocumentPageAsync(path, remote, remoteNode, offset, 100, token);
        if (page.Offset != offset)
            throw new DocumentOperationRejectedException("The Worker returned an unexpected page offset.");
        await EnsureStamp(document.Key.ArchiveId, token);
        token.ThrowIfCancellationRequested();
        if (ActiveDocument != document || document.TreeVersion != version || document.RemoteId != remote ||
            !HasRemoteDocument(document, worker))
            throw new DocumentOperationRejectedException("The document changed while the page was loading.");
        var nodes = DisplayNodes(page, nodeId);
        var newSize = checked(document.SerializedBytes - SerializedSize(more) +
            nodes.Sum(node => SerializedSize(node) + 1));
        EnsureDocumentBudget(document, newSize);
        destination.RemoveAt(destination.Count - 1);
        foreach (var node in nodes)
            destination.Add(node);
        document.SerializedBytes = newSize;
    }

    private static async Task<DocumentPage?> EnsureRemoteDocumentAsync(ReadOnlyDocument document,
        WorkerClient worker, string path, CancellationToken token)
    {
        if (HasRemoteDocument(document, worker)) return null;

        var opened = await worker.OpenDocumentAsync(path, document.Key.Hash, token);
        document.RemoteId = opened.Id;
        document.Generation = worker.SessionGeneration;
        document.ResolveRemoteNodes = true;
        return opened.Root;
    }

    public static bool TryGetDocumentContinuation(PropertyNode node, out int offset, out string nodeId)
    {
        offset = 0;
        var parts = node.NodeId.Split(':', 3);
        nodeId = parts.Length == 3 ? parts[2] : "";
        return parts.Length == 3 && parts[0] == "page" && int.TryParse(parts[1], out offset);
    }

    // The displayed tree uses local positional IDs. Resolve them against the current document before using remote IDs.
    private static List<(PropertyNode Node, int Index)> GetNodeAncestry(IReadOnlyList<PropertyNode> roots, string nodeId)
    {
        var ancestry = new List<(PropertyNode, int)>();
        var parent = "root";
        var siblings = roots;
        foreach (var segment in nodeId.Split('/').Skip(1))
        {
            parent += "/" + segment;
            if (!int.TryParse(segment, out var index) ||
                !DocumentNavigation.TryGetChild(siblings, parent, index, out var node))
                throw new DocumentOperationRejectedException("The requested node is missing from the current tree.");
            ancestry.Add((node, index));
            siblings = node.Children;
        }
        if (parent != nodeId)
            throw new DocumentOperationRejectedException("The requested node is missing from the current tree.");
        return ancestry;
    }

    private static async Task<string> ResolveRemoteNodeAsync(WorkerClient worker, string path, Guid remote,
        IReadOnlyList<(PropertyNode Node, int Index)> ancestry, DocumentPage? freshRoot, CancellationToken token)
    {
        var parent = "root";
        foreach (var (cached, index) in ancestry)
        {
            var current = parent == "root" && freshRoot is { Offset: 0 } && index < freshRoot.Nodes.Count
                ? freshRoot.Nodes[index]
                : (await worker.GetDocumentPageAsync(path, remote, parent, index, 1, token)).Nodes.SingleOrDefault();
            if (current is null || !SameProperty(current, cached))
                throw new DocumentOperationRejectedException("The property changed. Select Reload Document to refresh the tree.");
            parent = current.NodeId;
        }
        return parent;
    }

    private static bool SameProperty(PropertyNode first, PropertyNode second) =>
        first.Path == second.Path && first.Kind == second.Kind && first.Name == second.Name &&
        first.Type == second.Type && first.ChildCount == second.ChildCount &&
        first.Metadata?.ReaderPath == second.Metadata?.ReaderPath;

    private static int SerializedSize(PropertyNode node) => JsonSerializer.SerializeToUtf8Bytes(node).Length;

    private void EnsureDocumentBudget(ReadOnlyDocument document, int size)
    {
        if (size + documents.Where(item => item != document).Sum(item => (long)item.SerializedBytes) > MaxDocumentBytes)
            throw new InvalidOperationException("The document cache exceeds 24 MiB. Close a document to continue.");
    }

    private void AssignContent(ReadOnlyDocument document, ResourceDocument content)
    {
        var size = JsonSerializer.SerializeToUtf8Bytes(content).Length;
        EnsureDocumentBudget(document, size);
        document.Content = content;
        document.SerializedBytes = size;
        document.State = DocumentState.Ready;
    }

    private static ObservableCollection<PropertyNode> DisplayNodes(DocumentPage page, string parent)
    {
        var nodes = page.Nodes.Select((node, index) =>
        {
            var id = $"{parent}/{page.Offset + index}";
            return node with
            {
                NodeId = id,
                Children = node.ChildCount > 0
                    ? new ObservableCollection<PropertyNode> { Continuation(id, 0) }
                    : []
            };
        });
        var children = new ObservableCollection<PropertyNode>(nodes);
        if (page.NextOffset is { } offset) children.Add(Continuation(parent, offset));
        return children;
    }

    private static PropertyNode Continuation(string nodeId, int offset) =>
        new(offset == 0 ? "Expand to load" : "More…", "", "", [], Kind: PropertyKind.Limit, NodeId: ContinuationId(nodeId, offset));

    private static string ContinuationId(string nodeId, int offset) => $"page:{offset}:{nodeId}";

    public async Task CloseDocumentAsync(Guid id, CancellationToken token = default)
    {
        await Locked(async () =>
        {
            var document = documents.FirstOrDefault(item => item.Id == id);
            if (document is null) return false;
            if (backend is WorkerClient worker && document.RemoteId is { } remote && document.Generation == worker.SessionGeneration)
            {
                try { await worker.CloseDocumentAsync(Get(document.Key.ArchiveId).Path, remote, token); }
                catch (DocumentOperationRejectedException) { }
            }
            var wasActive = ActiveDocument == document;
            Close(document);
            if (wasActive && ActiveDocument is { } next)
                await ActivateCoreAsync(next, token);
            return true;
        }, token);
    }

    public Task<ReadOnlyDocument> ActivateAsync(Guid id, CancellationToken token = default) =>
        Locked(() => ActivateCoreAsync(documents.Single(item => item.Id == id), token), token);

    public Task<ReadOnlyDocument> ReloadAsync(Guid id, CancellationToken token = default) => Locked(async () =>
    {
        var document = documents.Single(item => item.Id == id);
        if (backend is WorkerClient worker && HasRemoteDocument(document, worker))
        {
            try { await worker.CloseDocumentAsync(Get(document.Key.ArchiveId).Path, document.RemoteId!.Value, token); }
            catch (DocumentOperationRejectedException) { }
        }
        readyDocuments.TryRemove(document.Key, out _);
        document.State = DocumentState.Stale;
        return await ActivateCoreAsync(document, token);
    }, token);

    private Task<ReadOnlyDocument> ActivateCoreAsync(ReadOnlyDocument selected, CancellationToken token) =>
        OpenCoreAsync(selected.Key.ArchiveId, selected.Key.Hash, selected.Name, token);

    public async Task RemoveAsync(string id, CancellationToken token = default)
    {
        await Locked(async () =>
        {
            _ = Get(id); foreach (var document in documents.Where(d => d.Key.ArchiveId == id).ToArray()) Close(document);
            archives.Remove(id); pendingArchiveReloads.Remove(id); sourceOrder.Remove(id); manualOrder.Remove(id); ClearScopeScans(); Invalidate(id); PublishCatalogView(); foreach (var key in knownTypes.Keys.Where(k => k.ArchiveId == id).ToArray()) knownTypes.TryRemove(key, out _);
            if (backend is not null) await backend.ReleaseAsync(token);
            return true;
        }, token);
    }
    private void Close(ReadOnlyDocument document)
    {
        readyDocuments.TryRemove(document.Key, out _);
        document.State = DocumentState.Closed; document.Content = null; document.SerializedBytes = 0; documents.Remove(document);
        var source = document.Key.ArchiveId;
        if (!sourceOrder.Contains(source) && !documents.Any(item => item.Key.ArchiveId == source))
        {
            archives.Remove(source);
            pendingArchiveReloads.Remove(source);
            Invalidate(source);
        }
        if (ActiveDocument == document) ActiveDocument = documents.LastOrDefault();
    }
    private ArchiveQuery WithType(string id, ArchiveQuery query, string? rootType) => string.IsNullOrWhiteSpace(rootType) ? query :
        query with { Hashes = knownTypes.Where(k => k.Key.ArchiveId == id && k.Value.Equals(rootType, StringComparison.OrdinalIgnoreCase)).Select(k => k.Key.Hash).ToArray() };
    private IReadOnlyList<WorkspaceResource> Wrap(string id, IEnumerable<ResourceEntry> entries) => Wrap(Get(id), entries);
    private IReadOnlyList<WorkspaceResource> Wrap(ArchiveDescriptor archive, IEnumerable<ResourceEntry> entries) =>
        entries.Select(e => new WorkspaceResource(archive, e, knownTypes.GetValueOrDefault(new(archive.Id, e.Hash)))).ToArray();
    private async Task<ArchivePage> Query(string id, ArchiveQuery query, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await EnsureStamp(id, token);
        if (readerArchives is not null)
        {
            var source = Get(id);
            var page = await Task.Run(() => BrowseReaderAssets([source], ArchiveBrowserScope.Archive, query, null, token), token);
            var archive = readerArchives.Archives.Lookup(source.Path);
            return new(source.Name, archive.HasValue ? archive.Value.Files.Count : 0,
                page.MatchCount, page.Offset, page.Entries.Select(row => row.Entry).ToArray(), page.Directories, page.DirectoryCount);
        }
        query = query with { SourcePath = Get(id).SourcePath ?? Path.GetFileName(Get(id).Path) };
        if (backend is IArchiveCatalogService reader)
            return await QueryProjectionAsync(id, reader, query, token);
        var key = CacheKey(id, query);
        for (var node = pages.First; node is not null; node = node.Next)
            if (node.Value.Key == key) { var page = node.Value.Page; var bytes = node.Value.Bytes; pages.Remove(node); pages.AddFirst((key, page, bytes)); return page; }
        var result = await backend!.QueryAsync(Get(id).Path, query, token); token.ThrowIfCancellationRequested(); Cache(id, query, result);
        archives[id] = Get(id) with { EntryCount = result.TotalEntries }; return result;
    }
    private async Task EnsureStamp(string id, CancellationToken token)
    {
        var descriptor = Get(id); var stamp = Stamp(descriptor.Path);
        if (stamp == descriptor.Stamp && !pendingArchiveReloads.Contains(id)) return;
        if (stamp != descriptor.Stamp) MarkSourceChanged(id);
        if (backend is not null) await backend.ReleaseAsync(token);
        archives[id] = descriptor with { Stamp = stamp, EntryCount = 0, UnresolvedTypes = 0 };
        pendingArchiveReloads.Remove(id);
    }

    private void MarkSourceChanged(string id)
    {
        Invalidate(id);
        foreach (var key in knownTypes.Keys.Where(k => k.ArchiveId == id).ToArray()) knownTypes.TryRemove(key, out _);
        foreach (var doc in documents.Where(d => d.Key.ArchiveId == id))
        {
            doc.TreeVersion++;
            readyDocuments.TryRemove(doc.Key, out _);
            doc.State = DocumentState.Stale;
            doc.RemoteId = null;
            doc.Content = null;
            doc.SerializedBytes = 0;
        }
    }
    private ArchiveDescriptor Get(string id) => archives.TryGetValue(id, out var descriptor) ? descriptor : throw new InvalidOperationException("The archive is not connected.");
    private static string Stamp(string path) => ArchiveFileVersion.Read(path);
    private static string CacheKey(string id, ArchiveQuery query) => id + ":" + JsonSerializer.Serialize(query);
    private void Cache(string id, ArchiveQuery query, ArchivePage page)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(page).Length;
        if (bytes > 8 * 1024 * 1024) return;
        pages.AddFirst((CacheKey(id, query), page, bytes)); cachedBytes += bytes;
        while (pages.Count > cacheCapacity || cachedBytes > 8 * 1024 * 1024) { cachedBytes -= pages.Last!.Value.Bytes; pages.RemoveLast(); }
    }
    private void Invalidate(string id)
    {
        RemoveProjection(id);
        dependencyIndexes.Remove(id);
        foreach (var key in dependencyImports.Keys.Where(key => key.Key.ArchiveId == id).ToArray()) dependencyImports.Remove(key);
        for (var node = pages.First; node is not null;) { var next = node.Next; if (node.Value.Key.StartsWith(id + ":", StringComparison.Ordinal)) { cachedBytes -= node.Value.Bytes; pages.Remove(node); } node = next; }
    }
    private async Task<T> Locked<T>(Func<Task<T>> operation, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        var start = Stopwatch.GetTimestamp();
        await gate.WaitAsync(token);
        try { TraceScheduling("workspace-gate", start); ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this); token.ThrowIfCancellationRequested(); return await operation(); }
        finally { gate.Release(); }
    }
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        if (backend is not null) await backend.DisposeAsync();
        await gate.WaitAsync();
        try { foreach (var document in documents.ToArray()) Close(document); archives.Clear(); sourceOrder.Clear(); knownTypes.Clear(); pages.Clear(); projections.Clear(); dependencyIndexes.Clear(); dependencyImports.Clear(); cachedBytes = 0; CatalogBytes = 0; }
        finally { gate.Release(); }
    }
}
