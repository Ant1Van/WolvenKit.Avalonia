using WolvenKit.Application;

namespace WolvenKit.Relationships;

public sealed partial class RelationshipSnapshotStore
{
    public sealed record InstallationGeneration(int Built, int Reused, int Total, long Resources, long Incomplete);

    public async Task<InstallationGeneration> GenerateInstallationAsync(
        Func<IReadOnlyList<(string Id, RelationshipArchive Source)>> currentSources,
        Func<string, Action<RelationshipArchive>, Action<ulong, IReadOnlyList<ulong>, bool>, Action<int, int>?, CancellationToken,
            Task<ArchiveWorkspace.RelationshipGeneration>> readArchive, Action<string>? progress, CancellationToken token)
    {
        var sources = currentSources();
        var built = 0;
        var reused = 0;
        long resources = 0;
        long incomplete = 0;
        foreach (var (id, source) in sources)
        {
            token.ThrowIfCancellationRequested();
            if (source.Version is null) throw new InvalidOperationException("Source identity is unavailable for " + source.Name);
            if (!currentSources().SequenceEqual(sources))
                throw new OperationCanceledException("Archive sources changed. Retry the relationship update.");
            using (var existing = await TryOpenSlotAsync(Local, token))
            {
                if (existing?.Coverage(source.Name, source.Source, source.Version).Exact == true)
                {
                    reused++;
                    progress?.Invoke($"Relationships · {built + reused}/{sources.Count} archives · unchanged {source.Name}");
                    continue;
                }
            }
            progress?.Invoke($"Relationships · {built + reused}/{sources.Count} archives · reading {source.Name}");
            var outcome = await GenerateAsync(id, readArchive, (read, total) =>
                progress?.Invoke($"Relationships · {built + reused}/{sources.Count} archives · {source.Name} · {read:N0}/{total:N0}"),
                token);
            built++;
            resources += outcome.Read;
            incomplete += outcome.Incomplete;
        }
        return new(built, reused, sources.Count, resources, incomplete);
    }

    public async Task<ArchiveWorkspace.RelationshipGeneration> GenerateAsync(string archiveId,
        Func<string, Action<RelationshipArchive>, Action<ulong, IReadOnlyList<ulong>, bool>, Action<int, int>?, CancellationToken,
            Task<ArchiveWorkspace.RelationshipGeneration>> readArchive, Action<int, int>? progress, CancellationToken token)
    {
        ArchiveWorkspace.RelationshipGeneration? outcome = null;
        await PublishLocalAsync(async (database, cancel) =>
        {
            RelationshipDatabase.ArchiveWriter? writer = null;
            RelationshipArchive? origin = null;
            try
            {
                outcome = await readArchive(archiveId, archive =>
                {
                    origin = archive;
                    writer = database.BeginArchive(archive.Name, archive.Source);
                }, (hash, targets, incomplete) => writer!.Add(new(hash, targets, incomplete), cancel), progress, cancel);
                writer!.Complete(origin!.Version!, outcome.Incomplete == 0, cancel);
            }
            finally { writer?.Dispose(); }
        }, token);
        return outcome!;
    }
}
