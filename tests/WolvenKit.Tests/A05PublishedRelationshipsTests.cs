using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Presentation;
using WolvenKit.Projects;
using Xunit;

namespace WolvenKit.Tests;

public sealed class A05PublishedRelationshipsTests : IDisposable
{
    private readonly DirectoryInfo fixture = Directory.CreateDirectory(
        Path.Combine(AppContext.BaseDirectory, "wk-a05-published-" + Guid.NewGuid().ToString("N")));

    [Theory]
    [InlineData(false, false, "content/basegame_9_test.archive")]
    [InlineData(true, false, "mods/Z/archives/a.archive")]
    [InlineData(true, true, "mod/z.archive")]
    public async Task AssetBrowserUsesUpstreamArchiveOrderForBothDirections(bool redmods, bool legacy, string winner)
    {
        Add("ep1/ep1_1_test.archive");
        Add("content/memoryresident_1_test.archive");
        Add("content/basegame_9_test.archive");
        if (redmods)
        {
            AddRedMod("Z/archives/z.archive");
            AddRedMod("Z/archives/a.archive");
        }
        if (legacy)
        {
            Add("mod/z.archive");
            Add("mod/a.archive");
        }
        var backend = new Catalog();
        var published = new Published();
        var workspace = new ArchiveWorkspace(backend, relationships: published);
        await using var model = new WorkbenchViewModel(workspace, new ProjectStore([fixture.FullName]));
        await model.AddInstallationAsync(fixture.FullName);
        await model.SwitchBrowserScopeAsync(ArchiveBrowserScope.Game);
        Assert.False(model.HasError, model.Error);
        var selected = Assert.Single(model.Resources, row => row.Entry.Hash == 11);
        Assert.Empty(model.Documents);

        foreach (var direction in new[] { DependencyDirection.UsedBy, DependencyDirection.Using })
        {
            await model.FindCatalogDependenciesAsync(selected, direction);
            var result = Assert.Single(model.Resources);
            Assert.Equal(42UL, result.Entry.Hash);
            Assert.EndsWith(winner, result.Archive.Path);
            Assert.Empty(model.HistoricalCatalogResults);
            Assert.Empty(model.Documents);
            Assert.Equal(direction, published.Last.Direction);
            Assert.Equal("basegame_9_test.archive", published.Last.Source!.Name);
            Assert.Equal("Base", published.Last.Source.Source);
        }

        await model.OpenResourceAsync(Assert.Single(model.Resources));
        Assert.EndsWith(winner, backend.LastOpened);
        Assert.Equal(DocumentState.Ready, Assert.Single(model.Documents).State);
        await model.FindDependenciesAsync(DependencyDirection.Using);
        Assert.EndsWith(winner, Assert.Single(model.DependencyResults).Archive.Path);

        void Add(string relative) => Write("archive/Mac/" + relative);
        void AddRedMod(string relative) => Write("mods/" + relative);
    }

    [Fact]
    public async Task AvailableEmptyPublishedQueryDoesNotConsultCatalogsOrFallback()
    {
        Write("archive/Mac/content/basegame_9_test.archive");
        var backend = new Catalog();
        var published = new Published { Hashes = [] };
        var workspace = new ArchiveWorkspace(backend, relationships: published);
        await using var model = new WorkbenchViewModel(workspace, new ProjectStore([fixture.FullName]));
        await model.AddInstallationAsync(fixture.FullName);
        Assert.False(model.HasError, model.Error);
        var selected = Assert.Single(model.Resources, row => row.Entry.Hash == 11);
        var calls = backend.Queries;
        await model.FindCatalogDependenciesAsync(selected, DependencyDirection.UsedBy);
        Assert.Equal(calls, backend.Queries);
        Assert.Equal("No matches", model.PageStatus);
        Assert.Contains("WolvenKit Resources", model.Status);
        Assert.Equal(0, published.FallbackOpens);
    }

    [Fact]
    public async Task CatalogSelectionUsesCurrentArchiveIdentityAndCancellation()
    {
        Write("archive/Mac/content/basegame_9_test.archive");
        var backend = new Catalog();
        var published = new Published { Block = true };
        var workspace = new ArchiveWorkspace(backend, relationships: published);
        await using var model = new WorkbenchViewModel(workspace, new ProjectStore([fixture.FullName]));
        await model.AddInstallationAsync(fixture.FullName);
        Assert.False(model.HasError, model.Error);
        var selected = Assert.Single(model.Resources, row => row.Entry.Hash == 11);
        var task = model.FindCatalogDependenciesAsync(selected, DependencyDirection.Using);
        await published.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        model.CancelCommand.Execute(null);
        await task;
        Assert.Equal("Operation canceled.", model.Status);
        Assert.Contains(selected, model.Resources);
        Assert.Equal(0, published.FallbackOpens);
    }

    private void Write(string relative)
    {
        var path = Path.Combine(fixture.FullName, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0]);
    }

    private sealed class Published : IRelationshipSnapshots
    {
        public IReadOnlyList<ulong> Hashes { get; init; } = [42];
        public bool Block { get; init; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public (RelationshipArchive? Source, DependencyDirection Direction) Last { get; private set; }
        public int FallbackOpens { get; private set; }

        public Task<IRelationshipSnapshot?> OpenAsync(CancellationToken token, bool includePublished = true)
        {
            FallbackOpens++;
            return Task.FromResult<IRelationshipSnapshot?>(null);
        }

        public async Task<PublishedRelationshipResult?> QueryPublishedAsync(RelationshipArchive source, ulong hash,
            DependencyDirection direction, CancellationToken token)
        {
            Last = (source, direction);
            if (Block)
            {
                Started.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            return new(Hashes, false);
        }
    }

    private sealed class Catalog : IArchiveQueryService
    {
        public int Queries { get; private set; }
        public string? LastOpened { get; private set; }

        public Task<ArchiveListing> OpenAsync(string path, CancellationToken token) => throw new NotSupportedException();

        public Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token)
        {
            Queries++;
            var entries = new List<ResourceEntry> { new(42, "base/shared.mesh", 1, ".mesh") };
            if (path.EndsWith("basegame_9_test.archive", StringComparison.Ordinal))
                entries.Add(new(11, "base/source.ent", 1, ".ent"));
            return Task.FromResult(new CatalogIndex(entries).Query(query, token));
        }

        public Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token)
        {
            LastOpened = path;
            return Task.FromResult(new ResourceDocument("base/shared.mesh", "Fixture", [], [], 0, 0));
        }

        public Task ReleaseAsync(CancellationToken token = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    public void Dispose() => fixture.Delete(recursive: true);
}
