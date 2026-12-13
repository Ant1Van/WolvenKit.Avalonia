using DynamicData;
using Microsoft.Extensions.DependencyInjection;
using WolvenKit.Common;
using WolvenKit.Desktop;
using WolvenKit.RED4.Archive;
using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Presentation;
using WolvenKit.Projects;
using Xunit;

namespace WolvenKit.Tests;

[Collection(ReaderTestProfile.CollectionName)]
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
    public async Task PublishedResultsUseTheCurrentUpstreamSourceCacheWinner()
    {
        const ulong hash = 7339834297750940952UL;
        var archive = Path.Combine(AppContext.BaseDirectory, "Fixtures", "windows-smoke.archive");
        var first = Path.Combine(fixture.FullName, "first.archive");
        var second = Path.Combine(fixture.FullName, "second.archive");
        File.Copy(archive, first);
        File.Copy(archive, second);

        using var profile = new ReaderTestProfile();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var manager = host.Services.GetRequiredService<IArchiveManager>();
        var published = new Published { Hashes = [hash] };
        await using var workspace = new ArchiveWorkspace(null, relationships: published, readerArchives: manager);
        var firstSource = await workspace.AddAsync(first);
        await workspace.AddAsync(second);
        manager.LoadArchive(first, EArchiveSource.Base);
        manager.LoadArchive(second, EArchiveSource.Mod);
        var selection = new WorkspaceResource(firstSource, new(hash, "resource.area", 1, ".area"), null);
        var found = await workspace.BrowseAsync(firstSource.Id, new(Text: $"h:{hash}"));
        Assert.Equal(first, Assert.Single(found.Entries).Archive.Path);
        var all = await workspace.BrowseScopedAsync(ArchiveBrowserScope.AllSources, new(Text: $"h:{hash}"));
        Assert.Equal(first, Assert.Single(all.Entries).Archive.Path);
        try
        {
            foreach (var direction in new[] { DependencyDirection.UsedBy, DependencyDirection.Using })
            {
                var result = await workspace.BrowseResourceDependenciesAsync(selection, direction);
                Assert.Equal(second, Assert.Single(result.Entries).Archive.Path);
            }

            foreach (var item in manager.Archives.Items.OfType<Archive>().ToArray())
                item.Dispose();
            manager.Archives.Clear();
            manager.LoadArchive(second, EArchiveSource.Mod);
            manager.LoadArchive(first, EArchiveSource.Base);

            var reloaded = await workspace.BrowseReaderDocumentDependenciesAsync(selection, DependencyDirection.UsedBy,
                0, ArchiveBrowserScope.AllSources, null, CancellationToken.None);
            Assert.Equal(first, Assert.Single(reloaded.Entries).Archive.Path);
            Assert.Equal(0, published.FallbackOpens);

            var rows = new List<ulong>();
            var snapshot = await workspace.GenerateRelationshipsAsync(firstSource.Id,
                origin => Assert.Equal(firstSource.Path, origin.Name),
                (owner, targets, incomplete) =>
                {
                    Assert.Empty(targets);
                    Assert.False(incomplete);
                    rows.Add(owner);
                },
                null, CancellationToken.None);
            Assert.Equal([hash], rows);
            Assert.Equal(new ArchiveWorkspace.RelationshipGeneration(1, 1, 0), snapshot);
        }
        finally
        {
            foreach (var item in manager.Archives.Items.OfType<Archive>())
                item.Dispose();
        }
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReaderDependenciesRequireWolvenKitResourcesWithoutLiveFallback(bool queryThrows)
    {
        using var profile = new ReaderTestProfile();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var manager = host.Services.GetRequiredService<IArchiveManager>();
        var archive = Path.Combine(AppContext.BaseDirectory, "Fixtures", "windows-smoke.archive");
        var first = Path.Combine(fixture.FullName, "first.archive");
        File.Copy(archive, first);
        const ulong hash = 7339834297750940952UL;
        var provider = new UnavailableResources(queryThrows);
        await using var workspace = new ArchiveWorkspace(null, relationships: provider, readerArchives: manager);
        try
        {
            var selected = await workspace.AddAsync(first);
            var row = new WorkspaceResource(selected, new(hash, "resource.area", 1, ".area"), null);

            foreach (var direction in new[] { DependencyDirection.UsedBy, DependencyDirection.Using })
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    workspace.BrowseResourceDependenciesAsync(row, direction));
                Assert.Contains(queryThrows
                    ? "Internal database query failed"
                    : "Wolvenkit-Resources plugin is not installed", error.Message);
            }
            Assert.Equal(0, provider.FallbackOpens);
        }
        finally
        {
            foreach (var item in manager.Archives.Items.OfType<Archive>())
                item.Dispose();
        }
    }

    private sealed class UnavailableResources(bool queryThrows) : IRelationshipSnapshots
    {
        public int FallbackOpens { get; private set; }

        public Task<IRelationshipSnapshot?> OpenAsync(CancellationToken token, bool includePublished = true)
        {
            FallbackOpens++;
            return Task.FromResult<IRelationshipSnapshot?>(null);
        }

        public Task<PublishedRelationshipResult?> QueryPublishedAsync(RelationshipArchive source, ulong resource,
            DependencyDirection direction, CancellationToken token) =>
            queryThrows
                ? throw new InvalidDataException("corrupt sqlite")
                : Task.FromResult<PublishedRelationshipResult?>(null);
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
