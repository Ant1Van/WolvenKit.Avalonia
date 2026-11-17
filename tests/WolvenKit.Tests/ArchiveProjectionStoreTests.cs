using WolvenKit.Application;
using WolvenKit.Contracts;
using Xunit;

namespace WolvenKit.Tests;

public sealed class ArchiveProjectionStoreTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("wk-projection-").FullName;
    private static readonly byte[] Key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
    private static readonly ResourceEntry[] Rows = [new(1, "base/a.mesh", 17, ".mesh"), new(2, "2", 80, ".bin", true)];

    [MacArmFact]
    public void RoundTripsAndRejectsOtherVersionsAndForgedBytes()
    {
        var store = new ArchiveProjectionStore(root, "reader-one", Key);
        Assert.True(store.Save("archive-a", "version-one", Rows, default));
        Assert.Equal(Rows, store.Load("archive-a", "version-one", 1024, default)!.Value.Entries);
        Assert.Null(store.Load("archive-a", "version-two", 1024, default));
        Assert.Null(store.Load("archive-b", "version-one", 1024, default));
        Assert.Null(new ArchiveProjectionStore(root, "reader-two", Key).Load("archive-a", "version-one", 1024, default));
        Assert.Null(new ArchiveProjectionStore(root, "reader-one", new byte[32]).Load("archive-a", "version-one", 1024, default));
        Assert.Null(store.Load("archive-a", "version-one", 100, default));

        var file = Assert.Single(Directory.GetFiles(root, "*.wkprojection"));
        var bytes = File.ReadAllBytes(file);
        bytes[^33] ^= 1;
        System.Security.Cryptography.SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32), bytes.AsSpan(bytes.Length - 32));
        File.WriteAllBytes(file, bytes);
        Assert.Null(store.Load("archive-a", "version-one", 1024, default));
        File.WriteAllBytes(file, bytes[..40]);
        Assert.Null(store.Load("archive-a", "version-one", 1024, default));
    }

    [MacArmFact]
    public void CanceledPublicationPreservesPreviousSnapshot()
    {
        var store = new ArchiveProjectionStore(root, "reader-one", Key);
        Assert.True(store.Save("archive-a", "version-one", Rows, default));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
        { _ = store.Save("archive-a", "version-one", [], cancellation.Token); });
        Assert.Equal(Rows, store.Load("archive-a", "version-one", 1024, default)!.Value.Entries);
        Assert.Empty(Directory.GetFiles(root, "*.staging"));
    }

    [MacArmFact]
    public void AuthenticatedMalformedRowsStillMiss()
    {
        var store = new ArchiveProjectionStore(root, "reader", Key);
        Assert.True(store.Save("source", "version", Rows, default));
        var file = Assert.Single(Directory.GetFiles(root, "*.wkprojection"));
        var clean = File.ReadAllBytes(file);
        var invalidUtf8 = (byte[])clean.Clone();
        invalidUtf8[61] = 0xFF; // First name starts after the 40-byte header and 21-byte row prefix.
        RewriteAuthenticated(invalidUtf8);
        Assert.Null(store.Load("source", "version", 1024, default));
        var invalidCount = (byte[])clean.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(invalidCount.AsSpan(36), int.MaxValue);
        RewriteAuthenticated(invalidCount);
        Assert.Null(store.Load("source", "version", 1024, default));

        void RewriteAuthenticated(byte[] bytes)
        {
            var tag = System.Security.Cryptography.HMACSHA256.HashData(Key, bytes.AsSpan(0, bytes.Length - 32));
            tag.CopyTo(bytes.AsSpan(bytes.Length - 32));
            File.WriteAllBytes(file, bytes);
        }
    }

    [MacArmFact]
    public async Task RestartReusesProjectionButSourceChangesAndStaleSelectionsAreRejected()
    {
        var source = Path.Combine(root, "source.archive");
        var cache = new ArchiveProjectionStore(Path.Combine(root, "cache"), "reader", Key);
        await File.WriteAllTextAsync(source, "original");
        var backend = new Fixture();
        WorkspaceResource selected;
        await using (var first = new ArchiveWorkspace(backend, projectionStore: cache))
        {
            var archive = await first.AddAsync(source);
            selected = (await first.BrowseAsync(archive.Id, new())).Entries[0];
        }
        Assert.Equal(1, backend.Reads);

        await using (var second = new ArchiveWorkspace(backend, projectionStore: cache))
        {
            var archive = await second.AddAsync(source);
            var entries = await second.BrowseAsync(archive.Id, new());
            Assert.Equal(selected.Entry, entries.Entries[0].Entry);
            Assert.Equal(1, backend.Reads);
            var previousTime = File.GetLastWriteTimeUtc(source);
            await File.WriteAllTextAsync(source, "modified");
            File.SetLastWriteTimeUtc(source, previousTime);
            var afterEdit = await second.BrowseAsync(archive.Id, new());
            Assert.Equal(2, backend.Reads);
            var before = afterEdit.Entries[0];
            previousTime = File.GetLastWriteTimeUtc(source);
            var replacement = source + ".replacement";
            await File.WriteAllTextAsync(replacement, "replaced");
            File.SetLastWriteTimeUtc(replacement, previousTime);
            File.Move(replacement, source, overwrite: true);
            await Assert.ThrowsAsync<DocumentOperationRejectedException>(() => second.OpenDocumentAsync(before));
            Assert.Equal(0, backend.Opens);
            await second.BrowseAsync(archive.Id, new());
            Assert.Equal(3, backend.Reads);
            File.Delete(source);
            await Assert.ThrowsAsync<FileNotFoundException>(() => second.BrowseAsync(archive.Id, new()));
        }
    }

    private sealed class Fixture : IArchiveQueryService, IArchiveCatalogService
    {
        public int Reads { get; private set; }
        public int Opens { get; private set; }
        public Task<ArchiveProjectionPage> ReadCatalogPageAsync(string path, int offset, CancellationToken token)
        {
            Reads++;
            return Task.FromResult(new ArchiveProjectionPage(0, Rows.Length, Rows));
        }
        public Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token)
        {
            Opens++;
            throw new NotSupportedException();
        }
        public Task<ArchiveListing> OpenAsync(string path, CancellationToken token) => throw new NotSupportedException();
        public Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token) => throw new NotSupportedException();
        public Task ReleaseAsync(CancellationToken token = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class MacArmFactAttribute : FactAttribute
    {
        public MacArmFactAttribute()
        {
            if (!OperatingSystem.IsMacOS() ||
                System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.Arm64)
                Skip = "Requires macOS ARM64 and local APFS.";
        }
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
