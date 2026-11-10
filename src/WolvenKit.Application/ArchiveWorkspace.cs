using System.Text.Json;
using WolvenKit.Contracts;
namespace WolvenKit.Application;

/// <summary>Many bounded catalogs/documents, one active sandbox worker. A path switch never widens its sandbox.</summary>
public sealed class ArchiveWorkspace : IAsyncDisposable
{
    private const int MaxDocuments = 8, MaxDocumentBytes = 24 * 1024 * 1024;
    private readonly IArchiveQueryService backend;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, ArchiveDescriptor> archives = [];
    private readonly List<ReadOnlyDocument> documents = [];
    private readonly Dictionary<ResourceKey, string> knownTypes = [];
    private readonly LinkedList<(string Key, ArchivePage Page, int Bytes)> pages = [];
    private readonly int cacheCapacity;
    private readonly Action<string>? protectArchive;
    private int disposed;
    private int cachedBytes;
    public ArchiveWorkspace(IArchiveQueryService backend, int cacheCapacity = 12, Action<string>? protectArchive = null)
    {
        if (cacheCapacity is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(cacheCapacity));
        this.backend = backend; this.cacheCapacity = cacheCapacity; this.protectArchive = protectArchive;
    }
    public IReadOnlyList<ArchiveDescriptor> Archives => archives.Values.ToArray();
    public IReadOnlyList<ReadOnlyDocument> Documents => documents.ToArray();
    public ReadOnlyDocument? ActiveDocument { get; private set; }
    public int CachedPageCount => pages.Count;
    public int CachedPageBytes => cachedBytes;
    public Task<ArchiveDescriptor> AddAsync(string path, CancellationToken token = default) => Locked(async () =>
    {
        path = Path.GetFullPath(path);
        var existing = archives.Values.FirstOrDefault(a => string.Equals(a.Path, path, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        if (archives.Count >= 8) throw new InvalidOperationException("You can connect up to 8 archives.");
        protectArchive?.Invoke(path);
        var page = await backend.QueryAsync(path, new(Limit: 100), token);
        var descriptor = new ArchiveDescriptor(Guid.NewGuid().ToString("N"), path, page.Name, page.TotalEntries, Stamp(path));
        archives.Add(descriptor.Id, descriptor); Cache(descriptor.Id, new(Limit: 100), page); return descriptor;
    }, token);

    public Task<WorkspacePage> BrowseAsync(string id, ArchiveQuery query, string? rootType = null, CancellationToken token = default) => Locked(async () =>
    {
        await EnsureStamp(id, token); query = WithType(id, query, rootType); var page = await Query(id, query, token);
        return new WorkspacePage(page.MatchCount, page.Offset, Wrap(id, page.Entries), page.Directories, page.DirectoryCount);
    }, token);
    public Task<WorkspacePage> BrowseAllAsync(ArchiveQuery query, string? rootType = null, CancellationToken token = default) => Locked(async () =>
    {
        if (query.Limit is < 1 or > 200 || query.Offset < 0) throw new ArgumentOutOfRangeException(nameof(query));
        var results = new List<WorkspaceResource>(); var total = 0; var skip = query.Offset;
        foreach (var id in archives.Keys.ToArray())
        {
            token.ThrowIfCancellationRequested();
            await EnsureStamp(id, token);
            var filtered = WithType(id, query with { Offset = 0 }, rootType);
            var first = await Query(id, filtered, token); total = checked(total + first.MatchCount);
            if (skip >= first.MatchCount) { skip -= first.MatchCount; continue; }
            if (results.Count < query.Limit)
            {
                var page = skip == 0 ? first : await Query(id, filtered with { Offset = skip }, token);
                results.AddRange(Wrap(id, page.Entries.Take(query.Limit - results.Count))); skip = 0;
            }
        }
        return new WorkspacePage(total, query.Offset, results, [], 0);
    }, token);

    public Task<ReadOnlyDocument> OpenDocumentAsync(string id, ResourceEntry entry, CancellationToken token = default) => Locked(async () =>
    {
        await EnsureStamp(id, token);
        var key = new ResourceKey(id, entry.Hash); var document = documents.FirstOrDefault(d => d.Key == key);
        if (document?.State == DocumentState.Ready) { ActiveDocument = document; return document; }
        if (document is null)
        {
            if (documents.Count >= MaxDocuments) throw new InvalidOperationException("Eight documents are open. Close one to continue.");
            document = new(key, entry.Name); documents.Add(document);
        }
        ActiveDocument = document; document.State = DocumentState.Loading; document.Content = null; document.SerializedBytes = 0; document.Error = null;
        try
        {
            var content = await backend.ReadAsync(Get(id).Path, entry.Hash, token);
            var size = JsonSerializer.SerializeToUtf8Bytes(content).Length;
            if (size + documents.Sum(d => (long)d.SerializedBytes) > MaxDocumentBytes) throw new InvalidOperationException("The document cache exceeds 24 MiB. Close a document to continue.");
            document.Content = content; document.SerializedBytes = size; document.State = DocumentState.Ready;
            if (knownTypes.Count >= 1024) knownTypes.Remove(knownTypes.Keys.First()); knownTypes[key] = content.RootType;
            return document;
        }
        catch (Exception ex) { document.State = DocumentState.Error; document.Error = ex.Message; throw; }
    }, token);

    public async Task CloseDocumentAsync(Guid id, CancellationToken token = default)
    {
        await Locked(() => { var document = documents.FirstOrDefault(d => d.Id == id); if (document is not null) Close(document); return Task.FromResult(true); }, token);
    }
    public Task<ReadOnlyDocument> ActivateAsync(Guid id, CancellationToken token = default) => Locked(() =>
    {
        ActiveDocument = documents.Single(d => d.Id == id); return Task.FromResult(ActiveDocument);
    }, token);
    public async Task RemoveAsync(string id, CancellationToken token = default)
    {
        await Locked(async () =>
        {
            _ = Get(id); foreach (var document in documents.Where(d => d.Key.ArchiveId == id).ToArray()) Close(document);
            archives.Remove(id); Invalidate(id); foreach (var key in knownTypes.Keys.Where(k => k.ArchiveId == id).ToArray()) knownTypes.Remove(key);
            await backend.ReleaseAsync(token); return true;
        }, token);
    }
    private void Close(ReadOnlyDocument document)
    {
        document.State = DocumentState.Closed; document.Content = null; document.SerializedBytes = 0; documents.Remove(document);
        if (ActiveDocument == document) ActiveDocument = documents.LastOrDefault();
    }
    private ArchiveQuery WithType(string id, ArchiveQuery query, string? rootType) => string.IsNullOrWhiteSpace(rootType) ? query :
        query with { Hashes = knownTypes.Where(k => k.Key.ArchiveId == id && k.Value.Equals(rootType, StringComparison.OrdinalIgnoreCase)).Select(k => k.Key.Hash).ToArray() };
    private IReadOnlyList<WorkspaceResource> Wrap(string id, IEnumerable<ResourceEntry> entries) => entries.Select(e => new WorkspaceResource(Get(id), e, knownTypes.GetValueOrDefault(new(id, e.Hash)))).ToArray();
    private async Task<ArchivePage> Query(string id, ArchiveQuery query, CancellationToken token)
    {
        await EnsureStamp(id, token); var key = CacheKey(id, query);
        for (var node = pages.First; node is not null; node = node.Next)
            if (node.Value.Key == key) { var page = node.Value.Page; var bytes = node.Value.Bytes; pages.Remove(node); pages.AddFirst((key, page, bytes)); return page; }
        var result = await backend.QueryAsync(Get(id).Path, query, token); Cache(id, query, result);
        archives[id] = Get(id) with { EntryCount = result.TotalEntries }; return result;
    }
    private async Task EnsureStamp(string id, CancellationToken token)
    {
        var descriptor = Get(id); var stamp = Stamp(descriptor.Path);
        if (stamp == descriptor.Stamp) return;
        Invalidate(id); foreach (var key in knownTypes.Keys.Where(k => k.ArchiveId == id).ToArray()) knownTypes.Remove(key);
        foreach (var doc in documents.Where(d => d.Key.ArchiveId == id)) doc.State = DocumentState.Stale;
        await backend.ReleaseAsync(token); archives[id] = descriptor with { Stamp = stamp };
    }
    private ArchiveDescriptor Get(string id) => archives.TryGetValue(id, out var descriptor) ? descriptor : throw new InvalidOperationException("The archive is not connected.");
    private static string Stamp(string path)
    {
        var info = new FileInfo(path); if (!info.Exists) throw new FileNotFoundException("The archive file is missing.", path);
        return $"{info.Length}:{info.LastWriteTimeUtc.Ticks}";
    }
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
        for (var node = pages.First; node is not null;) { var next = node.Next; if (node.Value.Key.StartsWith(id + ":", StringComparison.Ordinal)) { cachedBytes -= node.Value.Bytes; pages.Remove(node); } node = next; }
    }
    private async Task<T> Locked<T>(Func<Task<T>> operation, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this); await gate.WaitAsync(token);
        try { ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this); token.ThrowIfCancellationRequested(); return await operation(); }
        finally { gate.Release(); }
    }
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        await backend.DisposeAsync(); await gate.WaitAsync();
        try { foreach (var document in documents.ToArray()) Close(document); archives.Clear(); knownTypes.Clear(); pages.Clear(); cachedBytes = 0; }
        finally { gate.Release(); }
    }
}
