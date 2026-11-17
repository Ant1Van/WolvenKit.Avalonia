using System.Diagnostics;
using System.Globalization;
using WolvenKit.Codec;
using WolvenKit.Contracts;
using WolvenKit.Common.Services;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Types;
namespace WolvenKit.Adapters;

/// <summary>Single-reader session owned by the isolated worker; no write operations exposed.</summary>
public sealed class ArchiveSession : IDisposable
{
    private readonly INativeCodecBackend codec;
    private readonly HashService? hashService;

    public ArchiveSession(INativeCodecBackend? codec = null) =>
        this.codec = codec ?? NativeCodecBackendFactory.CreateCurrent();

    internal ArchiveSession(INativeCodecBackend codec, HashService hashService) : this(codec) =>
        this.hashService = hashService;
    private Archive? archive;
    private FileStream? source;
    private ResourceEntry[]? catalogEntries;
    private readonly Dictionary<Guid, LazyDocument> documents = [];
    private ArchiveListing? listing;
    private CatalogIndex? catalog;
    private string? openedPath;
    private static readonly Lazy<HashService> Names = new(() => new HashService(autoLoad: false), LazyThreadSafetyMode.ExecutionAndPublication);
    private HashService Hashes => hashService ?? Names.Value;

    public ArchiveListing Open(string path)
    {
        if (listing is not null) return listing;
        EnsureOpen(path);
        var entries = GetCatalogEntries().OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        return listing = new(Path.GetFileName(path), entries);
    }
    public ArchivePage Query(string path, ArchiveQuery query)
    {
        EnsureOpen(path);
        const string exactPrefix = "h:";
        if (catalog is null && catalogEntries is null && query.Text.StartsWith(exactPrefix, StringComparison.Ordinal) &&
            ulong.TryParse(query.Text.AsSpan(exactPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var hash) &&
            query == new ArchiveQuery(Text: query.Text, Limit: 1, IncludeDirectories: false))
        {
            var name = Path.GetFileName(path);
            if (!archive!.Index.FileEntries.TryGetValue(hash, out var entry))
                return new(name, archive.Index.FileEntries.Count, 0, 0, [], [], 0);
            var names = Hashes;
            names.LoadArchiveNames();
            names.LoadMissingExtensions();
            var row = CreateCatalogEntry(entry, names, allowTypeProbe: true);
            row = row with { Name = CatalogIndex.Normalize(row.Name) };
            return new(name, archive.Index.FileEntries.Count, 1, 0, [row], [], 0, row.TypeUnresolved ? 1 : 0);
        }
        catalog ??= new CatalogIndex(GetCatalogEntries(), Path.GetFileName(path));
        return catalog.Query(query);
    }
    public ArchiveProjectionPage ReadCatalogProjection(string path, int offset)
    {
        EnsureOpen(path);
        var entries = GetCatalogEntries();
        if (offset < 0 || offset > entries.Length) throw new ArgumentOutOfRangeException(nameof(offset));
        const int pageSize = 1024;
        const int byteBudget = 2 * 1024 * 1024;
        var result = new List<ResourceEntry>();
        var bytes = 0;
        for (var i = offset; i < entries.Length && result.Count < pageSize; i++)
        {
            var entry = entries[i];
            var bound = 160 + 6 * (entry.Name.Length + entry.Extension.Length);
            if (bytes + bound > byteBudget) break;
            result.Add(entry);
            bytes += bound;
        }
        return new(offset, entries.Length, result);
    }

    private void EnsureOpen(string path)
    {
        if (archive is not null)
        {
            if (openedPath != path) throw new InvalidOperationException("The worker can read only its assigned archive.");
            return;
        }
        codec.EnsureInstalled();
        var handle = File.OpenRead(path);
        try
        {
            archive = ArchivePreflight.Open(path, handle);
            source = handle;
            openedPath = path;
        }
        catch { handle.Dispose(); throw; }
    }

    private ResourceEntry[] GetCatalogEntries()
    {
        if (catalogEntries is not null) return catalogEntries;
        var names = Hashes;
        names.LoadArchiveNames();
        names.LoadMissingExtensions();
        var guessBudget = Stopwatch.StartNew();
        catalogEntries = archive!.Index.FileEntries.Values
            .Select(entry => CreateCatalogEntry(entry, names, guessBudget.Elapsed < TimeSpan.FromMilliseconds(700))).ToArray();
        return catalogEntries;
    }

    private ResourceEntry CreateCatalogEntry(FileEntry entry, HashService names, bool allowTypeProbe)
    {
        var unresolved = false;
        var first = archive!.Index.FileSegments[(int)entry.SegmentsStart];
        if (entry.Extension == ".bin")
        {
            var guessed = names.GetGuessedExtension(entry.Key);
            if (guessed is null)
            {
                if (!allowTypeProbe) unresolved = true;
                else (guessed, unresolved) = GuessFileType(first);
            }
            if (guessed is not null) entry.GuessedExtension = guessed;
        }
        var size = (long)first.Size;
        for (var i = entry.SegmentsStart + 1; i < entry.SegmentsEnd; i++)
            size += archive.Index.FileSegments[(int)i].ZSize;
        return new(entry.Key, entry.NameOrHash, size, entry.Extension, unresolved);
    }

    // Signatures and CR2W root-name offset from pinned ArchiveReader.GuessFileType.
    private (string? Extension, bool Unresolved) GuessFileType(FileSegment segment)
    {
        const int probeLength = 1024;
        Span<byte> probe = stackalloc byte[probeLength];
        var count = (int)Math.Min(segment.Size, probeLength);
        try
        {
            if (segment.Size == segment.ZSize)
            {
                ArchivePreflight.CheckRange(segment.Offset, segment.ZSize, (ulong)source!.Length);
                source.Position = checked((long)segment.Offset);
                source.ReadExactly(probe[..count]);
            }
            else
            {
                if (segment.Size > 4 * 1024 * 1024 || segment.ZSize > 4 * 1024 * 1024) return (null, true);
                using var decoded = new BoundedMemoryStream((int)segment.Size);
                ArchivePreflight.CopySegment(source!, decoded, segment.Offset, segment.ZSize, segment.Size, decompress: true);
                decoded.Position = 0;
                decoded.ReadExactly(probe[..count]);
            }
            if (count < 4) return (null, false);
            var signature = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(probe);
            switch (signature)
            {
                case 0x44484B42: return (".bnk", false);
                case 0x6A32424B: return (".bk2", false);
                case 0x46464952: return (".wem", false);
                case CR2WFile.MAGIC:
                    if (count <= 0xA1) return (null, true);
                    var name = probe[0xA1..count];
                    var end = name.IndexOf((byte)0);
                    if (end < 0) return (null, true);
                    var extensions = FileTypeHelper.GetFileExtensionsFromRootName(System.Text.Encoding.UTF8.GetString(name[..end]));
                    return (extensions.Length == 0 ? null : "." + extensions[0], false);
                default: return (null, false);
            }
        }
        catch (Exception error) when (error is InvalidDataException or IOException)
        {
            return (null, true);
        }
    }

    public SegmentDigest DigestSegment(string path, ulong hash, int offset, bool decompress)
    {
        EnsureOpen(path);
        if (!archive!.Index.FileEntries.TryGetValue(hash, out var entry) || offset < 0 || (uint)offset >= entry.SegmentsEnd - entry.SegmentsStart)
            throw new InvalidDataException("The resource segment was not found.");
        var segment = archive.Index.FileSegments[(int)(entry.SegmentsStart + offset)];
        using var algorithm = System.Security.Cryptography.SHA256.Create();
        using var output = new System.Security.Cryptography.CryptoStream(Stream.Null, algorithm,
            System.Security.Cryptography.CryptoStreamMode.Write);
        ArchivePreflight.CopySegment(source!, output, segment.Offset, segment.ZSize, segment.Size, decompress);
        output.FlushFinalBlock();
        return new(decompress ? segment.Size : segment.ZSize, Convert.ToHexString(algorithm.Hash!));
    }

    public void OpenForDocument(string path, Action<string, double>? measure = null)
    {
        var at = Stopwatch.GetTimestamp();
        EnsureOpen(path);
        measure?.Invoke("archive", Stopwatch.GetElapsedTime(at).TotalMilliseconds);
        at = Stopwatch.GetTimestamp();
        Hashes.Load();
        measure?.Invoke("dictionaries", Stopwatch.GetElapsedTime(at).TotalMilliseconds);
    }

    public ResourceDocument Read(ulong hash)
    {
        var (file, summary) = Parse(hash, snapshot: true);
        using (file) return summary;
    }

    public OpenedDocument OpenDocument(Guid id, ulong hash, int limit, Action<string, double>? measure = null)
    {
        if (id == Guid.Empty || documents.ContainsKey(id)) throw new InvalidDataException("Invalid or duplicate document ID.");
        if (documents.Count >= 8) throw new InvalidOperationException("Eight documents are open. Close one to continue.");
        var (file, summary) = Parse(hash, snapshot: false, measure);
        var document = new LazyDocument(file, summary, Hashes.GetGuessedExtension);
        try
        {
            var at = Stopwatch.GetTimestamp();
            var root = document.Page("root", 0, limit);
            var opened = new OpenedDocument(id, summary, root);
            EnsurePageBound(opened);
            measure?.Invoke("root", Stopwatch.GetElapsedTime(at).TotalMilliseconds);
            documents.Add(id, document);
            return opened;
        }
        catch { document.Dispose(); throw; }
    }

    public DocumentPage GetDocumentPage(Guid id, string node, int offset, int limit)
    {
        if (!documents.TryGetValue(id, out var document)) throw new InvalidDataException("The document is closed or expired.");
        var page = document.Page(node, offset, limit);
        EnsurePageBound(page);
        return page;
    }

    public PropertySearchResult SearchDocument(Guid id, string query)
    {
        if (!documents.TryGetValue(id, out var document))
            throw new InvalidDataException("The document is closed or expired.");
        return document.Search(query);
    }

    public void CloseDocument(Guid id)
    {
        if (!documents.Remove(id, out var document)) throw new InvalidDataException("The document is closed or expired.");
        document.Dispose();
    }

    private static void EnsurePageBound<T>(T response)
    {
        if (System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(response).Length > 1024 * 1024)
            throw new InvalidDataException("The document response exceeds 1 MiB. Request a smaller page.");
    }

    public static ulong HashDependencyOperand(string operand)
    {
        if (operand.Length > 1024) throw new InvalidDataException("The dependency operand is too long.");
        if (ulong.TryParse(operand, NumberStyles.None, CultureInfo.InvariantCulture, out var hash) && hash != 0)
            return hash;
        var path = ResourcePath.SanitizePath(operand);
        if (path.Length == 0 || path.Contains(':') || path.Split('\\').Any(part => part is "." or "..") ||
            path.All(char.IsAsciiDigit) || path.Any(char.IsControl))
            throw new InvalidDataException("Enter a depot path or a nonzero decimal resource hash.");
        return ((ResourcePath)path).GetRedHash();
    }

    private void PrepareDependencies(string path)
    {
        EnsureOpen(path);
        Hashes.LoadArchiveNames();
        // The pinned readers can register runtime NodeRef aliases while parsing strings.
        // Install the native aliases before first insertion, including in embedded buffers.
        Hashes.LoadNodeRefs();
    }

    public DependencyImports ReadDependencies(string path, ulong hash)
    {
        PrepareDependencies(path);
        return ReadDependencyImports(hash);
    }

    private DependencyImports ReadDependencyImports(ulong hash)
    {
        if (!archive!.Index.FileEntries.TryGetValue(hash, out var entry))
            throw new InvalidDataException("The dependency source was not found in the assigned archive.");

        var segment = archive.Index.FileSegments[(int)entry.SegmentsStart];
        if (segment.Size == segment.ZSize)
        {
            if (segment.Size < sizeof(uint)) return new([], false);
            Span<byte> magic = stackalloc byte[4];
            source!.Position = checked((long)segment.Offset);
            source.ReadExactly(magic);
            if (System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(magic) != CR2WFile.MAGIC)
                return new([], false);
        }
        using var memory = Extract(entry);
        if (memory.Length < sizeof(uint)) return new([], false);
        // With no buffer table every declared dependency is in the file import table.
        // Avoid constructing unrelated RED object graphs for that proven case.
        using (var headerReader = new CR2WReader(memory, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            var headerStatus = headerReader.ReadFileInfo(out var header);
            if (headerStatus == EFileReadErrorCodes.NoCr2w) return new([], false);
            if (headerStatus != EFileReadErrorCodes.NoError || header is null)
                throw new InvalidDataException($"Could not read resource imports: {headerStatus}.");
            if (header.BufferInfo.Length == 0)
            {
                var imports = header.GetImports().Where(path => path.GetRedHash() != 0)
                    .DistinctBy(path => path.GetRedHash()).Take(4097).ToArray();
                var remainingText = 128 * 1024;
                var paths = imports.Take(4096).Select(path =>
                {
                    var text = path.GetResolvedText();
                    if (text is null || text.Length > 512 || text.Length > remainingText)
                        text = path.GetRedHash().ToString(CultureInfo.InvariantCulture);
                    remainingText -= text.Length;
                    return new ImportMetadata(path.GetRedHash(), text);
                }).ToArray();
                return new(paths, imports.Length > 4096);
            }
        }
        memory.Position = 0;
        using var reader = new CR2WReader(memory) { CollectData = true };
        var recovered = false;
        reader.ParsingError += error =>
        {
            recovered = true;
            return TypeGlobal.OnParsingError(error);
        };
        var status = reader.ReadFile(out var file, true);
        using (file)
        {
            if (status == EFileReadErrorCodes.NoCr2w) return new([], false);
            if (status != EFileReadErrorCodes.NoError || file is null)
                throw new InvalidDataException($"Could not read resource imports: {status}.");

            var imports = new Dictionary<ulong, ImportMetadata>();
            var textBudget = 128 * 1024;
            var pending = new Stack<DataCollection>();
            pending.Push(reader.DataCollection);
            while (pending.TryPop(out var data))
            {
                foreach (var text in data.RawImportList) Add((ResourcePath)text);
                foreach (var target in data.RawImportHashList) Add((ResourcePath)target);
                if (data.Buffers is not null)
                    foreach (var buffer in data.Buffers) pending.Push(buffer);
            }
            // The file table also preserves paths from imports with no corresponding property reference.
            foreach (var target in file.Info.GetImports()) Add(target);
            return new(imports.Values.ToArray(), recovered);

            void Add(ResourcePath target)
            {
                var key = target.GetRedHash();
                if (key == 0 || imports.ContainsKey(key)) return;
                var name = target.GetResolvedText() ?? key.ToString(CultureInfo.InvariantCulture);
                if (imports.Count == 4096)
                {
                    recovered = true;
                    return;
                }
                if (name.Length > 512 || name.Length > textBudget)
                    name = key.ToString(CultureInfo.InvariantCulture);
                textBudget -= name.Length;
                imports.Add(key, new(key, name));
            }
        }
    }

    public RelationshipBatch ReadRelationshipBatch(string path, int offset, int limit)
    {
        PrepareDependencies(path);
        var entries = GetCatalogEntries();
        if (offset < 0 || offset > entries.Length || limit is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(offset));
        var start = Stopwatch.StartNew();
        var rows = new List<RelationshipBatchRow>();
        var edges = 0;
        var current = offset;
        while (current < entries.Length && rows.Count < limit &&
            (rows.Count == 0 || start.Elapsed < TimeSpan.FromSeconds(4)))
        {
            var hash = entries[current].Hash;
            DependencyImports imports;
            try { imports = ReadDependencyImports(hash); }
            catch (OutOfMemoryException)
            {
                rows.Add(new(hash, [], true));
                return new(offset, current + 1, entries.Length, rows, RestartRequired: true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            { imports = new([], true); }
            if (edges + imports.Entries.Count > DependencyIndex.MaxEdges) break;
            var targets = imports.Entries.Select(import => import.Hash).ToArray();
            rows.Add(new(hash, targets, imports.Partial));
            edges += targets.Length;
            current++;
        }
        return new(offset, current, entries.Length, rows);
    }

    public DependencyIndex BuildDependencyIndex(string path)
    {
        PrepareDependencies(path);
        var watch = Stopwatch.StartNew();
        var rows = new List<DependencyRow>();
        var entries = archive!.Index.FileEntries;
        var examined = 0;
        var scanned = 0;
        var edges = 0;
        var skipped = 0;
        var bytes = 0L;
        string? limit = null;
        foreach (var (hash, entry) in entries)
        {
            if (watch.Elapsed >= TimeSpan.FromSeconds(4) || examined == DependencyIndex.MaxScanned)
            {
                limit = "The archive scan reached its time or resource limit.";
                break;
            }
            examined++;
            var size = ResourceSize(entry);
            if (size > 8 * 1024 * 1024)
            {
                skipped++;
                continue;
            }
            if (bytes + size > 64 * 1024 * 1024)
            {
                limit = "The archive scan reached its input budget.";
                break;
            }
            bytes += size;
            DependencyImports imports;
            try { imports = ReadDependencyImports(hash); }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                skipped++;
                continue;
            }
            var targets = imports.Entries.Select(import => import.Hash).ToArray();
            if (edges + targets.Length > DependencyIndex.MaxEdges)
            {
                limit = "The archive scan reached its dependency edge budget.";
                break;
            }
            edges += targets.Length;
            scanned++;
            if (imports.Partial) skipped++;
            if (targets.Length > 0) rows.Add(new(hash, targets));
        }
        if (skipped > 0)
            limit = $"{limit} {skipped} resources could not be fully indexed.".Trim();
        return new(DependencyIndex.CurrentVersion, rows, scanned, entries.Count, limit);
    }

    private long ResourceSize(FileEntry entry)
    {
        var total = 0L;
        for (var index = entry.SegmentsStart; index < entry.SegmentsEnd; index++)
        {
            var segment = archive!.Index.FileSegments[(int)index];
            total += Math.Max(segment.Size, segment.ZSize);
        }
        return total;
    }

    private BoundedMemoryStream Extract(FileEntry entry)
    {
        if (ResourceSize(entry) > ArchivePreflight.MaxResourceBytes)
            throw new InvalidDataException("The resource exceeds the 64 MiB limit.");
        var memory = new BoundedMemoryStream(ArchivePreflight.MaxResourceBytes);
        try
        {
            for (var i = entry.SegmentsStart; i < entry.SegmentsEnd; i++)
            {
                var segment = archive!.Index.FileSegments[(int)i];
                ArchivePreflight.CopySegment(source!, memory, segment.Offset, segment.ZSize, segment.Size, i == entry.SegmentsStart);
            }
            memory.Position = 0;
            return memory;
        }
        catch
        {
            memory.Dispose();
            throw;
        }
    }

    private (CR2WFile File, ResourceDocument Summary) Parse(ulong hash, bool snapshot, Action<string, double>? measure = null)
    {
        if (archive is null || !archive.Index.FileEntries.TryGetValue(hash, out var entry)) throw new InvalidDataException("The resource was not found in the open archive.");
        var at = Stopwatch.GetTimestamp();
        using var memory = Extract(entry);
        measure?.Invoke("extract", Stopwatch.GetElapsedTime(at).TotalMilliseconds);
        at = Stopwatch.GetTimestamp();
        if (memory.Length < 8) throw new InvalidDataException("The resource is too short to contain a CR2W header.");
        memory.Position = 0; using (var header = new BinaryReader(memory, System.Text.Encoding.UTF8, true))
        {
            if (header.ReadUInt32() != CR2WFile.MAGIC) throw new InvalidDataException("Unsupported inspection: this resource is not a CR2W document.");
            var version = header.ReadUInt32(); if (version < 163 || version > 195) throw new InvalidDataException($"CR2W version {version} is not supported.");
        }
        memory.Position = 0; using var reader = new CR2WReader(memory);
        var events = 0; var diagnostics = new List<string>();
        reader.ParsingError += e =>
        {
            events++; var handled = TypeGlobal.OnParsingError(e);
            if (diagnostics.Count < 20) diagnostics.Add($"{e.GetType().Name}: {(handled ? "handled by an original rule" : "unhandled")}"); return handled;
        };
        var code = reader.ReadFile(out var file, true);
        measure?.Invoke("decode", Stopwatch.GetElapsedTime(at).TotalMilliseconds);
        try
        {
            if (code != EFileReadErrorCodes.NoError || file?.RootChunk is null) throw new InvalidDataException($"Could not read CR2W: {code}.");
            if (events > 20) diagnostics.Add($"Total parser events: {events}.");
            var properties = snapshot ? new PropertyProjection(Hashes.GetGuessedExtension).Project("Root", file.RootChunk).Children : [];
            var hierarchy = new List<string>();
            for (var type = file.RootChunk.GetType(); type is not null && typeof(RedBaseClass).IsAssignableFrom(type); type = type.BaseType) hierarchy.Add(type.Name);
            var buffers = file.Info.BufferInfo.Take(1024).Select(b => new BufferMetadata(b.index, b.flags, b.memSize, b.diskSize, b.offset)).ToArray();
            var modelImports = file.GetImports();
            var importPaths = modelImports.Concat(file.Info.GetImports()).Where(p => p.GetRedHash() != 0)
                .DistinctBy(p => p.GetRedHash()).Take(4097).ToArray();
            var imports = importPaths.Take(4096)
                .Select(p => new ImportMetadata(p.GetRedHash(), p.GetResolvedText() ?? p.GetRedHash().ToString())).ToArray();
            var verified = 0;
            foreach (var node in Walk(properties).Where(p => p.Children.Count == 0 && p.Metadata is not null && p.Kind is PropertyKind.Scalar or PropertyKind.Enum).Take(8))
            {
                try { if (node.Metadata?.ReaderPath is { } path && file.GetFromXPath(path).Item1) verified++; }
                catch (Exception) { diagnostics.Add("The original GetFromXPath could not resolve one of the displayed paths."); }
            }
            var metadata = new Cr2wMetadata(file.MetaData.Version, file.MetaData.BuildVersion, hierarchy, buffers, imports, verified,
                modelImports.Count(p => p.GetRedHash() == 0), file.Info.ImportInfo.Length, importPaths.Length > 4096);
            return (file, new ResourceDocument(entry.NameOrHash, file.RootChunk.GetType().Name, properties, diagnostics, file.GetBuffers().Count, modelImports.Count, metadata));
        }
        catch { file?.Dispose(); throw; }
    }
    private static IEnumerable<PropertyNode> Walk(IEnumerable<PropertyNode> nodes) => nodes.SelectMany(n => new[] { n }.Concat(Walk(n.Children)));
    public void Dispose() { foreach (var document in documents.Values) document.Dispose(); documents.Clear(); archive?.Dispose(); source?.Dispose(); source = null; archive = null; catalogEntries = null; listing = null; catalog = null; openedPath = null; }
    private sealed class BoundedMemoryStream(int limit) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
        public override void WriteByte(byte value) { Check(1); base.WriteByte(value); }
        private void Check(int size) { if (size < 0 || Position > limit - size) throw new InvalidDataException("The resource extraction limit was exceeded."); }
    }
}
