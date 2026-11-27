using WolvenKit.Contracts;

namespace WolvenKit.Application;

public sealed record RelationshipArchive(string Name, string Source, string? Version)
{
    public static string? LocalFileVersion(string path)
    {
        if (!ArchiveFileVersion.SupportsNativeVersion) return null;
        using var file = ArchiveFileVersion.OpenLocalRegularFile(path);
        if (file is null) return null;
        var version = ArchiveFileVersion.Read(path);
        return ArchiveFileVersion.Matches(path, file, version) ? version : null;
    }

    public static RelationshipArchive From(ArchiveDescriptor archive, string? version) =>
        new(archive.Source is ArchiveSourceKind.Base or ArchiveSourceKind.Expansion
            ? Path.GetFileName(archive.Path) : archive.Path, archive.Source switch
        {
            ArchiveSourceKind.Base => "Base",
            ArchiveSourceKind.Expansion => "EP1",
            ArchiveSourceKind.LegacyMod => "LegacyMod",
            ArchiveSourceKind.RedMod => "RedMod",
            _ => "Manual"
        }, version);
}

public enum RelationshipEvidence { Historical, Verified, Complete }

public sealed record RelationshipMatches(IReadOnlyList<ulong> Hashes, RelationshipEvidence Evidence);
public sealed record PublishedRelationshipResult(IReadOnlyList<ulong> Hashes, bool HasMore);

public interface IRelationshipSnapshot : IDisposable
{
    RelationshipMatches? Outgoing(RelationshipArchive archive, ulong hash, CancellationToken token);
    RelationshipMatches? Incoming(RelationshipArchive archive, ulong hash, CancellationToken token);
}

public interface IRelationshipSnapshots
{
    string? Diagnostic => null;
    Task<IRelationshipSnapshot?> OpenAsync(CancellationToken token, bool includePublished = true);
    Task<PublishedRelationshipResult?> QueryPublishedAsync(RelationshipArchive source, ulong hash,
        DependencyDirection direction, CancellationToken token);
}
