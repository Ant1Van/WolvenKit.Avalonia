using WolvenKit.Contracts;

namespace WolvenKit.Application;

public sealed partial class ArchiveWorkspace
{
    private const string RelationshipReaderVersion = "wk-a05-live-imports-v3";
    private readonly IRelationshipSnapshots? relationships;

    public sealed record RelationshipGeneration(int Read, int Total, int Incomplete);

    private static RelationshipArchive RelationshipSource(ArchiveDescriptor archive)
    {
        var stamp = RelationshipArchive.LocalFileVersion(archive.Path);
        return RelationshipArchive.From(archive, stamp == archive.Stamp
            ? $"{RelationshipReaderVersion}:{stamp}:{archive.Path}" : null);
    }

    public Task<RelationshipGeneration> GenerateRelationshipsAsync(string id, Action<RelationshipArchive> begin,
        Action<ulong, IReadOnlyList<ulong>, bool> save, Action<int, int>? progress, CancellationToken token)
    {
        var path = Volatile.Read(ref catalogView).Sources.FirstOrDefault(source => source.Archive.Id == id)?.Archive.Path;
        return ForegroundAsync(path, async () =>
        {
            await EnsureStamp(id, token);
            if (readerArchives is not null)
                return await Task.Run(() => GenerateReaderRelationships(id, begin, save, progress, token), token);
            if (backend is not WorkerClient worker || !SupportsCatalogSnapshots)
                throw new InvalidOperationException("The archive Worker is unavailable.");
            var archive = Get(id);
            var source = RelationshipSource(archive);
            if (source.Version is null)
                throw new InvalidOperationException("A verified archive file identity is required for snapshot generation.");
            var installation = InstallationVersion;
            begin(source);
            var read = 0;
            var incomplete = 0;
            _ = await Query(id, new(Limit: 1, IncludeDirectories: false), token);
            var index = projections[id].Index;
            var total = index.Count;
            var remaining = new HashSet<ulong>(Enumerable.Range(0, total).Select(position => index.EntryAt(position).Hash));
            while (read < total)
            {
                token.ThrowIfCancellationRequested();
                RelationshipBatch batch;
                try { batch = await worker.ReadRelationshipBatchAsync(archive.Path, read, token); }
                catch (Exception failure) when (failure is IOException or InvalidDataException or TimeoutException)
                {
                    token.ThrowIfCancellationRequested();
                    // A failed batch may contain good entries. Retry one owner before classifying it.
                    try { batch = await worker.ReadRelationshipBatchAsync(archive.Path, read, token, limit: 1); }
                    catch (Exception singleFailure) when (singleFailure is IOException or InvalidDataException or TimeoutException)
                    {
                        token.ThrowIfCancellationRequested();
                        var metadata = await worker.ReadCatalogPageAsync(archive.Path, read, token);
                        if (metadata.Offset != read || metadata.TotalEntries != total || metadata.Entries.Count == 0)
                            throw new InvalidDataException("Could not identify the resource that failed relationship parsing.", singleFailure);
                        batch = new(read, read + 1, total, [new(metadata.Entries[0].Hash, [], true)], RestartRequired: true);
                    }
                }
                if (batch.Offset != read || batch.Total != total || batch.NextOffset <= read || batch.NextOffset > total ||
                    batch.Rows.Count != batch.NextOffset - read || batch.Rows.Count > 256)
                    throw new InvalidDataException("The Worker returned an invalid relationship batch.");
                foreach (var row in batch.Rows)
                {
                    token.ThrowIfCancellationRequested();
                    if (!remaining.Remove(row.Hash) || row.Targets.Count > 4096 ||
                        row.Targets.Any(hash => hash == 0) || row.Targets.Distinct().Count() != row.Targets.Count)
                        throw new InvalidDataException("The relationship batch does not match the verified catalogue.");
                    save(row.Hash, row.Targets, row.Incomplete);
                    if (row.Incomplete) incomplete++;
                    read++;
                }
                if (batch.RestartRequired) await worker.ReleaseAsync(token);
                progress?.Invoke(read, total);
            }
            token.ThrowIfCancellationRequested();
            if (installation != InstallationVersion || RelationshipSource(archive) != source)
                throw new InvalidDataException("The source archive changed during snapshot generation.");
            return new RelationshipGeneration(read, total, incomplete);
        }, token);
    }

    private RelationshipGeneration GenerateReaderRelationships(string id, Action<RelationshipArchive> begin,
        Action<ulong, IReadOnlyList<ulong>, bool> save, Action<int, int>? progress, CancellationToken token)
    {
        var archive = Get(id);
        var source = RelationshipSource(archive);
        if (source.Version is null)
            throw new InvalidOperationException("A verified archive file identity is required for snapshot generation.");

        var installation = InstallationVersion;
        var files = GetReaderArchive(archive.Path).Files;
        begin(source);
        var read = 0;
        var incomplete = 0;
        foreach (var (hash, file) in files)
        {
            token.ThrowIfCancellationRequested();
            DependencyImports imports;
            try
            {
                imports = ReadDependencyImports(file);
            }
            catch (Exception error) when (error is not OutOfMemoryException and not OperationCanceledException)
            {
                imports = new([], true);
            }

            save(hash, imports.Entries.Select(import => import.Hash).ToArray(), imports.Partial);
            if (imports.Partial)
                incomplete++;
            read++;
            progress?.Invoke(read, files.Count);
        }

        token.ThrowIfCancellationRequested();
        if (installation != InstallationVersion || RelationshipSource(archive) != source)
            throw new InvalidDataException("The source archive changed during snapshot generation.");

        return new(read, files.Count, incomplete);
    }

    public IReadOnlyList<(string Id, RelationshipArchive Source)> RelationshipSources() =>
        Volatile.Read(ref catalogView).Sources.Select(item => (item.Archive.Id, RelationshipSource(item.Archive))).ToArray();

    private async Task<ResourceKey?> ResolveDependencyOriginAsync(ulong hash, IReadOnlyList<string> ids,
        WorkerClient? worker, CancellationToken token)
    {
        var query = new ArchiveQuery(Text: $"h:{hash}", Limit: 1, IncludeDirectories: false);
        foreach (var id in ids)
        {
            token.ThrowIfCancellationRequested();
            await EnsureStamp(id, token);
            var archive = Get(id);
            if (readerArchives is not null)
            {
                if (GetReaderArchive(archive.Path).Files.ContainsKey(hash))
                    return new(id, hash);
                continue;
            }

            ArchivePage page;
            if (projections.TryGetValue(id, out var catalog) && catalog.Stamp == archive.Stamp)
                page = await Task.Run(() => catalog.Index.Query(query, token), token);
            else
                page = await worker!.QueryAsync(archive.Path, query, token);
            if (!FileStampMatches(archive.Path, archive.Stamp))
                throw new IOException("The archive changed during dependency lookup.");
            if (page.Entries.Count != 0) return new(id, hash);
        }
        return null;
    }
}
