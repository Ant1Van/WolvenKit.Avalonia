using System.Diagnostics;
using System.Security.Cryptography;
using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Sandbox;
using WolvenKit.Presentation;
using WolvenKit.Projects;
using Xunit;
using Xunit.Abstractions;

namespace WolvenKit.Tests;

public sealed class ReaderParityTests(ITestOutputHelper output)
{
    [RealInstallation]
    public async Task CatalogsEveryRealInstallationSource()
    {
        var game = Environment.GetEnvironmentVariable("WK_TEST_ASSET_INSTALLATION")!;
        var worker = Environment.GetEnvironmentVariable("WK_TEST_WORKER")!;
        Assert.Equal(69, ArchiveSources.Scan(game).Archives.Count);
        var mac = new SamplingLauncher(SandboxPlatformFactory.CreateCurrent());
        var client = new WorkerClient(DeploymentValidator.CreateCurrent(worker), mac);
        var workspace = new ArchiveWorkspace(client);
        await using var browser = new WorkbenchViewModel(workspace, new ProjectStore([]));
        using var process = Process.GetCurrentProcess();
        var desktopBefore = process.WorkingSet64;
        var clock = Stopwatch.StartNew();
        await browser.AddInstallationAsync(game);
        Assert.NotEmpty(browser.Resources);
        output.WriteLine($"Cold first page: {clock.Elapsed.TotalSeconds:F3}s, Worker starts {mac.Starts}");
        var coldStarts = mac.Starts;
        clock.Restart();
        await browser.LoadFolderAsync(Assert.Single(browser.ArchiveFolders));
        output.WriteLine($"Cold cached-only root: {clock.Elapsed.TotalMilliseconds:F1}ms, starts={mac.Starts - coldStarts}");
        Assert.Equal(coldStarts, mac.Starts);
        clock.Restart();
        var result = await workspace.IndexInstallationAsync();
        output.WriteLine($"Remaining index: {clock.Elapsed.TotalSeconds:F3}s, {result.State}, {result.Detail}");
        foreach (var source in workspace.Archives)
            output.WriteLine($"{source.SourcePath}: {source.EntryCount} entries, {source.UnresolvedTypes} unresolved types");
        process.Refresh();
        output.WriteLine($"Workspace host RSS before/after: {desktopBefore / 1048576.0:F1}/{process.WorkingSet64 / 1048576.0:F1} MiB; Worker tree sampled peak {mac.Peak / 1048576.0:F1} MiB; projection estimate {workspace.CatalogBytes / 1048576.0:F1} MiB");
        Assert.Equal(ArchiveReadState.Complete, result.State);
        Assert.All(workspace.Archives, source => Assert.True(source.EntryCount > 0));
        Assert.Equal(69, mac.Starts);

        var starts = mac.Starts;
        clock.Restart();
        await browser.SwitchBrowserScopeAsync(ArchiveBrowserScope.Game);
        output.WriteLine($"Warm Game page: {clock.Elapsed.TotalMilliseconds:F1}ms");
        browser.ResetArchiveTree();
        clock.Restart();
        await browser.LoadFolderAsync(Assert.Single(browser.ArchiveFolders));
        output.WriteLine($"Warm folders: {clock.Elapsed.TotalMilliseconds:F1}ms");
        Assert.Contains(Assert.Single(browser.ArchiveFolders).Children, folder => !folder.IsPlaceholder);
        clock.Restart();
        browser.Extension = ".mesh";
        await browser.SearchAsync();
        output.WriteLine($"Warm mesh: {clock.Elapsed.TotalMilliseconds:F1}ms");
        Assert.NotEmpty(browser.Resources);
        Assert.All(browser.Resources, resource => Assert.Equal(".mesh", resource.Entry.Extension));
        foreach (var (kind, filter) in new[] { (ArchiveSourceKind.Base, "a:content/basegame_3_nightcity"), (ArchiveSourceKind.Expansion, "a:ep1/ep1_1_nightcity") })
        {
            browser.Filter = filter;
            await browser.SearchAsync();
            Assert.NotEmpty(browser.Resources);
            Assert.All(browser.Resources, resource => Assert.Equal(kind, resource.Archive.Source));
        }
        const string herrera = "base/vehicles/sport/v_sport1_herrera_outlaw/";
        async Task<FolderNode> FindFolderAsync(string path)
        {
            var node = Assert.Single(browser.ArchiveFolders);
            foreach (var part in path.Split('/'))
            {
                await browser.LoadFolderAsync(node);
                while (!node.Children.Any(item => item.Name == part) && node.Children.FirstOrDefault(item => item.IsMore) is { } more)
                    await browser.LoadFolderAsync(more);
                node = Assert.Single(node.Children, item => item.Name == part);
            }
            return node;
        }
        var proxy = await FindFolderAsync(herrera + "appearances/proxy");
        await browser.LoadFolderAsync(proxy);
        Assert.Equal("v_sport1_herrera_outlaw__basic_default", Assert.Single(proxy.Children).Name);
        browser.Extension = ".ent";
        await browser.ChooseFolderAsync(proxy.Children[0]);
        Assert.Equal("", browser.Extension);
        Assert.Equal(5, browser.Resources.Count);
        Assert.Contains(browser.Resources, item => item.Key.Hash == 15377130705066174156UL && item.TypeLabel == ".mesh");
        Assert.Equal(4, browser.Resources.Count(item => item.TypeLabel == ".xbm"));

        var meshFolder = await FindFolderAsync(herrera + "entities/meshes");
        await browser.LoadFolderAsync(meshFolder);
        await browser.ChooseFolderAsync(meshFolder);
        var meshCount = browser.Resources.Count(item => item.Entry.Extension == ".mesh");
        Assert.True(meshCount > 0);
        Assert.Contains(browser.Resources, item => item.Key.Hash == 2671184550619933470UL);
        Assert.Contains(browser.Resources, item => item.Entry.Extension == ".phys");
        var entOnly = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game,
            new(Extension: ".ent", Directory: meshFolder.Path, Recursive: false));
        Assert.Empty(entOnly.Entries);
        var meshOnly = await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game,
            new(Extension: ".mesh", Directory: meshFolder.Path, Recursive: false));
        Assert.Equal(meshCount, meshOnly.Entries.Count);
        output.WriteLine($"Herrera proxy: 5 files, 1 .mesh and 4 .xbm; base meshes: {browser.Resources.Count} direct files, {meshCount} .mesh, .ent filter yields 0");

        browser.Filter = "";
        browser.Extension = "";
        await browser.SwitchBrowserScopeAsync(ArchiveBrowserScope.Mods);
        Assert.NotEmpty(browser.Resources);
        Assert.All(browser.Resources, resource => Assert.Equal(ArchiveSourceKind.LegacyMod, resource.Archive.Source));
        await browser.SwitchBrowserScopeAsync(ArchiveBrowserScope.AllSources);
        Assert.NotEmpty(browser.Resources);
        clock.Restart();
        await browser.RescanInstallationAsync();
        output.WriteLine($"Unchanged Rescan: {clock.Elapsed.TotalMilliseconds:F1}ms; warm Worker starts: {mac.Starts - starts}");
        Assert.Equal(starts, mac.Starts);
    }

    [RealInstallation]
    public async Task StreamsRealStoredVideoAndDecodesGuardedKarkBuffer()
    {
        var root = Path.Combine(Environment.GetEnvironmentVariable("WK_TEST_ASSET_INSTALLATION")!, "archive", "Mac");
        var worker = Environment.GetEnvironmentVariable("WK_TEST_WORKER")!;
        await using var client = new WorkerClient(DeploymentValidator.CreateCurrent(worker), SandboxPlatformFactory.CreateCurrent());
        var stored = Path.Combine(root, "content", "basegame_1_engine.archive");
        const int bytes = 146378344;
        using var file = File.OpenRead(stored);
        file.Position = 828370944;
        using var reference = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        for (var remaining = bytes; remaining > 0;)
        {
            var count = Math.Min(remaining, buffer.Length);
            file.ReadExactly(buffer.AsSpan(0, count));
            reference.AppendData(buffer, 0, count);
            remaining -= count;
        }
        var digest = await client.DigestSegmentAsync(stored, 1084686538151826793UL, 0, decompress: true, default);
        Assert.Equal(bytes, digest.Length);
        Assert.Equal(Convert.ToHexString(reference.GetHashAndReset()), digest.Sha256);
        output.WriteLine($"Stored Bink: {digest.Length} {digest.Sha256}");

        var mod = await client.DigestSegmentAsync(Path.Combine(root, "mod", "audi_rs5.archive"),
            11889764198529434573UL, 1, decompress: true, default);
        Assert.Equal(92128152, mod.Length);
        Assert.Equal("FAF27805DE5F2038060523E335FFF643100DF815281745179A024D1CA87F17AC", mod.Sha256);
        output.WriteLine($"Guarded KARK: {mod.Length} {mod.Sha256}");
    }

    private sealed class SamplingLauncher(IWorkerSandboxLauncher backend) : IWorkerSandboxLauncher
    {
        public int Starts { get; private set; }
        public long Peak { get; private set; }

        public async ValueTask<IWorkerSandboxSession> StartAsync(WorkerSandboxRequest request, CancellationToken token)
        {
            var opened = await backend.StartAsync(request, token);
            Starts++;
            _ = Sample(opened);
            return opened;
        }

        private async Task Sample(IWorkerSandboxSession session)
        {
            while (!session.Completion.IsCompleted)
            {
                try
                {
                    var usage = await session.ReadResourceUsageAsync(CancellationToken.None);
                    if (usage.IsComplete) Peak = Math.Max(Peak, usage.TreeResidentBytes);
                }
                catch (Exception error) when (error is IOException or InvalidOperationException) { return; }
                await Task.Delay(100);
            }
        }
    }

    private sealed class RealInstallationAttribute : FactAttribute
    {
        public RealInstallationAttribute()
        {
            if (!OperatingSystem.IsMacOS() || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WK_TEST_ASSET_INSTALLATION")) ||
                string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WK_TEST_WORKER")))
                Skip = "Requires the local Steam macOS installation and packaged Worker.";
        }
    }
}
