using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using WolvenKit.Application;

namespace WolvenKit.Relationships;

public sealed partial class RelationshipSnapshotStore : IRelationshipSnapshots
{
    private const long MaxDatabaseBytes = 1024L * 1024 * 1024;
    private const string Published = "resources";
    private const string Local = "live";
    private readonly string root;
    private readonly byte[] key;
    private readonly SemaphoreSlim writes = new(1, 1);
    private readonly Dictionary<string, Queue<(string Path, string Stamp)>> ownedPublications = new();
    private readonly Dictionary<string, (string Stamp, string Seal)> verified = new();

    public RelationshipSnapshotStore(string directory, ReadOnlySpan<byte> applicationKey)
    {
        if (applicationKey.Length != 32) throw new ArgumentException("The snapshot key must be 32 bytes.", nameof(applicationKey));
        root = Path.GetFullPath(directory);
        key = HMACSHA256.HashData(applicationKey, "WolvenKit A05 relationship snapshots v1"u8);
    }

    public const string ResourcesVersion = "2.3.0";
    private const long PublishedDatabaseBytes = 437_616_640;
    private const string PublishedDatabaseSha = "53C79A6FAFEA391E4B2A80789B14AA4F432B81037088251560B00BBCB85CF637";
    private const long PublishedZipBytes = 88_370_307;
    private const string PublishedZipSha = "38B1DA698F9D381F1FD57DDF08B6762D5A2DD038D6AD2E719D0D4A6728C996ED";
    private static readonly Uri Release = new("https://github.com/WolvenKit/Wolvenkit-Resources/releases/download/2.3.0/resourcesV2-2.3.0.zip");

