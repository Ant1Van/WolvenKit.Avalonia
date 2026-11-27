using System.Globalization;
using WolvenKit.Contracts;

namespace WolvenKit.Application;

public sealed partial class ArchiveWorkspace
{
    public Task<WorkspacePage> BrowseResourceDependenciesAsync(WorkspaceResource selection, DependencyDirection direction,
        int offset = 0, CancellationToken token = default) => ForegroundAsync(null, async () =>
    {
        if (!sourceOrder.Contains(selection.Archive.Id))
            throw new InvalidOperationException("The selected archive is no longer connected.");
        await EnsureStamp(selection.Archive.Id, token);
        if (Get(selection.Archive.Id).Stamp != selection.Archive.Stamp)
            throw new InvalidOperationException("The selected archive changed. Select the resource again.");
        return await BrowseSelectedDependenciesAsync(selection.Key, null, direction, offset, ArchiveBrowserScope.AllSources,
            null, liveOnly: false, token);
    }, token);

    private async Task<WorkspacePage> BrowseSelectedDependenciesAsync(ResourceKey source, ReadOnlyDocument? document,
        DependencyDirection direction, int offset, ArchiveBrowserScope? scope, string? archiveId, bool liveOnly,
        CancellationToken token)
    {
        if (offset is < 0 or > 100_000) throw new ArgumentOutOfRangeException(nameof(offset));
        var query = new ArchiveQuery(Offset: offset);
        string? unavailable = null;
        if (!liveOnly)
        {
            var archive = Get(source.ArchiveId);
            var origin = RelationshipArchive.From(archive, null);
            PublishedRelationshipResult? published = null;
            try
            {
                if (relationships is not null)
                    published = await relationships.QueryPublishedAsync(origin, source.Hash, direction, token).ConfigureAwait(false);
                if (published is null) unavailable = "WolvenKit Resources is unavailable.";
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                unavailable = $"WolvenKit Resources could not be read: {error.Message}";
            }
            if (published is not null)
                return await WithSearchDeadline(new(Text: "resources"),
                    token, search => MapPublishedRelationshipsAsync(archive, published, query, search)).ConfigureAwait(false);
        }

        var fallback = await WithSearchDeadline(new(Text: "dependencies", Offset: offset), token,
            search => BrowseDependenciesAsync(scope == ArchiveBrowserScope.Archive ? archiveId ?? source.ArchiveId : null,
                query, null, [(direction, source.Hash.ToString(CultureInfo.InvariantCulture))], document, search,
                scope == ArchiveBrowserScope.Archive ? null : scope, liveOnly: liveOnly, selectedResource: source));
        return unavailable is null ? fallback : fallback with
        {
            Dependencies = fallback.Dependencies! with { Detail = $"{unavailable} Local dependency lookup. {fallback.Dependencies!.Detail}" }
        };
    }

    private async Task<WorkspacePage> MapPublishedRelationshipsAsync(ArchiveDescriptor source, PublishedRelationshipResult published,
        ArchiveQuery query, CancellationToken token)
    {
        var remaining = published.Hashes.ToHashSet();
        var matches = new List<WorkspaceResource>();
        var checkedArchives = new List<ArchiveDescriptor> { source };
        var installation = InstallationVersion;
        // The pinned DynamicData binding updates an existing hash with each later item.
        // Visit the same load order backwards so only the winning catalogue record is retained.
        foreach (var id in PublishedArchiveLoadOrder().Reverse())
        {
            if (remaining.Count == 0) break;
            await EnsureStamp(id, token).ConfigureAwait(false);
            var archive = Get(id);
            checkedArchives.Add(archive);
            var rows = await ReadPublishedCatalogMatchesAsync(archive, remaining, token).ConfigureAwait(false);
            foreach (var row in rows)
                if (remaining.Remove(row.Hash))
                    matches.Add(new(archive, row, knownTypes.GetValueOrDefault(new(archive.Id, row.Hash))));
        }

        token.ThrowIfCancellationRequested();
        if (installation != InstallationVersion || checkedArchives.Any(archive => !FileStampMatches(archive.Path, archive.Stamp)))
            throw new InvalidDataException("An archive changed during dependency lookup. Search again.");

        var entries = matches.OrderBy(row => row.Entry.Hash).Skip(query.Offset).Take(query.Limit).ToArray();
        var detail = published.HasMore ? "WolvenKit Resources · relationship result limit reached." : "WolvenKit Resources.";
        return new(matches.Count, query.Offset, entries, [], 0,
            new(published.HasMore ? DependencyAvailability.Partial : DependencyAvailability.Complete, "connected archives", detail),
            HasMore: query.Offset + entries.Length < matches.Count);
    }

    private IEnumerable<string> PublishedArchiveLoadOrder()
    {
        var connected = Archives;
        foreach (var archive in connected.Where(item => item.Source == ArchiveSourceKind.Expansion))
            yield return archive.Id;
        foreach (var archive in connected.Where(item => item.Source == ArchiveSourceKind.Base))
            yield return archive.Id;
        var redmods = connected.Where(item => item.Source == ArchiveSourceKind.RedMod).ToArray();
        var redModRanks = redModLoadOrder.Select((path, index) => (path, index))
            .ToDictionary(item => item.path, item => item.index, StringComparer.Ordinal);
        foreach (var archive in redmods.OrderBy(item => redModRanks.GetValueOrDefault(item.Path, int.MaxValue)))
            yield return archive.Id;
        foreach (var archive in connected.Where(item => item.Source == ArchiveSourceKind.LegacyMod))
            yield return archive.Id;
        foreach (var id in manualOrder.Where(id => Get(id).Source == ArchiveSourceKind.Manual))
            yield return id;
    }

    private async Task<IReadOnlyList<ResourceEntry>> ReadPublishedCatalogMatchesAsync(ArchiveDescriptor archive,
        HashSet<ulong> remaining, CancellationToken token)
    {
        if (projections.TryGetValue(archive.Id, out var projection) && projection.Stamp == archive.Stamp)
        {
            return await Task.Run(() =>
            {
                var rows = new List<ResourceEntry>();
                for (var i = 0; i < projection.Index.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var entry = projection.Index.EntryAt(i);
                    if (remaining.Contains(entry.Hash)) rows.Add(entry);
                }
                return rows;
            }, token).ConfigureAwait(false);
        }

        // A cold source can use the Worker's normal metadata query. A small result set
        // uses the existing exact-hash fast path without building archive projections.
        var matches = new List<ResourceEntry>();
        var batchSize = remaining.Count <= 8 ? 1 : 200;
        foreach (var batch in remaining.Chunk(batchSize))
        {
            var query = batch.Length == 1
                ? new ArchiveQuery(Text: $"h:{batch[0].ToString(CultureInfo.InvariantCulture)}", Limit: 1, IncludeDirectories: false)
                : new ArchiveQuery(Limit: batch.Length, Hashes: batch, IncludeDirectories: false);
            var page = await backend.QueryAsync(archive.Path, query, token).ConfigureAwait(false);
            if (page.Offset != 0 || page.MatchCount != page.Entries.Count || page.Entries.Count > batch.Length ||
                page.Entries.Any(entry => !batch.Contains(entry.Hash)))
                throw new InvalidDataException("The archive returned invalid dependency catalogue results.");
            matches.AddRange(page.Entries);
        }
        return matches;
    }
}
