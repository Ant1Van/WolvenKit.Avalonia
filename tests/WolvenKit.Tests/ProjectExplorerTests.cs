using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Presentation;
using WolvenKit.Projects;
using Xunit;

namespace WolvenKit.Tests;

public sealed class ProjectExplorerTests
{
    [Fact]
    public async Task WorkspaceRestoresLegacyFileDirectoryAndSelectionPastFirstPage()
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(27) ||
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.Arm64) return;
        using var fixture = new Fixture();
        var file = Path.Combine(fixture.Root, "Mod.cpmodproj");
        await File.WriteAllTextAsync(file, "<CP77Mod><Name>Mod</Name></CP77Mod>");
        var raw = Directory.CreateDirectory(Path.Combine(fixture.Root, "files", "Raw")).FullName;
        for (var i = 0; i < 130; i++) Directory.CreateDirectory(Path.Combine(raw, $"branch{i:000}"));
        var target = Path.Combine(raw, "branch125");
        for (var i = 0; i < 130; i++) File.WriteAllText(Path.Combine(target, $"item{i:000}.txt"), "");
        var sidecar = Directory.CreateDirectory(Path.Combine(fixture.Root, ".projectFiles")).FullName;
        File.WriteAllText(Path.Combine(sidecar, "fileTreeState.json"), """{"Raw":true,"Raw\\branch125":true,"..\\outside":true}""");

        await using (var vm = new WorkbenchViewModel(new(new Gateway()), new ProjectStore([])))
        {
            await vm.OpenProjectAsync(file);
            var explorer = vm.ProjectExplorer;
            var root = Assert.Single(explorer.Roots);
            Assert.Equal("files", root.Path);
            var rawNode = root.Children.Single(node => node.Name == "Raw");
            Assert.True(rawNode.IsExpanded);
            var branch = rawNode.Children.Single(node => node.Name == "branch125");
            Assert.True(branch.IsExpanded);
            explorer.SelectFolder(branch);
            explorer.ListMode = true;
            explorer.TurnPage(1);
            explorer.SelectedList = explorer.Entries.Single(item => item.Name == "item125.txt");
            vm.CloseProject();
        }
        await using var reopened = new WorkbenchViewModel(new(new Gateway()), new ProjectStore([]));
        await reopened.OpenProjectAsync(file);
        Assert.True(reopened.ProjectExplorer.ListMode);
        Assert.Equal("files/Raw/branch125", reopened.ProjectExplorer.CurrentFolder);
        Assert.Equal("item125.txt", reopened.ProjectExplorer.SelectedList?.Name);
        Assert.DoesNotContain("files/", File.ReadAllText(Path.Combine(sidecar, "fileTreeState.json")));
    }

    [Fact]
    public async Task WorkspaceWriteKeepsXmlAndRejectsExternalUpdates()
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(27) ||
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.Arm64) return;
        using var fixture = new Fixture();
        var file = Path.Combine(fixture.Root, "Mod.cpmodproj");
        var state = Path.Combine(Directory.CreateDirectory(Path.Combine(fixture.Root, ".projectFiles")).FullName, "fileTreeState.json");
        File.WriteAllText(state, "{}");
        await using var vm = new WorkbenchViewModel(new(new Gateway()), new ProjectStore([]));
        await OpenFixtureAsync(vm, file, "Mod");
        var xml = File.ReadAllText(file);
        var root = Assert.Single(vm.ProjectExplorer.Roots);
        vm.ProjectExplorer.SetExpanded(root, true);
        var raw = root.Children.Single(item => item.Name == "raw");
        vm.ProjectExplorer.SetExpanded(raw, true);
        vm.FlushWorkspaceState();
        Assert.Contains("\"raw\":true", File.ReadAllText(state));

        const string external = """{"from-another-program":true}""";
        File.WriteAllText(state, external);
        vm.ProjectExplorer.SetExpanded(raw, false);
        vm.FlushWorkspaceState();
        Assert.Contains("changed", vm.ProjectExplorer.Warning, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(external, File.ReadAllText(state));
        Assert.Equal(xml, File.ReadAllText(file));
    }

    [Fact]
    public async Task WorkspaceDoesNotWriteOrCreateModernStateWhileLegacyStateExists()
    {
        using var fixture = new Fixture();
        var file = Path.Combine(fixture.Root, "Mod.cpmodproj");
        var legacy = Path.Combine(fixture.Root, "fileTreeState.json");
        const string state = """{"archive":true}""";
        File.WriteAllText(legacy, state);
        await using var vm = new WorkbenchViewModel(new(new Gateway()), new ProjectStore([]));
        await OpenFixtureAsync(vm, file, "Mod");
        Assert.True(Assert.Single(vm.ProjectExplorer.Roots).Children.Single(node => node.Name == "archive").IsExpanded);
        vm.ProjectExplorer.ListMode = true;
        vm.CloseProject();
        Assert.Equal(state, File.ReadAllText(legacy));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, ".projectFiles")));
    }

    [Fact]
    public async Task FinderMetadataIsHiddenInTreeListRefreshAndWatcher()
    {
        if (!OperatingSystem.IsMacOS()) return;
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        await using var vm = new WorkbenchViewModel(new(new Gateway()), store);
        await OpenFixtureAsync(vm, Path.Combine(fixture.Root, "Mod.cpmodproj"), "Mod");
        var explorer = vm.ProjectExplorer;
        var rawPath = Path.Combine(store.Current!.SourcePath, "raw");
        var finder = Path.Combine(rawPath, ".DS_Store");
        var visible = Path.Combine(rawPath, "visible.txt");
        File.WriteAllText(finder, "finder metadata");
        File.WriteAllText(visible, "ordinary file");
        File.WriteAllText(Path.Combine(rawPath, ".gitignore"), "user file");
        var root = Assert.Single(explorer.Roots);
        explorer.Load(root);
        var raw = root.Children.Single(n => n.Name == "raw");
        explorer.Load(raw);
        explorer.SelectFolder(raw);

        void CheckVisibleFiles()
        {
            string[] names = [".gitignore", "visible.txt"];
            Assert.Equal(names, raw.Children.Select(entry => entry.Name));
            Assert.Equal(names, explorer.Entries.Select(entry => entry.Name));
        }
        CheckVisibleFiles();
        explorer.Refresh();
        CheckVisibleFiles();
        Assert.Equal("finder metadata", File.ReadAllText(finder));

        async Task RenameAndReconcile(string from, string to)
        {
            var changed = new TaskCompletionSource<ProjectChanges>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Observe(ProjectChanges batch)
            {
                if (batch.Paths.Contains("source/raw/" + Path.GetFileName(to))) changed.TrySetResult(batch);
            }
            explorer.Changed += Observe;
            try
            {
                File.Move(from, to);
                Assert.True(explorer.Reconcile(await changed.Task.WaitAsync(TimeSpan.FromSeconds(8))));
            }
            finally { explorer.Changed -= Observe; }
        }

        var renamed = Path.Combine(rawPath, "from-finder.txt");
        await RenameAndReconcile(finder, renamed);
        Assert.Contains(explorer.Entries, entry => entry.Name == "from-finder.txt");
        Assert.Contains(raw.Children, entry => entry.Name == "from-finder.txt");
        await RenameAndReconcile(renamed, finder);
        CheckVisibleFiles();
        Assert.Equal("finder metadata", File.ReadAllText(finder));
    }

    [Fact]
    public async Task FinderMetadataDoesNotConsumeAPageSlot()
    {
        if (!OperatingSystem.IsMacOS()) return;
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        await using var vm = new WorkbenchViewModel(new(new Gateway()), store);
        await OpenFixtureAsync(vm, Path.Combine(fixture.Root, "Mod.cpmodproj"), "Mod");
        var rawPath = Path.Combine(store.Current!.SourcePath, "raw");
        File.WriteAllText(Path.Combine(rawPath, ".DS_Store"), "metadata");
        for (var i = 0; i < 100; i++) File.WriteAllText(Path.Combine(rawPath, $"item{i:D3}.txt"), "");
        var explorer = vm.ProjectExplorer;
        var root = Assert.Single(explorer.Roots);
        explorer.Load(root);
        var raw = root.Children.Single(n => n.Name == "raw");
        explorer.Load(raw);
        explorer.SelectFolder(raw);
        Assert.Equal(100, raw.Children.Count);
        Assert.Equal("item099.txt", raw.Children.Last().Name);
        Assert.Equal(100, explorer.Entries.Count);
        Assert.Equal("item099.txt", explorer.Entries.Last().Name);
        explorer.TurnPage(1);
        Assert.Equal("item000.txt", explorer.Entries.First().Name);
    }

    [Fact]
    public async Task WorkbenchActivatesThePublishedNewProject()
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(27) ||
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.Arm64) return;
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        await using var vm = new WorkbenchViewModel(new(new Gateway()), store);
        await vm.CreateProjectAsync(fixture.Root, new("Example", "Display", Version: "1.0.0"));
        Assert.Empty(vm.Error);
        Assert.Equal(Path.Combine(fixture.Root, "Example", "Example.cpmodproj"), store.Current?.FilePath);
        Assert.Equal("Display", vm.BeginProjectSettings()!.ModName);
        var root = Assert.Single(vm.ProjectExplorer.Roots);
        Assert.Equal("source", root.Path);
        vm.ProjectExplorer.Load(root);
        Assert.Equal(new[] { "archive", "raw", "resources" }, root.Children.Select(child => child.Name));
        Assert.True(await vm.SaveProjectSettingsAsync(vm.BeginProjectSettings()!));
        Assert.Empty(vm.Error);
    }

    [Fact]
    public async Task WatcherRefreshUsesCurrentSessionAndRetainsLoadedFolder()
    {
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        await using var vm = new WorkbenchViewModel(new(new Gateway()), store);
        await OpenFixtureAsync(vm, Path.Combine(fixture.Root, "First", "First.cpmodproj"), "First");
        var explorer = vm.ProjectExplorer;
        var root = Assert.Single(explorer.Roots);
        explorer.Load(root);
        var raw = root.Children.Single(n => n.Name == "raw");
        explorer.SelectFolder(raw);
        var changed = new TaskCompletionSource<ProjectChanges>(TaskCreationOptions.RunContinuationsAsynchronously);
        explorer.Changed += batch => { if (batch.Paths.Contains("source/raw")) changed.TrySetResult(batch); };
        File.WriteAllText(Path.Combine(fixture.Root, "First", "source", "raw", "watched.txt"), "fixture");
        var changes = await changed.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.True(explorer.Reconcile(changes));
        Assert.Same(raw, root.Children.Single(n => n.Name == "raw"));
        Assert.Contains(explorer.Entries, n => n.Name == "watched.txt");

        await OpenFixtureAsync(vm, Path.Combine(fixture.Root, "Second", "Second.cpmodproj"), "Second");
        Assert.False(explorer.Reconcile(changes));
        Assert.Equal("Second", Assert.Single(explorer.Roots).Name);
        Assert.DoesNotContain(explorer.Entries, n => n.Name == "watched.txt");
    }

    [Fact]
    public async Task WorkbenchApplyInvokesTheServiceAndRefreshesTheVisibleList()
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(27) || System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.Arm64)
            return;
        using var fixture = new Fixture();
        await using var vm = new WorkbenchViewModel(new(new Gateway()), new ProjectStore([]));
        await OpenFixtureAsync(vm, Path.Combine(fixture.Root, "Mod.cpmodproj"), "Mod");
        var root = Assert.Single(vm.ProjectExplorer.Roots);
        vm.ProjectExplorer.Load(root);
        vm.ProjectExplorer.SelectFolder(root.Children.Single(n => n.Name == "resources"));
        var plan = await vm.PreviewProjectAsync([new(ProjectMutationKind.NewFile, "gui", NewFile: ProjectNewFileType.ArchiveXl)]);
        Assert.NotNull(plan);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(fixture.Root, "source", "resources")));
        var result = await vm.ApplyProjectAsync(plan, new Dictionary<int, ProjectConflictDecision>(), false);
        Assert.Equal(ProjectOperationState.Completed, result?.State);
        Assert.Equal(0, new FileInfo(Path.Combine(fixture.Root, "source/resources/gui.archive.xl")).Length);
        Assert.Contains(vm.ProjectExplorer.Entries, x => x.Name == "gui.archive.xl");

        var trash = await vm.PreviewProjectAsync([new(ProjectMutationKind.Trash, "source/resources/gui.archive.xl")]);
        Assert.NotNull(trash);
        Assert.Equal(ProjectItemState.Ready, Assert.Single(trash!.Items).State);
        Assert.True(File.Exists(Path.Combine(fixture.Root, "source/resources/gui.archive.xl")));
    }

    [Fact]
    public async Task AssetBrowserUsesExactDepotPathAndPreservesTheOpenDocument()
    {
        using var fixture = new Fixture();
        var wanted = new ResourceEntry(11, "base/target/entry.mesh", 12, ".mesh");
        var other = new ResourceEntry(12, "base/other/entry.mesh", 12, ".mesh");
        var gateway = new CatalogGateway(wanted, other);
        await using var vm = new WorkbenchViewModel(new ArchiveWorkspace(gateway, cacheCapacity: 4), new ProjectStore([]));
        var first = Path.Combine(fixture.Root, "first.archive");
        var second = Path.Combine(fixture.Root, "second.archive");
        File.WriteAllText(first, "first archive fixture");
        File.WriteAllText(second, "second archive fixture");
        await vm.AddArchiveAsync(first);
        await vm.AddArchiveAsync(second);
        await vm.OpenResourceAsync(vm.Resources.Single(item => item.Entry.Hash == other.Hash));
        var current = Assert.Single(vm.Documents);
        var revision = current.TreeVersion;
        var projectFile = Path.Combine(fixture.Root, "mod", "Mod.cpmodproj");
        await OpenFixtureAsync(vm, projectFile, "Mod");
        var dir = Directory.CreateDirectory(Path.Combine(fixture.Root, "mod/source/archive/base/target"));
        File.WriteAllText(Path.Combine(dir.FullName, "entry.mesh"), "project fixture");
        var root = Assert.Single(vm.ProjectExplorer.Roots);
        vm.ProjectExplorer.Load(root);
        var node = root.Children.Single(x => x.Name == "archive");
        foreach (var folder in new[] { "base", "target", "entry.mesh" })
        {
            vm.ProjectExplorer.Load(node);
            node = node.Children.Single(x => x.Name == folder);
        }
        Assert.True(await vm.FindProjectResourceAsync(node));
        var hit = Assert.Single(vm.Resources);
        Assert.Equal(wanted.Hash, hit.Entry.Hash);
        Assert.Equal(first, hit.Archive.Path);
        Assert.Same(current, vm.SelectedDocument);
        Assert.Equal(revision, current.TreeVersion);
    }

    [Fact]
    public async Task WatcherOverflowRequestsARescanForItsOwnSession()
    {
        using var fixture = new Fixture();
        var session = Guid.NewGuid();
        using var monitor = new ProjectChangeMonitor(fixture.Root, session);
        var observed = new TaskCompletionSource<ProjectChanges>(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.Changed += batch => observed.TrySetResult(batch);
        monitor.RequestRescan();
        var result = await observed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(session, result.Session);
        Assert.True(result.Rescan);
        Assert.Empty(result.Paths);
    }

    private static async Task OpenFixtureAsync(WorkbenchViewModel vm, string file, string name)
    {
        await ProjectFixture.CreateAsync(new ProjectStore([]), file, new(name, name));
        await vm.OpenProjectAsync(file);
        Assert.Empty(vm.Error);
    }

    private sealed class CatalogGateway(ResourceEntry wanted, ResourceEntry other) : IArchiveQueryService
    {
        public Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token)
        {
            var entries = new[] { wanted, other };
            var matches = query.Text.StartsWith("r:", StringComparison.Ordinal)
                ? entries.Where(item => System.Text.RegularExpressions.Regex.IsMatch(item.Name, query.Text[2..])).ToArray()
                : entries;
            return Task.FromResult(new ArchivePage(Path.GetFileName(path), entries.Length, matches.Length, query.Offset,
                matches.Skip(query.Offset).Take(query.Limit).ToArray(), [], 0));
        }

        public Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token) =>
            Task.FromResult(new ResourceDocument(other.Name, "mesh", [], [], 0, 0));
        public Task<ArchiveListing> OpenAsync(string path, CancellationToken token) => throw new NotSupportedException();
        public Task ReleaseAsync(CancellationToken token = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Gateway : IArchiveQueryService
    {
        public Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token) => throw new NotSupportedException();
        public Task<ArchiveListing> OpenAsync(string path, CancellationToken token) => throw new NotSupportedException();
        public Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token) => throw new NotSupportedException();
        public Task ReleaseAsync(CancellationToken token = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Fixture : IDisposable
    {
        internal string Root { get; }
        internal Fixture()
        {
            var path = Directory.CreateTempSubdirectory("wk-a07-view-").FullName;
            Root = path.StartsWith("/var/", StringComparison.Ordinal) ? "/private" + path : path;
        }
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