    public Task ImportPublishedAsync(string path, CancellationToken token) => PublishAsync(Published, async (destination, cancel) =>
    {
        await using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.Asynchronous))
        {
            if (input.Length != PublishedDatabaseBytes)
                throw new InvalidDataException("Select the exact decoded WolvenKit Resources 2.3.0 red.db.");
            await CopyAndCheckAsync(input, destination, PublishedDatabaseBytes, PublishedDatabaseSha, cancel);
        }
        using var database = RelationshipDatabase.Connect(destination, writable: true);
        database.Run(cancel, () =>
        {
            database.PrepareSchema();
            database.Validate();
            return true;
        });
    }, token);

    public async Task<string> DownloadPublishedAsync(HttpClient client, CancellationToken token)
    {
        EnsureRoot();
        var destination = Path.Combine(root, $"resourcesV2-{ResourcesVersion}.zip");
        if (File.Exists(destination))
        {
            if ((File.GetAttributes(destination) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The cached Resources ZIP cannot be a symbolic link.");
            using var previous = File.OpenRead(destination);
            if (previous.Length == PublishedZipBytes &&
                Convert.ToHexString(await SHA256.HashDataAsync(previous, token)) == PublishedZipSha) return destination;
            previous.Dispose();
            File.Move(destination, destination + ".rejected-" + Guid.NewGuid().ToString("N"));
        }
        var temporary = Path.Combine(root, Guid.NewGuid().ToString("N") + ".download");
        try
        {
            using var response = await client.GetAsync(Release, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is { } length && length != PublishedZipBytes)
                throw new InvalidDataException("Unexpected Resources download size.");
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            await CopyAndCheckAsync(stream, temporary, PublishedZipBytes, PublishedZipSha, token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination);
            return destination;
        }
        finally { File.Delete(temporary); }
    }

    public Task PublishLocalAsync(Func<RelationshipDatabase, CancellationToken, Task> generate, CancellationToken token) =>
        PublishAsync(Local, async (path, cancel) =>
        {
            var copied = await CopyLocalAsync(path, cancel);
            using var database = copied ? RelationshipDatabase.Connect(path, writable: true) : RelationshipDatabase.Create(path);
            await generate(database, cancel);
            database.Run(cancel, () => { database.Validate(); return true; });
        }, token);

    private async Task<bool> CopyLocalAsync(string target, CancellationToken token)
    {
        var pointer = Path.Combine(root, Local + ".json");
        var manifest = ReadPublicationPointer(pointer);
        if (manifest is null) return false;
        var path = Path.Combine(root, manifest.Id + ".db");
        if (Stamp(path) is null) { PreserveBrokenPointer(pointer); return false; }
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.Asynchronous);
        if (input.Length is <= 0 or > MaxDatabaseBytes) { PreserveBrokenPointer(pointer); return false; }
        using (var authentication = CreateSeal(Local, manifest.Id))
        {
            await ConsumeAsync(input, null, authentication, input.Length, token);
            if (!CryptographicOperations.FixedTimeEquals(authentication.GetHashAndReset(), Convert.FromHexString(manifest.Seal)))
            { PreserveBrokenPointer(pointer); return false; }
        }
        input.Position = 0;
        using var hmac = CreateSeal(Local, manifest.Id);
        await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, FileOptions.Asynchronous);
        await ConsumeAsync(input, output, hmac, input.Length, token);
        if (!CryptographicOperations.FixedTimeEquals(hmac.GetHashAndReset(), Convert.FromHexString(manifest.Seal)))
            throw new InvalidDataException("The existing local relationship snapshot failed authentication.");
        output.Flush(flushToDisk: true);
        return true;
    }

    private async Task PublishAsync(string slot, Func<string, CancellationToken, Task> prepare, CancellationToken token)
    {
        await writes.WaitAsync(token);
        try
        {
            await Task.Run(async () =>
            {
                EnsureRoot();
                var id = Guid.NewGuid().ToString("N");
                var stage = Path.Combine(root, id + ".stage");
                var pointer = Path.Combine(root, slot + ".json");
                var proposed = Path.Combine(root, id + ".json.tmp");
                var published = Path.Combine(root, id + ".db");
                var committed = false;
                try
                {
                    await prepare(stage, token);
                    using (var data = new FileStream(stage, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                        data.Flush(flushToDisk: true);
                    var seal = await SealAsync(stage, slot, id, token);
                    var manifest = new Manifest(id, seal);
                    using (var stream = new FileStream(proposed, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        JsonSerializer.Serialize(stream, manifest);
                        stream.Flush(flushToDisk: true);
                    }
                    token.ThrowIfCancellationRequested();
                    File.Move(stage, published);
                    var previous = ReadPublicationPointer(pointer);
                    if (previous is not null)
                    {
                        try { using var old = await OpenSlotAsync(slot, token); }
                        catch (InvalidDataException) { PreserveBrokenPointer(pointer); previous = null; }
                    }
                    if (previous is not null)
                    {
                        var recovery = Path.Combine(root, id + ".recovery.tmp");
                        try
                        {
                            using (var output = new FileStream(recovery, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            {
                                JsonSerializer.Serialize(output, previous);
                                output.Flush(flushToDisk: true);
                            }
                            File.Move(recovery, Path.Combine(root, slot + ".previous.json"), overwrite: true);
                        }
                        finally { TryRemove(recovery); }
                    }
                    File.Move(proposed, pointer, overwrite: true);
                    committed = true;
                    if (RelationshipArchive.LocalFileVersion(published) is { } publishedStamp)
                    {
                        if (!ownedPublications.TryGetValue(slot, out var files))
                            ownedPublications.Add(slot, files = new());
                        files.Enqueue((published, publishedStamp));
                        TrimOwnedPublications(slot, files);
                    }
                }
                finally
                {
                    TryRemove(stage);
                    TryRemove(stage + "-journal");
                    TryRemove(stage + "-wal");
                    TryRemove(stage + "-shm");
                    TryRemove(proposed);
                    if (!committed) TryRemove(published);
                }
            }, token);
        }
        finally { writes.Release(); }
    }

    public Task<IRelationshipSnapshot?> OpenAsync(CancellationToken token, bool includePublished = true) => Task.Run(async () =>
    {
        Diagnostic = null;
        var local = await TryOpenSlotAsync(Local, token);
        try
        {
            var history = includePublished ? await TryOpenSlotAsync(Published, token) : null;
            return local is null && history is null ? null : (IRelationshipSnapshot)new Reader(local, history);
        }
        catch { local?.Dispose(); throw; }
    }, token);

    private async Task<RelationshipDatabase?> TryOpenSlotAsync(string slot, CancellationToken token)
    {
        try { return await OpenSlotAsync(slot, token); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Diagnostic = Status = $"{slot} relationship data unavailable: {error.Message}. Restore the previous version or rebuild.";
            return null;
        }
    }

    public string? Diagnostic { get; private set; }
    public string? RecoveryNotice { get; private set; }

    public string Status { get; private set; } = "Relationship data has not been checked.";

    public async Task RestorePreviousAsync(CancellationToken token)
    {
        await writes.WaitAsync(token);
        try
        {
            await Task.Run(async () =>
            {
                EnsureRoot();
                var restored = 0;
                foreach (var slot in new[] { Published, Local })
                {
                    var pointer = Path.Combine(root, slot + ".previous.json");
                    try
                    {
                        if (ReadPointer(pointer) is not { } previous) continue;
                        var path = Path.Combine(root, previous.Id + ".db");
                        if (Stamp(path) is null || !CryptographicOperations.FixedTimeEquals(
                            Convert.FromHexString(await SealAsync(path, slot, previous.Id, token)), Convert.FromHexString(previous.Seal)))
                            throw new InvalidDataException("The previous relationship database failed authentication.");
                        using (var database = RelationshipDatabase.Open(path))
                            database.Run(token, () => { database.Validate(); return true; });
                        var stage = Path.Combine(root, Guid.NewGuid().ToString("N") + ".restore");
                        try
                        {
                            using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            {
                                JsonSerializer.Serialize(output, previous);
                                output.Flush(flushToDisk: true);
                            }
                            token.ThrowIfCancellationRequested();
                            File.Move(stage, Path.Combine(root, slot + ".json"), overwrite: true);
                            restored++;
                        }
                        finally { TryRemove(stage); }
                    }
                    catch (OperationCanceledException) when (restored == 0) { throw; }
                    catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or SqliteException or OperationCanceledException)
                    {
                        Status = $"Restored {restored} relationship products. Recovery of {slot} from {pointer} failed. {error.Message}";
                        throw new IOException(Status, error);
                    }
                }
                Status = restored == 0 ? "No previous relationship database is available." : $"Restored {restored} previous relationship products.";
            }, token);
        }
        finally { writes.Release(); }
    }

    private async Task<RelationshipDatabase?> OpenSlotAsync(string slot, CancellationToken token)
    {
        var manifest = ReadPointer(Path.Combine(root, slot + ".json"));
        if (manifest is null) return null;
        var path = Path.Combine(root, manifest.Id + ".db");
        var stamp = Stamp(path);
        if (stamp is null) throw new InvalidDataException("Prepared relationship database is unavailable.");
        bool alreadyVerified;
        lock (verified) alreadyVerified = RelationshipArchive.LocalFileVersion(path) is not null &&
            verified.TryGetValue(slot, out var cached) && cached == (stamp, manifest.Seal);
        if (!alreadyVerified)
        {
            var seal = await SealAsync(path, slot, manifest.Id, token);
            if (Stamp(path) != stamp || !CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(seal), Convert.FromHexString(manifest.Seal)))
                throw new InvalidDataException("Prepared relationship database failed authentication.");
            lock (verified) verified[slot] = (stamp, seal);
        }
        token.ThrowIfCancellationRequested();
        if (File.Exists(path + "-wal") || File.Exists(path + "-shm"))
            throw new InvalidDataException("Unexpected SQLite sidecar for the relationship snapshot.");
        RelationshipDatabase database;
        try { database = RelationshipDatabase.Open(path); }
        catch (SqliteException ex) { throw new InvalidDataException("Prepared relationship database could not be opened.", ex); }
        if (Stamp(path) == stamp) return database;
        database.Dispose();
        throw new InvalidDataException("The relationship database changed while opening.");
    }

    private async Task<string> SealAsync(string path, string slot, string id, CancellationToken token)
    {
        using var hmac = CreateSeal(slot, id);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.Asynchronous);
        if (stream.Length is <= 0 or > MaxDatabaseBytes) throw new InvalidDataException("Relationship database size is outside the supported range.");
        await ConsumeAsync(stream, null, hmac, stream.Length, token);
        return Convert.ToHexString(hmac.GetHashAndReset());
    }

    private IncrementalHash CreateSeal(string slot, string id)
    {
        var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        hmac.AppendData(Encoding.ASCII.GetBytes($"wk-a05-v{RelationshipDatabase.Format}:{slot}:{id}:"));
        return hmac;
    }

    private static async Task CopyAndCheckAsync(Stream source, string target, long size, string expected, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, FileOptions.Asynchronous);
        await ConsumeAsync(source, output, hash, size, token);
        if (Convert.ToHexString(hash.GetHashAndReset()) != expected)
            throw new InvalidDataException("WolvenKit Resources SHA-256 does not match the pinned release.");
        output.Flush(flushToDisk: true);
    }

    private static async Task ConsumeAsync(Stream input, Stream? output, IncrementalHash hash, long bytes, CancellationToken token)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(131072);
        try
        {
            var remaining = bytes;
            while (remaining > 0)
            {
                var count = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), token);
                if (count == 0) throw new InvalidDataException("The relationship data is truncated.");
                remaining -= count;
                hash.AppendData(buffer, 0, count);
                if (output is not null) await output.WriteAsync(buffer.AsMemory(0, count), token);
            }
            if (await input.ReadAsync(buffer.AsMemory(0, 1), token) != 0)
                throw new InvalidDataException("Relationship data exceeds the expected size.");
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private void EnsureRoot()
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(root);
        else Directory.CreateDirectory(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        CheckRoot();
    }

    private void CheckRoot()
    {
        if ((new DirectoryInfo(root).Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Relationship storage cannot be a link or reparse point.");
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(root) & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0)
            throw new InvalidDataException("Relationship storage must be writable only by the current user.");
    }

    private Manifest? ReadPublicationPointer(string path)
    {
        try { return ReadPointer(path); }
        catch (InvalidDataException)
        {
            PreserveBrokenPointer(path);
            return null;
        }
    }

    private void PreserveBrokenPointer(string path)
    {
        var recovery = path + ".rejected-" + Guid.NewGuid().ToString("N");
        File.Move(path, recovery);
        RecoveryNotice = Status = "Damaged relationship data was preserved. Recovery manifest: " + recovery;
    }

    private void TrimOwnedPublications(string slot, Queue<(string Path, string Stamp)> files)
    {
        Manifest? recovery;
        try { recovery = ReadPointer(Path.Combine(root, slot + ".previous.json")); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { return; }
        while (files.Count > 2)
        {
            var obsolete = files.Peek();
            if (Path.GetFileNameWithoutExtension(obsolete.Path) == recovery?.Id) return;
            files.Dequeue();
            if (RelationshipArchive.LocalFileVersion(obsolete.Path) == obsolete.Stamp) TryRemove(obsolete.Path);
        }
    }

    private Manifest? ReadPointer(string path)
    {
        if (!File.Exists(path)) return null;
        CheckRoot();
        var file = new FileInfo(path);
        if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Relationship manifest cannot be a link.");
        using var stream = file.OpenRead();
        if (stream.Length is <= 0 or > 1024)
            throw new InvalidDataException("Invalid relationship manifest length.");
        try
        {
            var manifest = JsonSerializer.Deserialize<Manifest>(stream);
            if (manifest is null || !Guid.TryParseExact(manifest.Id, "N", out _) ||
                manifest.Seal is not { Length: 64 } || !manifest.Seal.All(Uri.IsHexDigit))
                throw new InvalidDataException("Invalid relationship manifest.");
            return manifest;
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid relationship manifest.", ex); }
    }

    private static string? Stamp(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0) return null;
        return RelationshipArchive.LocalFileVersion(path) ??
            FormattableString.Invariant($"{info.Length}:{info.LastWriteTimeUtc.Ticks}:{info.CreationTimeUtc.Ticks}");
    }

    private static void TryRemove(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed record Manifest(string Id, string Seal);
}
