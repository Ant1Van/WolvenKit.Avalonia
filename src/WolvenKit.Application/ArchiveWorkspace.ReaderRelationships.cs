using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using WolvenKit.Contracts;
using WolvenKit.Core.Interfaces;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;

namespace WolvenKit.Application;

public sealed partial class ArchiveWorkspace
{
    private IGameArchive GetReaderArchive(string path)
    {
        var archive = readerArchives!.Archives.Lookup(path);
        return archive.HasValue ? archive.Value : throw new InvalidDataException("The selected archive is unavailable.");
    }

    private static ulong HashDependencyOperand(string operand)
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

    private static DependencyImports ReadDependencyImports(IGameFile entry)
    {
        if (entry is FileEntry fileEntry && fileEntry.Archive is Archive archive)
        {
            var segment = archive.Index.FileSegments[(int)fileEntry.SegmentsStart];
            if (segment.Size == segment.ZSize)
            {
                if (segment.Size < sizeof(uint)) return new([], false);
                using var stored = File.OpenRead(archive.ArchiveAbsolutePath);
                stored.Position = checked((long)segment.Offset);
                Span<byte> magic = stackalloc byte[sizeof(uint)];
                stored.ReadExactly(magic);
                if (BinaryPrimitives.ReadUInt32LittleEndian(magic) != CR2WFile.MAGIC)
                    return new([], false);
            }
        }

        using var memory = new MemoryStream();
        entry.Extract(memory);
        memory.Position = 0;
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

    private static DependencyIndex ReadDependencyIndex(IGameArchive archive, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        var rows = new List<DependencyRow>();
        var entries = archive.Files;
        var examined = 0;
        var scanned = 0;
        var edges = 0;
        var skipped = 0;
        var bytes = 0L;
        string? limit = null;
        foreach (var (hash, entry) in entries)
        {
            token.ThrowIfCancellationRequested();
            if (watch.Elapsed >= TimeSpan.FromSeconds(4) || examined == DependencyIndex.MaxScanned)
            {
                limit = "The archive scan reached its time or resource limit.";
                break;
            }
            examined++;
            var size = entry is FileEntry fileEntry && fileEntry.Archive is Archive redArchive
                ? ResourceSize(fileEntry, redArchive) : entry.Size;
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
            try { imports = ReadDependencyImports(entry); }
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

    private static long ResourceSize(FileEntry entry, Archive archive)
    {
        var total = 0L;
        for (var index = entry.SegmentsStart; index < entry.SegmentsEnd; index++)
        {
            var segment = archive.Index.FileSegments[(int)index];
            total += Math.Max(segment.Size, segment.ZSize);
        }
        return total;
    }
}
