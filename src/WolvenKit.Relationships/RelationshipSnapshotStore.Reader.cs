using WolvenKit.Application;
using Microsoft.Data.Sqlite;

namespace WolvenKit.Relationships;

public sealed partial class RelationshipSnapshotStore
{
    public Task<PublishedRelationshipResult?> QueryPublishedAsync(RelationshipArchive source, ulong hash,
        DependencyDirection direction, CancellationToken token) => Task.Run<PublishedRelationshipResult?>(async () =>
    {
        try
        {
            using var database = await OpenSlotAsync(Published, token);
            if (database is null) return null;
            if (direction == DependencyDirection.Using) return database.PublishedIncoming(hash, token);
            var outgoing = database.Outgoing(source.Name, source.Source, hash, token);
            return new(outgoing.Hashes, outgoing.HasMore);
        }
        catch (SqliteException error)
        {
            throw new InvalidDataException("WolvenKit Resources query failed.", error);
        }
    }, token);

    private sealed class Reader(RelationshipDatabase? local, RelationshipDatabase? published) : IRelationshipSnapshot
    {
        private readonly Dictionary<ulong, RelationshipPage> localIncoming = new();
        private readonly Dictionary<ulong, RelationshipPage> publishedIncoming = new();

        public RelationshipMatches? Outgoing(RelationshipArchive archive, ulong hash, CancellationToken token) =>
            Read(() => OutgoingCore(archive, hash, token));

        private RelationshipMatches? OutgoingCore(RelationshipArchive archive, ulong hash, CancellationToken token)
        {
            var coverage = GetCoverage(archive);
            if (coverage.Exact)
            {
                var result = local!.Outgoing(archive.Name, archive.Source, hash, token);
                return new(result.Hashes, !result.HasMore && (coverage.Complete || local.IsCompleteFile(archive.Name, archive.Source, hash))
                    ? RelationshipEvidence.Complete : RelationshipEvidence.Verified);
            }
            if (published is null || archive.Source is not ("Base" or "EP1")) return null;
            var historical = published.Outgoing(archive.Name, archive.Source, hash, token);
            return historical.Hashes.Count == 0 ? null : new(historical.Hashes, RelationshipEvidence.Historical);
        }

        public RelationshipMatches? Incoming(RelationshipArchive archive, ulong hash, CancellationToken token) =>
            Read(() => IncomingCore(archive, hash, token));

        private RelationshipMatches? IncomingCore(RelationshipArchive archive, ulong hash, CancellationToken token)
        {
            var coverage = GetCoverage(archive);
            if (coverage.Exact)
            {
                var page = GetIncoming(local!, localIncoming, hash, token);
                return new(FromArchive(page, archive), coverage.Complete && !page.HasMore
                    ? RelationshipEvidence.Complete : RelationshipEvidence.Verified);
            }
            if (published is null || archive.Source is not ("Base" or "EP1")) return null;
            var historical = FromArchive(GetIncoming(published, publishedIncoming, hash, token), archive);
            return historical.Length == 0 ? null : new(historical, RelationshipEvidence.Historical);
        }

        private RelationshipArchiveCoverage GetCoverage(RelationshipArchive archive) =>
            archive.Version is null || local is null ? new(false, false) : local.Coverage(archive.Name, archive.Source, archive.Version);

        private static RelationshipPage GetIncoming(RelationshipDatabase database, Dictionary<ulong, RelationshipPage> cache,
            ulong hash, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (cache.TryGetValue(hash, out var page)) return page;
            page = database.Incoming(hash, 0, RelationshipDatabase.MaxOrigins, token);
            // The memo belongs to one request, including its installation and source versions.
            if (cache.Count == 2) cache.Clear();
            cache.Add(hash, page);
            return page;
        }

        private static ulong[] FromArchive(RelationshipPage page, RelationshipArchive archive) =>
            page.Rows.Where(row => row.Archive == archive.Name && row.Source == archive.Source).Select(row => row.Hash).ToArray();

        private static RelationshipMatches? Read(Func<RelationshipMatches?> read)
        {
            try { return read(); }
            catch (SqliteException ex) { throw new InvalidDataException("Relationship lookup failed.", ex); }
        }

        public void Dispose()
        {
            local?.Dispose();
            published?.Dispose();
        }
    }
}
