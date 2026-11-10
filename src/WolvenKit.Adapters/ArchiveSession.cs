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
    public ArchiveSession(INativeCodecBackend? codec = null) => this.codec = codec ?? new MacKrakenBackend();
    private Archive? archive;
    private ArchiveListing? listing;
    private CatalogIndex? catalog;
    private string? openedPath;
    private static readonly Lazy<HashService> Names = new(() => new HashService(), LazyThreadSafetyMode.ExecutionAndPublication);
    public ArchiveListing Open(string path)
    {
        if (listing is not null) return listing;
        EnsureOpen(path);
        var entries = archive!.Index.FileEntries.Values.Select(e => new ResourceEntry(e.Key, e.NameOrHash, e.Size, e.Extension)).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        return listing = new(Path.GetFileName(path), entries);
    }
    public ArchivePage Query(string path, ArchiveQuery query)
    {
        EnsureOpen(path);
        catalog ??= new CatalogIndex(archive!.Index.FileEntries.Values.Select(e => new ResourceEntry(e.Key, e.NameOrHash, e.Size, e.Extension)), Path.GetFileName(path));
        return catalog.Query(query);
    }
    private void EnsureOpen(string path)
    {
        if (archive is not null)
        {
            if (openedPath != path) throw new InvalidOperationException("The worker can read only its assigned archive.");
            return;
        }
        ArchivePreflight.Validate(path); codec.EnsureInstalled();
        Archive? opened = null;
        try
        {
            var status = new ArchiveReader().ReadArchive(path, Names.Value, out opened);
            if (status != EFileReadErrorCodes.NoError) throw new InvalidDataException($"Could not read the archive: {status}.");
            archive = opened;
            openedPath = path;
        }
        catch { opened?.Dispose(); archive = null; throw; }
    }
    public ResourceDocument Read(ulong hash)
    {
        if (archive is null || !archive.Index.FileEntries.TryGetValue(hash, out var entry)) throw new InvalidDataException("The resource was not found in the open archive.");
        var total = archive.Index.FileSegments.Skip((int)entry.SegmentsStart).Take((int)(entry.SegmentsEnd - entry.SegmentsStart)).Sum(s => (long)Math.Max(s.Size, s.ZSize));
        if (total > ArchivePreflight.MaxResourceBytes) throw new InvalidDataException("The resource exceeds the 64 MiB limit.");
        using var memory = new BoundedMemoryStream(ArchivePreflight.MaxResourceBytes);
        archive.CopyFileToStream(memory, hash, false);
        if (memory.Length < 8) throw new InvalidDataException("The resource is too short to contain a CR2W header.");
        memory.Position = 0; using (var header = new BinaryReader(memory, System.Text.Encoding.UTF8, true))
        {
            if (header.ReadUInt32() != CR2WFile.MAGIC) throw new InvalidDataException("This resource is not CR2W. The inspector displays CR2W properties only.");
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
        if (code != EFileReadErrorCodes.NoError || file?.RootChunk is null) throw new InvalidDataException($"Could not read CR2W: {code}.");
        if (events > 20) diagnostics.Add($"Total parser events: {events}.");
        var root = new PropertyProjection().Project("Root", file.RootChunk);
        var hierarchy = new List<string>();
        for (var type = file.RootChunk.GetType(); type is not null && typeof(RedBaseClass).IsAssignableFrom(type); type = type.BaseType) hierarchy.Add(type.Name);
        var buffers = file.Info.BufferInfo.Take(1024).Select(b => new BufferMetadata(b.index, b.flags, b.memSize, b.diskSize, b.offset)).ToArray();
        var modelImports = file.GetImports();
        var imports = modelImports.Concat(file.Info.GetImports()).Where(p => p.GetRedHash() != 0).DistinctBy(p => p.GetRedHash()).Take(4096).Select(p => new ImportMetadata(p.GetRedHash(), p.GetResolvedText() ?? p.GetRedHash().ToString())).ToArray();
        var verified = 0;
        foreach (var node in Walk(root.Children).Where(p => p.Children.Count == 0 && p.Metadata is not null && p.Kind is PropertyKind.Scalar or PropertyKind.Enum).Take(8))
        {
            try { if (file.GetFromXPath(node.Metadata!.ReaderPath).Item1) verified++; }
            catch (Exception) { diagnostics.Add("The original GetFromXPath could not resolve one of the displayed paths."); }
        }
        var metadata = new Cr2wMetadata(file.MetaData.Version, file.MetaData.BuildVersion, hierarchy, buffers, imports, verified,
            modelImports.Count(p => p.GetRedHash() == 0), file.Info.ImportInfo.Length);
        var result = new ResourceDocument(entry.NameOrHash, file.RootChunk.GetType().Name, root.Children, diagnostics, file.GetBuffers().Count, modelImports.Count, metadata);
        file.Dispose(); return result;
    }
    private static IEnumerable<PropertyNode> Walk(IEnumerable<PropertyNode> nodes) => nodes.SelectMany(n => new[] { n }.Concat(Walk(n.Children)));
    public void Dispose() { archive?.Dispose(); archive = null; listing = null; catalog = null; openedPath = null; }
    private sealed class BoundedMemoryStream(int limit) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
        public override void WriteByte(byte value) { Check(1); base.WriteByte(value); }
        private void Check(int size) { if (size < 0 || Position > limit - size) throw new InvalidDataException("The resource extraction limit was exceeded."); }
    }
}
