using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using WolvenKit.Contracts;

namespace WolvenKit.Application;

/// <summary>Authenticated, disposable metadata snapshots. A snapshot never grants access to an archive.</summary>
public sealed class ArchiveProjectionStore
{
    private const int HeaderBytes = 40, TagBytes = 32, RowBytes = 21;
    private const int NameLimit = 4096, ExtensionLimit = 64;
    private const int FileLimit = 64 * 1024 * 1024, DiskLimit = 256 * 1024 * 1024;
    internal const long ProjectionBudget = 256L * 1024 * 1024;
    internal const int RowLimit = (int)(ProjectionBudget / 96);
    private const string Extension = ".wkprojection";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly string root;
    private readonly byte[] readerVersion;
    private readonly byte[] key;
    private readonly Action<string>? trace;

    public ArchiveProjectionStore(string root, string readerVersion, byte[] key, Action<string>? trace = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(readerVersion);
        if (key.Length != TagBytes) throw new ArgumentException("The projection authentication key must contain 32 bytes.", nameof(key));
        this.root = Path.GetFullPath(root);
        this.readerVersion = SHA256.HashData(Utf8.GetBytes(readerVersion));
        this.key = (byte[])key.Clone();
        this.trace = trace;
    }

    public (IReadOnlyList<ResourceEntry> Entries, long Bytes)? Load(string source, string version, long budget,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var result = Read(source, version, budget, token);
            trace?.Invoke(result is null ? "projection miss" : "projection hit");
            return result;
        }
        catch (Exception error) when (CacheFailure(error))
        {
            trace?.Invoke("projection miss " + error.GetType().Name);
            return null;
        }
    }

    private (IReadOnlyList<ResourceEntry> Entries, long Bytes)? Read(string source, string version, long budget,
        CancellationToken token)
    {
        if (!Directory.Exists(root) || File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint)) return null;
        var path = SnapshotPath(source);
        using var stream = ArchiveFileVersion.OpenLocalRegularFile(path);
        if (stream is null || stream.Length is < HeaderBytes + TagBytes or > FileLimit) return null;
        var signedLength = stream.Length - TagBytes;
        Span<byte> header = stackalloc byte[HeaderBytes];
        stream.ReadExactly(header);
        var identity = Binding(source, version);
        if (!TryReadHeader(header, identity, signedLength, budget, out var count)) return null;

        Span<byte> tag = stackalloc byte[TagBytes];
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        mac.AppendData(header);
        var buffer = new byte[32 * 1024];
        var remaining = signedLength - HeaderBytes;
        while (remaining != 0)
        {
            token.ThrowIfCancellationRequested();
            var part = buffer.AsSpan(0, (int)Math.Min(buffer.Length, remaining));
            stream.ReadExactly(part);
            mac.AppendData(part);
            remaining -= part.Length;
        }
        stream.ReadExactly(tag);
        Span<byte> actual = stackalloc byte[TagBytes];
        mac.GetHashAndReset(actual);
        if (!CryptographicOperations.FixedTimeEquals(tag, actual)) return null;

        stream.Position = 0;
        stream.ReadExactly(header);
        if (!TryReadHeader(header, identity, signedLength, budget, out var reread) || reread != count) return null;
        mac.AppendData(header);
        var entries = new ResourceEntry[count];
        var hashes = new HashSet<ulong>();
        long estimated = 0;
        Span<byte> fixedRow = stackalloc byte[RowBytes];
        for (var i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            if (signedLength - stream.Position < RowBytes) return null;
            stream.ReadExactly(fixedRow);
            var nameBytes = BinaryPrimitives.ReadUInt16LittleEndian(fixedRow[16..]);
            var extBytes = BinaryPrimitives.ReadUInt16LittleEndian(fixedRow[18..]);
            var flag = fixedRow[20];
            if (nameBytes is 0 or > NameLimit * 3 || extBytes > ExtensionLimit * 3 || flag > 1 ||
                signedLength - stream.Position < nameBytes + extBytes)
                return null;
            var strings = buffer.AsSpan(0, nameBytes + extBytes);
            stream.ReadExactly(strings);
            mac.AppendData(fixedRow);
            mac.AppendData(strings);
            var name = Utf8.GetString(strings[..nameBytes]);
            var extension = Utf8.GetString(strings[nameBytes..]);
            var row = new ResourceEntry(BinaryPrimitives.ReadUInt64LittleEndian(fixedRow), name,
                BinaryPrimitives.ReadInt64LittleEndian(fixedRow[8..]), extension, flag == 1);
            if (!TryAccount(row, hashes, budget, ref estimated)) return null;
            entries[i] = row;
        }
        mac.GetHashAndReset(actual);
        token.ThrowIfCancellationRequested();
        return stream.Position == signedLength && stream.Length == signedLength + TagBytes &&
            CryptographicOperations.FixedTimeEquals(tag, actual) ? (entries, estimated) : null;
    }

    public bool Save(string source, string version, IReadOnlyList<ResourceEntry> entries, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string? staging = null;
        try
        {
            if (entries.Count > RowLimit) return false;
            Directory.CreateDirectory(root);
            if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint)) return false;
            using var lease = new FileStream(Path.Combine(root, ".writer"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            // All writers hold the same lease until their staging file is renamed or removed.
            foreach (var leftover in Directory.EnumerateFiles(root, "*.staging").Take(4096))
                if (IsDigestFile(leftover, ".staging")) File.Delete(leftover);

            var files = Directory.EnumerateFiles(root, "*" + Extension).Where(path => IsDigestFile(path, Extension))
                .Take(4097).Select(path => new FileInfo(path)).OrderBy(file => file.LastWriteTimeUtc).ToArray();
            if (files.Length > 4096) return false;
            var used = files.Sum(file => file.Length);
            var hashes = new HashSet<ulong>();
            long estimated = 0;
            long length = HeaderBytes + TagBytes;
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                if (!TryAccount(entry, hashes, ProjectionBudget, ref estimated)) return false;
                length += RowBytes + Utf8.GetByteCount(entry.Name) + Utf8.GetByteCount(entry.Extension);
                if (length > FileLimit) return false;
            }
            var destination = SnapshotPath(source);
            foreach (var file in files)
            {
                if (used <= DiskLimit - length) break;
                token.ThrowIfCancellationRequested();
                if (file.FullName == destination) continue; // Keep the previous result until publication succeeds.
                used -= file.Length;
                file.Delete();
            }
            if (used > DiskLimit - length) return false;

            var temporary = Path.Combine(root, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) + ".staging");
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staging = temporary;
                Write(stream, Binding(source, version), entries, token);
                stream.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
            staging = null;
            trace?.Invoke("projection saved");
            return true;
        }
        catch (Exception error) when (CacheFailure(error))
        {
            trace?.Invoke("projection save skipped " + error.GetType().Name);
            return false;
        }
        finally
        {
            if (staging is not null)
            {
                try { File.Delete(staging); }
                catch (Exception error) when (CacheFailure(error)) { }
            }
        }
    }

    internal void Forget(string source)
    {
        try
        {
            if (Directory.Exists(root) && !File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
                File.Delete(SnapshotPath(source));
        }
        catch (Exception error) when (CacheFailure(error)) { }
    }

    private void Write(FileStream stream, byte[] identity, IReadOnlyList<ResourceEntry> entries, CancellationToken token)
    {
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        Span<byte> header = stackalloc byte[HeaderBytes];
        "WKP1"u8.CopyTo(header);
        identity.CopyTo(header[4..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[36..], entries.Count);
        Append(header);
        var buffer = new byte[RowBytes + 3 * (NameLimit + ExtensionLimit)];
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            var row = buffer.AsSpan();
            var nameLength = Utf8.GetBytes(entry.Name, row[RowBytes..]);
            var extensionLength = Utf8.GetBytes(entry.Extension, row[(RowBytes + nameLength)..]);
            BinaryPrimitives.WriteUInt64LittleEndian(row, entry.Hash);
            BinaryPrimitives.WriteInt64LittleEndian(row[8..], entry.Size);
            BinaryPrimitives.WriteUInt16LittleEndian(row[16..], (ushort)nameLength);
            BinaryPrimitives.WriteUInt16LittleEndian(row[18..], (ushort)extensionLength);
            row[20] = entry.TypeUnresolved ? (byte)1 : (byte)0;
            Append(row[..(RowBytes + nameLength + extensionLength)]);
        }
        Span<byte> tag = stackalloc byte[TagBytes];
        mac.GetHashAndReset(tag);
        stream.Write(tag);

        void Append(ReadOnlySpan<byte> bytes)
        {
            mac.AppendData(bytes);
            stream.Write(bytes);
        }
    }

    private static bool TryReadHeader(ReadOnlySpan<byte> header, byte[] identity, long signedLength, long budget, out int count)
    {
        count = BinaryPrimitives.ReadInt32LittleEndian(header[36..]);
        return header[..4].SequenceEqual("WKP1"u8) && header[4..36].SequenceEqual(identity) &&
            count is >= 0 and <= RowLimit && count <= budget / 96 &&
            count <= (signedLength - HeaderBytes) / (RowBytes + 1);
    }

    internal static bool TryAccount(ResourceEntry? entry, HashSet<ulong> hashes, long budget, ref long estimate)
    {
        if (entry is null || entry.Name is not { Length: > 0 and <= NameLimit } ||
            entry.Extension is not { Length: <= ExtensionLimit } || entry.Size < 0 || !hashes.Add(entry.Hash))
            return false;
        estimate += 96 + 2L * entry.Name.Length;
        return estimate <= budget;
    }

    private byte[] Binding(string source, string version)
    {
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(readerVersion);
        digest.AppendData(Utf8.GetBytes(source));
        digest.AppendData([0]);
        digest.AppendData(Utf8.GetBytes(version));
        return digest.GetHashAndReset();
    }

    private string SnapshotPath(string source) =>
        Path.Combine(root, Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(source))) + Extension);

    private static bool IsDigestFile(string path, string extension)
    {
        var name = Path.GetFileName(path);
        return name.Length == 64 + extension.Length && name.EndsWith(extension, StringComparison.Ordinal) &&
            name.AsSpan(0, 64).ToArray().All(char.IsAsciiHexDigit);
    }

    private static bool CacheFailure(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException or EncoderFallbackException;
}
