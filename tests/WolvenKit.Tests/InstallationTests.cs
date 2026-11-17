using Xunit;
using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Presentation;
using WolvenKit.Projects;

namespace WolvenKit.Tests;

public sealed class InstallationTests : IDisposable
{
    private readonly string root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "wk-installation-" + Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public async Task SelectionPersistsLayoutAndRestoresAfterRestart()
    {
        var fixture = Add("game", "Mac", "basegame_1");
        var settings = new GameInstallationStore(Path.Combine(root, "settings", "game.json"));
        await using (var first = new WorkbenchViewModel(new(new Backend()), new ProjectStore([]), installationStore: settings))
            await first.AddInstallationAsync(Path.Combine(root, "game", "."));
        Assert.Equal(new GameInstallation(Path.Combine(root, "game"), ArchiveLayout.Mac), settings.Load());
        await using var second = new WorkbenchViewModel(new(new Backend()), new ProjectStore([]), installationStore: settings);
        await second.RestoreInstallationAsync();
        Assert.Equal(fixture, Assert.Single(second.Archives).Path);
    }

    [Fact]
    public async Task RescanRemovesVanishedSourcesButPreservesManualIdentityAndDocuments()
    {
        var both = Add("game", "pc", "basegame_1");
        var vanished = Add("game", "pc", "basegame_2");
        await using var workspace = new ArchiveWorkspace(new Backend());
        await workspace.AddInstallationAsync(Path.Combine(root, "game"));
        var manual = await workspace.AddAsync(both);
        var doc = await workspace.OpenDocumentAsync(manual.Id, new(1, "base/a.mesh", 1, ".mesh"));
        File.Delete(vanished);
        var added = Add("game", "pc", "basegame_3");
        await workspace.AddInstallationAsync(Path.Combine(root, "game"));
        Assert.Equal(new[] { both, added }, workspace.Archives.Select(item => item.Path));
        Assert.Same(doc, Assert.Single(workspace.Documents));
        Assert.Equal(manual.Id, workspace.Archives[0].Id);

        var replacement = Add("other", "pc", "basegame_1");
        await workspace.AddInstallationAsync(Path.Combine(root, "other"));
        Assert.Equal(new[] { replacement, both }, workspace.Archives.Select(item => item.Path));
        Assert.Equal(ArchiveSourceKind.Manual, workspace.Archives[1].Source);
        Assert.Same(doc, workspace.ActiveDocument);
    }

    [Fact]
    public async Task LatestScanWinsAndCanceledOrInvalidSelectionPreservesSources()
    {
        var first = Path.Combine(root, "first");
        var second = Path.Combine(root, "second");
        Add("first", "pc", "basegame_1");
        var latest = Add("second", "pc", "basegame_1");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var workspace = new ArchiveWorkspace(new Backend(), scanInstallation: async (path, layout, token) =>
        {
            if (path == first)
            {
                entered.TrySetResult();
                await resume.Task;
            }
            return ArchiveSources.Scan(path, token, layout);
        });
        var stale = workspace.AddInstallationAsync(first);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await workspace.AddInstallationAsync(second);
        resume.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stale);
        await Assert.ThrowsAsync<InvalidDataException>(() => workspace.AddInstallationAsync(Path.Combine(root, "missing")));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => workspace.AddInstallationAsync(first, new CancellationToken(true)));
        Assert.Equal(latest, Assert.Single(workspace.Archives).Path);
    }

    [Fact]
    public async Task FailedChangeAndUnavailableSavedPathKeepSettingsForRetry()
    {
        var archive = Add("game", "pc", "basegame_1");
        var path = Path.Combine(root, "settings", "game.json");
        var settings = new GameInstallationStore(path);
        await using var browser = new WorkbenchViewModel(new(new Backend()), new ProjectStore([]), installationStore: settings);
        var selected = Path.Combine(root, "game");
        await browser.AddInstallationAsync(selected);
        var saved = File.ReadAllText(path);
        var id = Assert.Single(browser.Archives).Id;
        await browser.AddInstallationAsync(Path.Combine(root, "wrong"));
        Assert.Equal(id, Assert.Single(browser.Archives).Id);
        Assert.Equal(saved, File.ReadAllText(path));

        File.Delete(archive);
        await browser.RescanInstallationAsync();
        Assert.Contains("Installation unavailable", browser.Status);
        Assert.True(browser.CanRescanInstallation);
        Assert.Equal(saved, File.ReadAllText(path));
        Assert.Equal(id, Assert.Single(browser.Archives).Id);
    }

    [Fact]
    public void DamagedSettingsAreReportedAndLeftForRecovery()
    {
        var path = Path.Combine(root, "game.json");
        File.WriteAllText(path, "not-json");
        var settings = new GameInstallationStore(path);
        Assert.Throws<InvalidDataException>(settings.Load);
        Assert.Equal("not-json", File.ReadAllText(path));
    }

    private string Add(string game, string layout, string name)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, game, "archive", layout, "content")).FullName;
        var path = Path.Combine(folder, name + ".archive");
        File.WriteAllText(path, "fixture");
        return path;
    }

    public void Dispose() => Directory.Delete(root, true);

    private sealed class Backend : IArchiveQueryService
    {
        public Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token) =>
            Task.FromResult(new ArchivePage(path, 0, 0, query.Offset, [], [], 0));
        public Task<ArchiveListing> OpenAsync(string path, CancellationToken token) => throw new NotSupportedException();
        public Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token) =>
            Task.FromResult(new ResourceDocument("base/a.mesh", "Fixture", [], [], 0, 0));
        public Task ReleaseAsync(CancellationToken token = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
