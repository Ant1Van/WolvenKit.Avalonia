using System.Diagnostics;
using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Sandbox;
using WolvenKit.Presentation;
using WolvenKit.Projects;
using Xunit;
using Xunit.Abstractions;

namespace WolvenKit.Tests;

public sealed class AssetBrowserIntegrationTests(ITestOutputHelper output)
{
    [RealInstallationFact]
    public async Task MeasuresColdArchiveReadsOnSteamInstallation()
    {
        var installation = Environment.GetEnvironmentVariable("WK_TEST_ASSET_INSTALLATION")!;
        var worker = Environment.GetEnvironmentVariable("WK_TEST_WORKER")!;
        var cache = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "wk-ab-probe-" + Guid.NewGuid().ToString("N")));
        try
        {
            var store = new GameInstallationStore(Path.Combine(cache.FullName, "game-installation.json"));
            Assert.Contains(installation, ArchiveSources.DetectCandidates());
            var discovery = Stopwatch.StartNew();
            var scan = ArchiveSources.Scan(installation);
            store.Save(scan.Installation);
            output.WriteLine($"Discovery: {scan.Archives.Count} sources in {discovery.Elapsed.TotalSeconds:0.000} s.");
            var opened = 0;
            var client = new WorkerClient(DeploymentValidator.CreateCurrent(worker), SandboxPlatformFactory.CreateCurrent(),
                trace: line => { if (line.StartsWith("start ", StringComparison.Ordinal)) opened++; });
            var workspace = new ArchiveWorkspace(client);
            await using var browser = new WorkbenchViewModel(workspace, new ProjectStore([]), installationStore: store);
            var cold = Stopwatch.StartNew();
            await browser.RestoreInstallationAsync();
            output.WriteLine($"Cold startup: {cold.Elapsed.TotalSeconds:0.000} s, {opened} Worker startup(s), {browser.Status}");
            Assert.Equal(ArchiveBrowserScope.Game, browser.BrowserScope);
            Assert.NotEmpty(browser.Resources);
            var tree = Assert.Single(browser.ArchiveFolders);
            Assert.Equal("Game", tree.Name);

            browser.Extension = ".mesh";
            var mesh = Stopwatch.StartNew();
            var startsBeforeSearch = opened;
            await browser.SearchAsync();
            output.WriteLine($"Game .mesh: {mesh.Elapsed.TotalSeconds:0.000} s, {opened - startsBeforeSearch} Worker startup(s), {browser.Status}");
            Assert.NotEmpty(browser.Resources);
            Assert.All(browser.Resources, result => Assert.Equal(".mesh", result.Entry.Extension));

            var folders = Stopwatch.StartNew();
            var beforeFolders = opened;
            await browser.LoadFolderAsync(tree);
            Assert.Contains(tree.Children, node => node.IsDirectory && !node.IsPlaceholder);
            output.WriteLine($"Game folders: {folders.Elapsed.TotalSeconds:0.000} s, {opened - beforeFolders} Worker startup(s), {browser.Status}");

            var baseSource = Assert.Single(browser.Archives, source => source.Path.EndsWith("/content/basegame_2_mainmenu.archive", StringComparison.Ordinal));
            browser.Filter = "h:3455029899320304452";
            browser.Extension = "";
            await browser.SelectArchiveAsync(baseSource);
            Assert.Equal(baseSource.Id, Assert.Single(browser.Resources).Archive.Id);

            var ep1Source = Assert.Single(browser.Archives, source => source.Path.EndsWith("/ep1/lang_en_text.archive", StringComparison.Ordinal));
            browser.Filter = "h:15467194099957894677";
            await browser.SelectArchiveAsync(ep1Source);
            Assert.Equal(ep1Source.Id, Assert.Single(browser.Resources).Archive.Id);

            await browser.SwitchBrowserScopeAsync(ArchiveBrowserScope.Mods);
            Assert.Equal(ArchiveBrowserScope.Mods, browser.BrowserScope);
            Assert.All(browser.Resources, resource => Assert.True(resource.Archive.Source is ArchiveSourceKind.LegacyMod or ArchiveSourceKind.RedMod));
            // Restrict All Sources to its first page and verify that it remains a separate browsing mode.
            browser.Filter = "";
            await browser.SwitchBrowserScopeAsync(ArchiveBrowserScope.AllSources);
            Assert.Equal(ArchiveBrowserScope.AllSources, browser.BrowserScope);
            Assert.NotEmpty(browser.Resources);
        }
        finally { cache.Delete(recursive: true); }
    }

    [RealInstallationFact]
    public async Task RescansAChangedListOfRealArchivesInDisposableInstallation()
    {
        var installation = Environment.GetEnvironmentVariable("WK_TEST_ASSET_INSTALLATION")!;
        var worker = Environment.GetEnvironmentVariable("WK_TEST_WORKER")!;
        var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "wk-ab-rescan-" + Guid.NewGuid().ToString("N")));
        try
        {
            var content = Directory.CreateDirectory(Path.Combine(root.FullName, "archive", "Mac", "content"));
            var ep1 = Directory.CreateDirectory(Path.Combine(root.FullName, "archive", "Mac", "ep1"));
            var initial = Path.Combine(content.FullName, "basegame_2_mainmenu.archive");
            File.Copy(Path.Combine(installation, "archive", "Mac", "content", "basegame_2_mainmenu.archive"), initial);
            var client = new WorkerClient(DeploymentValidator.CreateCurrent(worker), SandboxPlatformFactory.CreateCurrent());
            await using var workspace = new ArchiveWorkspace(client);
            var first = await workspace.AddInstallationAsync(root.FullName);
            var before = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new());
            Assert.Equal(53, before.Entries.Count);
            var hashes = before.Entries.Select(entry => entry.Key.Hash).ToHashSet();
            var index = await client.IndexDependenciesAsync(initial, CancellationToken.None);
            var edge = index.Rows.SelectMany(row => row.Targets.Where(hashes.Contains)
                .Select(target => (row.Source, Target: target))).First();
            var reverse = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game,
                new(Text: $"using:{edge.Target} > h:{edge.Source}"));
            Assert.Equal(initial, Assert.Single(reverse.Entries).Archive.Path);
            var forward = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game,
                new(Text: $"used_by:{edge.Source} > h:{edge.Target}"));
            Assert.Equal(initial, Assert.Single(forward.Entries).Archive.Path);

            var added = Path.Combine(ep1.FullName, "lang_en_text.archive");
            File.Copy(Path.Combine(installation, "archive", "Mac", "ep1", "lang_en_text.archive"), added);
            var second = await workspace.AddInstallationAsync(root.FullName);
            Assert.Equal(first[0].Id, second.Single(source => source.Path == initial).Id);
            var newResult = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new(Text: "h:15467194099957894677"));
            Assert.Equal(added, Assert.Single(newResult.Entries).Archive.Path);

            File.Delete(added);
            var after = await workspace.AddInstallationAsync(root.FullName);
            Assert.Equal(initial, Assert.Single(after).Path);
            Assert.Empty((await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, new(Text: "h:15467194099957894677"))).Entries);
        }
        finally { root.Delete(recursive: true); }
    }

    [RealInstallationFact]
    public async Task WorkerRejectsACacheRowWithTheWrongDepotIdentity()
    {
        var installation = Environment.GetEnvironmentVariable("WK_TEST_ASSET_INSTALLATION")!;
        var worker = Environment.GetEnvironmentVariable("WK_TEST_WORKER")!;
        var root = Directory.CreateTempSubdirectory("wk-stage1-inspector-");
        try
        {
            var store = new ArchiveProjectionStore(root.FullName, "test", new byte[32]);
            var opened = 0;
            var client = new WorkerClient(DeploymentValidator.CreateCurrent(worker), SandboxPlatformFactory.CreateCurrent(),
                trace: line => { if (line.StartsWith("request ", StringComparison.Ordinal) && line.Contains("op=OpenDocument", StringComparison.Ordinal)) opened++; });
            await using var workspace = new ArchiveWorkspace(client, projectionStore: store);
            var sources = await workspace.AddInstallationAsync(installation);
            var appearance = Assert.Single(sources, source => source.Path.EndsWith("basegame_4_appearance.archive", StringComparison.Ordinal));
            const ulong mesh = 2671184550619933470;
            Assert.True(store.Save(appearance.Path, appearance.Stamp, [new(mesh, "fake/wrong.mesh", 1, ".mesh")], default));
            var row = Assert.Single((await workspace.BrowseAsync(appearance.Id, new())).Entries);
            Assert.Equal("fake/wrong.mesh", row.Entry.Name);
            var error = await Assert.ThrowsAsync<DocumentOperationRejectedException>(() => workspace.OpenDocumentAsync(row));
            Assert.Contains("could not confirm", error.Message);
            Assert.Equal(1, opened);
            Assert.Empty(root.GetFiles("*.wkprojection"));
            var actual = Assert.Single((await workspace.BrowseAsync(appearance.Id, new(Text: $"h:{mesh}"))).Entries);
            Assert.Equal("fx_cutout.mesh", actual.Entry.DisplayName);
        }
        finally { root.Delete(recursive: true); }
    }

    private sealed class RealInstallationFactAttribute : FactAttribute
    {
        public RealInstallationFactAttribute()
        {
            if (!OperatingSystem.IsMacOS() || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WK_TEST_ASSET_INSTALLATION")) ||
                string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WK_TEST_WORKER")))
                Skip = "Set WK_TEST_ASSET_INSTALLATION and WK_TEST_WORKER for the native macOS Steam probe.";
        }
    }
}
