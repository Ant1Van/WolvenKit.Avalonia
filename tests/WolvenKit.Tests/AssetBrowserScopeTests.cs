using WolvenKit.Adapters;
using WolvenKit.Application;
using WolvenKit.Contracts;
using Xunit;

namespace WolvenKit.Tests;

public sealed class AssetBrowserScopeTests : IDisposable
{
    private readonly string root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "wk-browser-" + Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public async Task ScopedSearchFiltersBeforeChoosingHashWinnerAndPreservesAllSources()
    {
        var backend = new Backend();
        var ep1 = Add("archive/Mac/ep1/ep1_1.archive");
        var baseGame = Add("archive/Mac/content/basegame_1.archive");
        var mod = Add("archive/Mac/mod/mod.archive");
        backend.Entries[ep1] = [new(1, "world/ep1.ent", 1, ".ent"), new(2, "world/shared.mesh", 1, ".mesh")];
        backend.Entries[baseGame] = [new(1, "base/base.mesh", 1, ".mesh"), new(2, "world/shared.mesh", 1, ".mesh")];
        backend.Entries[mod] = [new(1, "mod/mod.mesh", 1, ".mesh")];
        await using var workspace = new ArchiveWorkspace(backend);
        await workspace.AddInstallationAsync(root);
        var game = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new(Extension: ".mesh"));
        Assert.Equal(new ulong[] { 2, 1 }, game.Entries.Select(item => item.Key.Hash));
        Assert.Equal(ep1, game.Entries[0].Archive.Path);
        Assert.Equal(baseGame, game.Entries[1].Archive.Path);
        Assert.Equal(mod, Assert.Single((await workspace.BrowseScopedAsync(ArchiveBrowserScope.Mods, new())).Entries).Archive.Path);
        Assert.Equal(5, (await workspace.BrowseScopedAsync(ArchiveBrowserScope.AllSources, new())).Entries.Count);
    }

    [Fact]
    public async Task GameFoldersMergePathsAndReadEachArchiveContiguously()
    {
        var backend = new Backend();
        var ep1 = Add("archive/Mac/ep1/ep1_1.archive");
        var baseGame = Add("archive/Mac/content/basegame_1.archive");
        backend.Entries[ep1] = Enumerable.Range(1, 210).Select(i => new ResourceEntry((ulong)i, $"shared/folder{i:D3}/a.mesh", 1, ".mesh")).ToArray();
        backend.Entries[baseGame] = [new(400, "shared/only_base/a.mesh", 1, ".mesh")];
        await using var workspace = new ArchiveWorkspace(backend);
        await workspace.AddInstallationAsync(root);
        var page = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new(Directory: "shared", Recursive: false, FoldersOnly: true));
        var next = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new(Directory: "shared", Recursive: false, FoldersOnly: true, FolderOffset: 100));
        var last = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new(Directory: "shared", Recursive: false, FoldersOnly: true, FolderOffset: 200));
        Assert.Empty(page.Entries);
        Assert.Equal(211, page.DirectoryCount);
        Assert.Equal(211, page.Directories.Concat(next.Directories).Concat(last.Directories).Select(dir => dir.Path).Distinct().Count());
        Assert.Equal(new[] { ep1, baseGame }, backend.Opens);
    }

    [Fact]
    public async Task UnreadableArchiveYieldsPartialDataAndRescanRetriesIt()
    {
        var backend = new Backend();
        var broken = Add("archive/pc/ep1/ep1_bad.archive");
        var good = Add("archive/pc/content/basegame_good.archive");
        backend.Entries[good] = [new(7, "base/good.mesh", 1, ".mesh")];
        await using var workspace = new ArchiveWorkspace(backend);
        await workspace.AddInstallationAsync(root);
        var partial = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new());
        Assert.Equal(good, Assert.Single(partial.Entries).Archive.Path);
        Assert.Equal(ArchiveReadState.Partial, partial.Coverage!.State);
        Assert.Contains("ep1_bad.archive", partial.Coverage.Detail);
        backend.Entries[broken] = [new(8, "ep1/recovered.mesh", 1, ".mesh")];
        await workspace.AddInstallationAsync(root);
        var complete = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new());
        Assert.Equal(ArchiveReadState.Complete, complete.Coverage!.State);
        Assert.Equal(2, complete.Entries.Count);
    }

    [Fact]
    public async Task ContinuingPartialSearchReachesLaterArchivesWithoutReopeningEarlierOnes()
    {
        var backend = new Backend();
        for (var i = 0; i < 9; i++)
        {
            var path = Add($"archive/pc/content/basegame_{i}.archive");
            backend.Entries[path] = i == 8 ? [new(7, "late.mesh", 1, ".mesh")] : [];
        }
        await using var workspace = new ArchiveWorkspace(backend);
        await workspace.AddInstallationAsync(root);
        var query = new ArchiveQuery(Extension: ".mesh");
        var partial = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, query);
        Assert.Empty(partial.Entries);
        Assert.True(partial.HasMore);
        Assert.Equal(ArchiveReadState.Partial, partial.Coverage!.State);
        var completed = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, query);
        Assert.Equal("late.mesh", Assert.Single(completed.Entries).Entry.Name);
        Assert.Equal(ArchiveReadState.Complete, completed.Coverage!.State);
        Assert.Equal(9, backend.Opens.Count);
        Assert.Equal(9, backend.Opens.Distinct().Count());
    }

    [Fact]
    public async Task UnsupportedProductionWorkerReportsBlockedWithoutDiscardingDiscoveredPaths()
    {
        var backend = new Backend { Blocked = true };
        Add("archive/pc/content/basegame_1.archive");
        Add("archive/pc/content/basegame_2.archive");
        await using var workspace = new ArchiveWorkspace(backend);
        await workspace.AddInstallationAsync(root);
        var page = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new());
        Assert.Equal(ArchiveReadState.Blocked, page.Coverage!.State);
        Assert.False(page.HasMore);
        Assert.Empty(page.Entries);
        Assert.Single(backend.Opens);
        Assert.Equal(2, workspace.Archives.Count);
    }

    [Fact]
    public async Task ProjectionServesDifferentQueriesAndRescanWithoutReopeningUnchangedArchive()
    {
        var path = Add("archive/pc/content/basegame_one.archive");
        var backend = new ProjectionBackend();
        await using var workspace = new ArchiveWorkspace(backend);
        await workspace.AddInstallationAsync(root);
        var first = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new());
        Assert.Equal(2, first.Entries.Count);
        var folders = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new(FoldersOnly: true));
        Assert.Single(folders.Directories);
        var mesh = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new(Extension: ".mesh"));
        Assert.Equal(1UL, Assert.Single(mesh.Entries).Key.Hash);
        await workspace.AddInstallationAsync(root);
        await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new());
        Assert.Equal(1, backend.Projections);
        await File.AppendAllTextAsync(path, "changed");
        await workspace.AddInstallationAsync(root);
        await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new());
        Assert.Equal(2, backend.Projections);

        if (OperatingSystem.IsMacOS())
        {
            var previousTime = File.GetLastWriteTimeUtc(path);
            var replacement = path + ".replacement";
            File.Copy(path, replacement);
            File.SetLastWriteTimeUtc(replacement, previousTime);
            File.Move(replacement, path, overwrite: true);
            await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new());
            Assert.Equal(3, backend.Projections);
        }
    }

    [Fact]
    public async Task FolderReadsPublishedMetadataWhileAnotherArchiveIsStillIndexing()
    {
        var early = Add("archive/pc/ep1/ep1_1.archive");
        var late = Add("archive/pc/content/basegame_2.archive");
        var backend = new ProjectionBackend { HeldPath = late };
        await using var workspace = new ArchiveWorkspace(backend);
        await workspace.AddInstallationAsync(root);
        var indexing = workspace.IndexInstallationAsync();
        await backend.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        WorkspacePage partial;
        try
        {
            partial = await workspace.BrowseCachedDirectoryAsync(ArchiveBrowserScope.Game, null, "base", 0, 0)
                .WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally { backend.Resume.TrySetResult(); }
        Assert.Equal(ArchiveReadState.Partial, partial.Coverage!.State);
        Assert.Equal(early, partial.Entries[0].Archive.Path);
        await indexing;
        var ready = await workspace.BrowseCachedDirectoryAsync(ArchiveBrowserScope.Game, null, "base", 0, 0);
        Assert.Equal(ArchiveReadState.Complete, ready.Coverage!.State);
        Assert.Equal(2, ready.Entries.Count); // Same hashes across the two archives.
        Assert.Equal(2, backend.Projections);
    }

    [Fact]
    public async Task CachedFolderCanKeepVisibleOrderingWhenEarlierNamesArrive()
    {
        var late = Add("archive/pc/content/basegame_2.archive");
        Add("archive/pc/ep1/ep1_1.archive");
        var backend = new ProjectionBackend { HeldPath = late, AdditionalEarlierEntries = true };
        await using var workspace = new ArchiveWorkspace(backend);
        await workspace.AddInstallationAsync(root);
        var indexing = workspace.IndexInstallationAsync();
        await backend.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        WorkspacePage before;
        try { before = await workspace.BrowseCachedDirectoryAsync(ArchiveBrowserScope.Game, null, "", 0, 0); }
        finally { backend.Resume.TrySetResult(); }
        await indexing;
        var page = await workspace.BrowseCachedDirectoryAsync(ArchiveBrowserScope.Game, null, "", 0, 0,
            retainedFolders: before.Directories.Select(item => item.Path).ToArray());
        Assert.Equal(new[] { "aaa" }, page.Directories.Select(item => item.Path));
        var files = await workspace.BrowseCachedDirectoryAsync(ArchiveBrowserScope.Game, null, "base", 0, 0,
            retainedFiles: [1UL, 2UL]);
        Assert.Equal(new ulong[] { 1, 2, 3 }, files.Entries.Select(item => item.Key.Hash));
    }

    [Fact]
    public async Task ReadySearchIsIndependentOfBlockedBackgroundAndCanContinue()
    {
        var early = Add("archive/pc/ep1/ep1_1.archive");
        var late = Add("archive/pc/content/basegame_2.archive");
        var backend = new ProjectionBackend { HeldPath = late, AdditionalEarlierEntries = true };
        await using var workspace = new ArchiveWorkspace(backend);
        await workspace.AddInstallationAsync(root);
        var indexing = workspace.IndexInstallationAsync();
        await backend.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var mesh = new ArchiveQuery(Extension: ".mesh");
        try
        {
            var searches = Enumerable.Range(0, 40).Select(async index =>
            {
                var extension = index % 2 == 0 ? ".mesh" : ".ent";
                var result = await workspace.BrowseReadyAsync(ArchiveBrowserScope.Game, null, new(Extension: extension));
                Assert.Equal(ArchiveReadState.Partial, result.Coverage!.State);
                Assert.True(result.Coverage.CanContinue);
                var resource = Assert.Single(result.Entries);
                Assert.Equal(early, resource.Archive.Path);
                Assert.Equal(extension, resource.Entry.Extension);
            });
            await Task.WhenAll(searches).WaitAsync(TimeSpan.FromSeconds(3));
            var version = workspace.InstallationVersion;
            await workspace.AddInstallationAsync(root).WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(version, workspace.InstallationVersion);
            Assert.Equal(2, backend.Projections);
            Assert.Equal(0, backend.Interruptions);
            Assert.False(indexing.IsCompleted);
        }
        finally { backend.Resume.TrySetResult(); }
        await indexing;
        var complete = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, mesh);
        Assert.Equal(ArchiveReadState.Complete, complete.Coverage!.State);
        Assert.Equal(2, backend.Projections);
    }

    [Fact]
    public async Task ForegroundOpenPreemptsDifferentArchiveAndResumeDoesNotRepeatPublishedWork()
    {
        var early = Add("archive/pc/ep1/ep1_1.archive");
        var late = Add("archive/pc/content/basegame_2.archive");
        var backend = new ProjectionBackend { HeldPath = late };
        await using var workspace = new ArchiveWorkspace(backend);
        await workspace.AddInstallationAsync(root);
        var indexing = workspace.IndexInstallationAsync();
        await backend.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        try
        {
            var selected = (await workspace.BrowseCachedDirectoryAsync(ArchiveBrowserScope.Game, null, "base", 0, 0)).Entries[0];
            Assert.Equal(early, selected.Archive.Path);
            var document = await workspace.OpenDocumentAsync(selected).WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(DocumentState.Ready, document.State);
            Assert.Equal(1, backend.Interruptions);
        }
        finally { backend.Resume.TrySetResult(); }
        Assert.Equal(ArchiveReadState.Partial, (await indexing).State);
        Assert.Equal(2, backend.Projections);
        await workspace.CloseDocumentAsync(Assert.Single(workspace.Documents).Id);
        Assert.Equal(ArchiveReadState.Complete, (await workspace.IndexInstallationAsync()).State);
        Assert.Equal(3, backend.Projections);
    }

    [Fact]
    public async Task SameArchiveOpenYieldsAtPageBoundaryWithoutCancelingItsRequest()
    {
        var path = Add("archive/pc/content/basegame_pages.archive");
        var backend = new ProjectionBackend { HeldPath = path, MultiplePages = true };
        await using var workspace = new ArchiveWorkspace(backend);
        var archive = Assert.Single(await workspace.AddInstallationAsync(root));
        var indexing = workspace.IndexInstallationAsync();
        await backend.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        try
        {
            var opening = workspace.OpenDocumentAsync(new WorkspaceResource(archive, new(1, "base/a.mesh", 1, ".mesh"), null));
            Assert.False(opening.IsCompleted);
            backend.Resume.TrySetResult();
            Assert.Equal(DocumentState.Ready, (await opening.WaitAsync(TimeSpan.FromSeconds(3))).State);
            Assert.Equal(0, backend.Interruptions);
            Assert.Equal(ArchiveReadState.Partial, (await indexing).State);
            Assert.Equal(1, backend.Projections);
        }
        finally { backend.Resume.TrySetResult(); }
        await workspace.CloseDocumentAsync(Assert.Single(workspace.Documents).Id);
        Assert.Equal(ArchiveReadState.Complete, (await workspace.IndexInstallationAsync()).State);
        Assert.Equal(3, backend.Projections);
    }

    private sealed class ProjectionBackend : IArchiveQueryService, IArchiveCatalogService
    {
        public int Projections { get; private set; }
        public int Interruptions { get; private set; }
        public string? HeldPath { get; init; }
        public bool AdditionalEarlierEntries { get; init; }
        public bool MultiplePages { get; init; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<ArchiveProjectionPage> ReadCatalogPageAsync(string path, int offset, CancellationToken token)
        {
            Projections++;
            if (path == HeldPath)
            {
                Entered.TrySetResult();
                try { await Resume.Task.WaitAsync(token); }
                catch (OperationCanceledException) { Interruptions++; throw; }
                if (AdditionalEarlierEntries)
                    return new(0, 2, [new(3, "base/0.ent", 1, ".ent"), new(4, "aaa/a.ent", 1, ".ent")]);
            }
            if (MultiplePages)
                return offset == 0 ? new(0, 2, [new(1, "base/a.mesh", 1, ".mesh")])
                    : new(1, 2, [new(2, "base/b.ent", 1, ".ent")]);
            return new(0, 2, [new(1, "base/a.mesh", 1, ".mesh"), new(2, "base/b.ent", 1, ".ent")]);
        }
        public Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token) => throw new NotSupportedException();
        public Task<ArchiveListing> OpenAsync(string path, CancellationToken token) => throw new NotSupportedException();
        public Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token) =>
            Task.FromResult(new ResourceDocument("base/a.mesh", "CMesh", [], [], 0, 0));
        public Task ReleaseAsync(CancellationToken token = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private string Add(string relative)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "fixture");
        return path;
    }

    public void Dispose() => Directory.Delete(root, true);

    private sealed class Backend : IArchiveQueryService
    {
        public Dictionary<string, ResourceEntry[]> Entries { get; } = [];
        public bool Blocked { get; init; }
        public List<string> Opens { get; } = [];
        public Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token)
        {
            if (Opens.LastOrDefault() != path) Opens.Add(path);
            if (Blocked) throw new WorkerSandboxException(SandboxFailureReason.UnsupportedPlatform, "Fixture Worker is blocked.");
            if (!Entries.TryGetValue(path, out var entries)) throw new InvalidDataException("Bad archive fixture.");
            return Task.FromResult(new CatalogIndex(entries).Query(query));
        }

        public Task<ArchiveListing> OpenAsync(string path, CancellationToken token) => throw new NotSupportedException();
        public Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token) => throw new NotSupportedException();
        public Task ReleaseAsync(CancellationToken token = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
