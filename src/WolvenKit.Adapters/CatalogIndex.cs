using WolvenKit.Common.Model;
using WolvenKit.Contracts;
using WolvenKit.RED4.Types;

namespace WolvenKit.Adapters;

/// <summary>Index metadata only: neither constructor nor Query opens a resource or invokes CR2WReader.</summary>
public sealed class CatalogIndex
{
    private readonly ResourceEntry[] entries;
    private readonly string name;
    public CatalogIndex(IEnumerable<ResourceEntry> entries, string name = "")
    {
        this.entries = entries.Select(e => e with { Name = Normalize(e.Name) }).OrderBy(e => e.Name, StringComparer.Ordinal).ThenBy(e => e.Hash).ToArray();
        this.name = name;
    }

    public ArchivePage Query(ArchiveQuery query)
    {
        if (query.Offset < 0 || query.Offset > 100000 || query.Limit is < 1 or > 200 || query.FolderOffset < 0 || query.Hashes?.Count > 1024)
            throw new ArgumentOutOfRangeException(nameof(query));
        if (query.Text.Length > 1024 || query.Directory.Length > 1024 || query.Extension?.Length > 64) throw new InvalidDataException("The query is too long.");
        if (query.Directory.Replace('\\', '/').Split('/').Any(p => p is "." or ".." || p.Contains(':'))) throw new InvalidDataException("The virtual directory is invalid.");
        var directory = Normalize(query.Directory); var prefix = directory.Length == 0 ? "" : directory + "/";
        var text = Normalize(query.Text); var extension = query.Extension?.Trim().TrimStart('.');
        ulong? hash = null;
        if (text.StartsWith("h:", StringComparison.Ordinal) || text.StartsWith("hash:", StringComparison.Ordinal))
        {
            if (!ulong.TryParse(text[(text.IndexOf(':') + 1)..], out var parsed)) throw new InvalidDataException("The resource hash is invalid.");
            hash = parsed;
        }
        var folders = new RedFileSystemModel(directory.Length == 0 ? "/" : directory);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var matches = 0; var page = new List<ResourceEntry>();
        foreach (var entry in entries)
        {
            if (!entry.Name.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var remainder = entry.Name[prefix.Length..]; var slash = remainder.IndexOf('/');
            if (slash >= 0)
            {
                var child = remainder[..slash]; var path = prefix + child;
                folders.Directories.TryAdd(path, new RedFileSystemModel(path)); counts[path] = counts.GetValueOrDefault(path) + 1;
                if (!query.Recursive) continue;
            }
            if (query.Hashes is not null && !query.Hashes.Contains(entry.Hash)) continue;
            if (!string.IsNullOrEmpty(extension) && !entry.Extension.TrimStart('.').Equals(extension, StringComparison.OrdinalIgnoreCase)) continue;
            if (hash is not null ? entry.Hash != hash : text.Length > 0 && !entry.Name.Contains(text, StringComparison.OrdinalIgnoreCase) && !entry.Hash.ToString().Contains(text, StringComparison.Ordinal)) continue;
            if (matches++ >= query.Offset && page.Count < query.Limit) page.Add(entry);
        }
        var children = folders.RedFileSystemModels.Skip(query.FolderOffset).Take(query.Limit)
            .Select(d => new VirtualDirectory(d.FullName, d.Name, counts[d.FullName])).ToArray();
        return new(name, entries.Length, matches, query.Offset, page, children, folders.Directories.Count);
    }

    public static string Normalize(string value) => value.Length > 4096 ? throw new InvalidDataException("The virtual path exceeds 4,096 characters.") : ResourcePath.SanitizePath(value).Replace('\\', '/');
}
