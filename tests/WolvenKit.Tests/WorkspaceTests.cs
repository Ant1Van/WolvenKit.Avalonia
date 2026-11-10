using WolvenKit.Application;
using WolvenKit.Adapters;
using WolvenKit.Contracts;
using Xunit;
namespace WolvenKit.Tests;

public class WorkspaceTests
{
    private static string Input(string name)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "phase2-inputs", Guid.NewGuid().ToString()); Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".archive"); File.WriteAllBytes(path, [0]); return path;
    }
    [Fact]
    public async Task MultipleArchivesKeepOwnershipAndUseBoundedPagesNotPayloadReads()
    {
        var fake = new Fake(); await using var workspace = new ArchiveWorkspace(fake, 2);
        var a = await workspace.AddAsync(Input("a")); var b = await workspace.AddAsync(Input("b"));
        var all = await workspace.BrowseAllAsync(new(Limit: 2)); Assert.Equal(4, all.MatchCount); Assert.Equal(2, all.Entries.Count); Assert.Equal(0, fake.Reads);
        var page = await workspace.BrowseAllAsync(new(Offset: 2, Limit: 2)); Assert.All(page.Entries, e => Assert.Equal(b.Id, e.Archive.Id));
        Assert.Equal(2, workspace.Archives.Count); Assert.InRange(workspace.CachedPageCount, 0, 2);
        var calls = fake.Queries; await workspace.BrowseAsync(b.Id, new(Offset: 0, Limit: 2)); await workspace.BrowseAsync(b.Id, new(Offset: 0, Limit: 2)); Assert.InRange(fake.Queries - calls, 0, 1);
        Assert.NotEqual(a.Id, b.Id);
    }
    [Fact]
    public async Task DocumentsAreDistinctAcrossArchivesCachedAndReleasedOnClose()
    {
        var fake = new Fake(); await using var workspace = new ArchiveWorkspace(fake);
        var a = await workspace.AddAsync(Input("a")); var b = await workspace.AddAsync(Input("b"));
        var one = await workspace.OpenDocumentAsync(a.Id, new(1, "base/a.ent", 1, ".ent"));
        var again = await workspace.OpenDocumentAsync(a.Id, new(1, "base/a.ent", 1, ".ent")); Assert.Same(one, again); Assert.Equal(1, fake.Reads);
        var two = await workspace.OpenDocumentAsync(b.Id, new(1, "base/a.ent", 1, ".ent")); Assert.NotEqual(one.Id, two.Id);
        Assert.Equal(DocumentState.Ready, two.State);
        var filter = await workspace.BrowseAsync(a.Id, new(), "FakeRoot"); Assert.Single(filter.Entries);
        await workspace.RemoveAsync(a.Id); Assert.Equal(DocumentState.Closed, one.State); Assert.Null(one.Content); Assert.Single(workspace.Documents);
        await workspace.CloseDocumentAsync(two.Id); Assert.Empty(workspace.Documents); Assert.Null(workspace.ActiveDocument);
    }
    [Fact]
    public async Task FailedDocumentIsExplicitAndCannotExhaustUnboundedSlots()
    {
        var fake = new Fake { FailRead = true }; await using var workspace = new ArchiveWorkspace(fake); var a = await workspace.AddAsync(Input("a"));
        await Assert.ThrowsAsync<InvalidDataException>(() => workspace.OpenDocumentAsync(a.Id, new(1, "a.ent", 1, ".ent")));
        Assert.Equal(DocumentState.Error, workspace.Documents.Single().State);
        for (ulong i = 2; i <= 8; i++) await Assert.ThrowsAsync<InvalidDataException>(() => workspace.OpenDocumentAsync(a.Id, new(i, "a.ent", 1, ".ent")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.OpenDocumentAsync(a.Id, new(9, "a.ent", 1, ".ent")));
        Assert.Equal(8, workspace.Documents.Count);
    }
    [Fact]
    public async Task SourceChangesInvalidateCatalogCacheAndClosedWorkspaceReleasesBackend()
    {
        var fake = new Fake(); var workspace = new ArchiveWorkspace(fake); var path = Input("a"); var a = await workspace.AddAsync(path);
        var doc = await workspace.OpenDocumentAsync(a.Id, new(1, "base/a.ent", 1, ".ent"));
        await File.AppendAllTextAsync(path, "changed"); await workspace.BrowseAsync(a.Id, new());
        Assert.Equal(DocumentState.Stale, doc.State); Assert.True(fake.Releases > 0);
        await workspace.DisposeAsync(); Assert.True(fake.Disposed); Assert.Empty(workspace.Documents);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => workspace.BrowseAsync(a.Id, new()));
    }
    private sealed class Fake : IArchiveQueryService
    {
        public int Queries, Reads, Releases; public bool Disposed, FailRead;
        public Task<ArchiveListing> OpenAsync(string path, CancellationToken token) => throw new NotSupportedException("Paged API must be used.");
        public Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Queries++;
            return Task.FromResult(new CatalogIndex([new(1, "base/a.ent", 10, ".ent"), new(2, "base/b.mesh", 20, ".mesh")], Path.GetFileName(path)).Query(query));
        }
        public Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Reads++;
            if (FailRead) throw new InvalidDataException("fixture failure");
            return Task.FromResult(new ResourceDocument("base/a.ent", "FakeRoot", [], [], 0, 0));
        }
        public Task ReleaseAsync(CancellationToken token = default) { Releases++; return Task.CompletedTask; }
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }
}
