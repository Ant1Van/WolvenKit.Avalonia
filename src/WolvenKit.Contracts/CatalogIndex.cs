namespace WolvenKit.Contracts;

/// <summary>Index metadata only: neither constructor nor Query opens a resource or invokes CR2WReader.</summary>
public sealed class CatalogIndex
{
    private readonly ResourceEntry[] entries;
    private readonly string name;
    private readonly int unresolvedTypes;
    public int Count => entries.Length;
    public ResourceEntry EntryAt(int index) => entries[index];
    public int UnresolvedTypes => unresolvedTypes;
    private QueryCache? previous;
    private sealed record QueryCache(ArchiveQuery Query, ResourceEntry[] Matches);
    public CatalogIndex(IEnumerable<ResourceEntry> entries, string name = "")
    {
        var extensions = new Dictionary<string, string>(StringComparer.Ordinal);
        this.entries = entries.ToArray();
        for (var i = 0; i < this.entries.Length; i++)
        {
            var entry = this.entries[i];
            var normalized = Normalize(entry.Name);
            if (!extensions.TryGetValue(entry.Extension, out var extension))
                extensions[entry.Extension] = extension = entry.Extension;
            if (!ReferenceEquals(entry.Name, normalized) || !ReferenceEquals(entry.Extension, extension))
                this.entries[i] = entry with { Name = normalized, Extension = extension };
        }
        Array.Sort(this.entries, static (left, right) =>
        {
            var comparison = string.CompareOrdinal(left.Name, right.Name);
            return comparison == 0 ? left.Hash.CompareTo(right.Hash) : comparison;
        });
        this.name = name;
        unresolvedTypes = this.entries.Count(entry => entry.TypeUnresolved);
    }

    public void VisitDirectory(string directory, Action<string> folder, Action<ResourceEntry> file,
        CancellationToken token = default)
    {
        var normalized = Normalize(directory);
        var prefix = normalized.Length == 0 ? "" : normalized + "/";
        var position = LowerBound(prefix);
        while (position < entries.Length)
        {
            token.ThrowIfCancellationRequested();
            var entry = entries[position];
            if (!entry.Name.StartsWith(prefix, StringComparison.Ordinal)) return;
            var separator = entry.Name.IndexOf('/', prefix.Length);
            if (separator < 0)
            {
                file(entry);
                position++;
                continue;
            }

            var child = entry.Name[..separator];
            folder(child);
            // Entries in child/ form a contiguous ordinal range. '0' follows '/'.
            position = LowerBound(child + "0");
        }
    }

    private int LowerBound(string name)
    {
        var lo = 0;
        var hi = entries.Length;
        while (lo < hi)
        {
            var middle = lo + (hi - lo) / 2;
            if (string.CompareOrdinal(entries[middle].Name, name) < 0) lo = middle + 1;
            else hi = middle;
        }
        return lo;
    }

    public ArchivePage Query(ArchiveQuery query, CancellationToken token = default) => QueryCore(query, null, token);

    // Host-side relationship filters never cross the Worker protocol boundary.
    public ArchivePage QueryRelationships(ArchiveQuery query, IReadOnlyList<ulong> hashes, CancellationToken token)
    {
        if (hashes.Count > 32_000 || query.DependencyHashes is not null)
            throw new ArgumentOutOfRangeException(nameof(hashes));
        return QueryCore(query, hashes.ToHashSet(), token);
    }

