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
    public void A05ReverseIndexPreservesSourceHashesAndDirectCycles()
    {
        var index = new ResourceDependencies(new(DependencyIndex.CurrentVersion,
            [new(10, [20, 30]), new(20, [10]), new(40, [20])], 3, 4, "Scan limit."));
        Assert.Equal(new ulong[] { 10, 40 }, index.FindUsing(20));
        Assert.Equal(new ulong[] { 20 }, index.FindUsing(10));
        Assert.Empty(index.FindUsing(99));
        Assert.False(index.Complete);
        Assert.Throws<InvalidDataException>(() => new ResourceDependencies(new(0, [], 0, 0)));
        Assert.Throws<InvalidDataException>(() => new ResourceDependencies(new(DependencyIndex.CurrentVersion,
            [new(10, [20]), new(10, [30])], 2, 2)));
    }

    [Fact]
    public void A05DependencyRefinementsComposeWithCatalogSearch()
    {
        var query = ResourceDependencies.Parse("using:123 > r:.*mesh > used_by:base/items/item.ent");
        Assert.Equal("r:.*mesh", query.Text);
        Assert.Collection(query.Refinements,
            first => { Assert.Equal(DependencyDirection.Using, first.Direction); Assert.Equal("123", first.Operand); },
            second => { Assert.Equal(DependencyDirection.UsedBy, second.Direction); Assert.Equal("base/items/item.ent", second.Operand); });
        Assert.Throws<InvalidDataException>(() => ResourceDependencies.Parse("using:"));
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
    public async Task ArchiveSelectorUsesTheSelectedFileNameWhenTheWorkerReportsAnAlias()
    {
        var backend = new Fake { ArchiveAlias = "selected.archive" };
        await using var workspace = new ArchiveWorkspace(backend);

        await workspace.AddAsync(Input("mainmenu"));
        await workspace.AddAsync(Input("localization"));

        Assert.Equal(["mainmenu.archive", "localization.archive"], workspace.Archives.Select(archive => archive.Name));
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
    [Fact]
    public async Task InstallationRegistersMoreThanEightSourcesWithoutConnectingAndKeepsCollisions()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "wk-sources-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            void Add(string relative)
            {
                var path = Path.Combine(root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, [0]);
            }
            for (var i = 0; i < 9; i++) Add($"archive/pc/content/basegame_{i}.archive");
            Add("archive/pc/ep1/ep1_0.archive");
            Add("archive/pc/mod/same.archive");
            Add("mods/example/archives/same.archive");
            var backend = new Fake();
            await using var workspace = new ArchiveWorkspace(backend);
            var sources = await workspace.AddInstallationAsync(root);
            Assert.Equal(12, sources.Count);
            Assert.Equal(0, backend.Queries);
            Assert.Equal(ArchiveSourceKind.RedMod, sources[0].Source);
            Assert.Equal(ArchiveSourceKind.LegacyMod, sources[1].Source);
            Assert.Equal(ArchiveSourceKind.Expansion, sources[2].Source);
            var best = await workspace.ResolveAsync(1);
            Assert.Equal(sources[0].Id, best!.Archive.Id);
            var other = await workspace.BrowseAsync(sources[1].Id, new(Text: "h:1"));
            Assert.Equal(sources[1].Id, Assert.Single(other.Entries).Archive.Id);
            Assert.NotEqual(sources[0].Name, sources[1].Name);
            Assert.Equal(sources[1].Id, (await workspace.AddAsync(sources[1].Path)).Id);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void InstallationRejectsEmptyOrAmbiguousRoots()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "wk-sources-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Assert.Throws<InvalidDataException>(() => ArchiveSources.Discover(root));
            Directory.CreateDirectory(Path.Combine(root, "archive/pc/content"));
            Directory.CreateDirectory(Path.Combine(root, "archive/Mac/content"));
            Assert.Throws<InvalidDataException>(() => ArchiveSources.Discover(root));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void InstallationReportsRedModDeploymentWarningsWithoutChangingMembership()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "wk-sources-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var content = Directory.CreateDirectory(Path.Combine(root, "archive/Mac/content"));
            File.WriteAllBytes(Path.Combine(content.FullName, "basegame_a.archive"), [0]);
            var mod = Directory.CreateDirectory(Path.Combine(root, "mods/example/archives"));
            File.WriteAllBytes(Path.Combine(mod.FullName, "example.archive"), [0]);
            var deployment = Directory.CreateDirectory(Path.Combine(root, "r6/cache/modded"));
            File.WriteAllText(Path.Combine(deployment.FullName, "mods.json"),
                """{"mods":[{"enabled":true,"deployed":false,"folder":"example"}]}""");
            var found = ArchiveSources.Scan(root);
            Assert.Equal(2, found.Archives.Count);
            Assert.Contains("not deployed", Assert.Single(found.Warnings));
        }
        finally { Directory.Delete(root, true); }
    }

    private sealed class Fake : IArchiveQueryService
    {
        public int Queries, Reads, Releases; public bool Disposed, FailRead;
        public string? ArchiveAlias { get; init; }
        public Task<ArchiveListing> OpenAsync(string path, CancellationToken token) => throw new NotSupportedException("Paged API must be used.");
        public Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Queries++;
            return Task.FromResult(new CatalogIndex([new(1, "base/a.ent", 10, ".ent"), new(2, "base/b.mesh", 20, ".mesh")], ArchiveAlias ?? Path.GetFileName(path)).Query(query));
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