    private ArchivePage QueryCore(ArchiveQuery query, HashSet<ulong>? relationshipHashes, CancellationToken token)
    {
        if (query.Offset < 0 || query.Offset > 100000 || query.Limit is < 1 or > 200 || query.FolderOffset < 0 || query.Hashes?.Count > 1024 || query.DependencyHashes?.Count > 4096)
            throw new ArgumentOutOfRangeException(nameof(query));
        if (query.Text.Length > 1024 || query.Directory.Length > 1024 || query.Extension?.Length > 64) throw new InvalidDataException("The query is too long.");
        if (query.Directory.Replace('\\', '/').Split('/').Any(p => p is "." or ".." || p.Contains(':'))) throw new InvalidDataException("The virtual directory is invalid.");
        var directory = Normalize(query.Directory); var prefix = directory.Length == 0 ? "" : directory + "/";
        var extension = query.Extension?.Trim().TrimStart('.');
        if (query.SourcePath?.Length > 4096) throw new InvalidDataException("The archive source path is too long.");
        var search = new AssetSearch(query.Text, query.SourcePath ?? name);
        if (!query.IncludeDirectories && !query.FoldersOnly)
            return QueryEntries(query, prefix, extension, search, relationshipHashes, token);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var dependencyHashes = relationshipHashes ?? query.DependencyHashes?.ToHashSet();
        var matches = 0; var page = new List<ResourceEntry>();
        string? currentFolder = null;
        var currentCount = 0;
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            search.CheckDeadline();
            if (!entry.Name.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var slash = entry.Name.AsSpan(prefix.Length).IndexOf('/');
            if (slash >= 0)
            {
                var path = entry.Name.AsSpan(0, prefix.Length + slash);
                if (currentFolder is null || !path.SequenceEqual(currentFolder))
                {
                    if (currentFolder is not null) counts[currentFolder] = currentCount;
                    currentFolder = path.ToString();
                    currentCount = 0;
                }
                currentCount++;
                if (!query.Recursive) continue;
            }
            if (query.FoldersOnly) continue;
            if (!Matches(entry, query, extension, search, dependencyHashes)) continue;
            if (matches++ >= query.Offset && page.Count < query.Limit) page.Add(entry);
        }
        if (currentFolder is not null) counts[currentFolder] = currentCount;
        var children = counts.OrderBy(item => item.Key).Skip(query.FolderOffset).Take(query.Limit)
            .Select(item => new VirtualDirectory(item.Key, item.Key[prefix.Length..], item.Value)).ToArray();
        return new(name, entries.Length, matches, query.Offset, page, children, counts.Count, unresolvedTypes);
    }

    private ArchivePage QueryEntries(ArchiveQuery query, string prefix, string? extension, AssetSearch search, HashSet<ulong>? relationshipHashes, CancellationToken token)
    {
        var key = query with { Offset = 0, Limit = 1, FolderOffset = 0, Hashes = null, DependencyHashes = null };
        // Contiguous pages for one archive reuse the last bounded projection in the current catalog.
        var cacheable = query.Hashes is null && query.DependencyHashes is null && relationshipHashes is null;
        var cached = Volatile.Read(ref previous);
        ResourceEntry[] result;
        if (cacheable && cached?.Query == key) result = cached.Matches;
        else
        {
            var hashes = query.Hashes?.ToHashSet();
            var dependencies = relationshipHashes ?? query.DependencyHashes?.ToHashSet();
            var matches = new List<ResourceEntry>();
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                search.CheckDeadline();
                if (!entry.Name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (!query.Recursive && entry.Name.AsSpan(prefix.Length).Contains('/')) continue;
                if (Matches(entry, query, extension, search, dependencies, hashes)) matches.Add(entry);
            }
            result = matches.ToArray();
            token.ThrowIfCancellationRequested();
            if (cacheable) Volatile.Write(ref previous, new(key, result));
        }
        token.ThrowIfCancellationRequested();
        return new(name, entries.Length, result.Length, query.Offset,
            result.Skip(query.Offset).Take(query.Limit).ToArray(), [], 0, unresolvedTypes);
    }

    private static bool Matches(ResourceEntry entry, ArchiveQuery query, string? extension, AssetSearch search,
        HashSet<ulong>? dependencies, IReadOnlySet<ulong>? hashes = null) =>
        (dependencies is null || dependencies.Contains(entry.Hash)) &&
        (hashes?.Contains(entry.Hash) ?? query.Hashes?.Contains(entry.Hash) ?? true) &&
        (string.IsNullOrEmpty(extension) || entry.Extension.TrimStart('.').Equals(extension, StringComparison.OrdinalIgnoreCase)) &&
        search.Matches(entry);

    // The same trim/case/separator rules as RED4 ResourcePath.SanitizePath, with '/' on the wire.
    public static string Normalize(string value)
    {
        if (value.Length > 4096) throw new InvalidDataException("The virtual path exceeds 4,096 characters.");
        ReadOnlySpan<char> trim = ['\'', '"', '/', '\\', ' ', '\n', '\r'];
        var path = value.AsSpan().Trim(trim);
        if (path.IsEmpty) return "";
        Span<char> buffer = stackalloc char[path.Length];
        path.ToLowerInvariant(buffer);
        var written = 0;
        foreach (var character in buffer)
        {
            var current = character == '\\' ? '/' : character;
            if (current == '/' && written > 0 && buffer[written - 1] == '/') continue;
            buffer[written++] = current;
        }
        return buffer[..written].SequenceEqual(value.AsSpan()) ? value : new string(buffer[..written]);
    }
}
