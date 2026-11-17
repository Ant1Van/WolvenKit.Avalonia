using System.Security.Cryptography;
using Avalonia.Controls;
using WolvenKit.Relationships;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Presentation;
using WolvenKit.Projects;
using WolvenKit.Sandbox;
#if WK_WINDOWS_W6_DIAGNOSTIC
using WolvenKit.Sandbox.Windows;
#endif
namespace WolvenKit.Desktop;

public partial class MainWindow : Window
{
    private readonly WorkbenchViewModel viewModel;
    private readonly RecentProjectsStore recentProjects;
    public MainWindow() : this(null) { }
    public MainWindow(string? initialArchive)
    {
        InitializeComponent();
        var projects = ProjectStore.CreateDefault();
#if WK_WINDOWS_W6_DIAGNOSTIC
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("W6 diagnostics require Windows.");
        Title += " — Windows W6 Diagnostic";
        var workerRoot = Path.Combine(AppContext.BaseDirectory, "worker");
        var deployment = DeploymentValidator.Create(Path.Combine(workerRoot, "WolvenKit.Worker.dll"),
            Path.Combine(workerRoot, "WolvenKit.Worker.exe"));
        using var manifest = typeof(MainWindow).Assembly.GetManifestResourceStream("W6.Worker.SHA256SUMS")
            ?? throw new InvalidDataException("The W6 Worker manifest is missing.");
        using var manifestBytes = new MemoryStream();
        manifest.CopyTo(manifestBytes);
        IWorkerSandboxLauncher launcher = new WindowsW6WorkerLauncher(manifestBytes.ToArray());
#else
        var deployment = DeploymentValidator.CreateCurrent(Path.Combine(AppContext.BaseDirectory, "worker", "WolvenKit.Worker.dll"));
        var launcher = SandboxPlatformFactory.CreateCurrent();
#endif
#if WK_GUI_LAB
        var worker = new WorkerClient(deployment, launcher,
            trace: message => Console.Error.WriteLine($"WKQA_WORKER ticks={System.Diagnostics.Stopwatch.GetTimestamp()} {message}"),
            beforeResponse: HoldLabResponse);
#else
        var worker = new WorkerClient(deployment, launcher, trace: ProfileAssetBrowser ? TraceAssetBrowser : null);
#endif
        var appSettings = ProfileAssetBrowser && Environment.GetEnvironmentVariable("WK_ASSET_BROWSER_PROFILE_SETTINGS") is { Length: > 0 } profileSettings
            ? Path.GetFullPath(profileSettings)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WolvenKit.Avalonia");
        ArchiveWorkspace workspace;
        var key = MacArchiveProjectionKey.TryGetOrCreate(ProfileAssetBrowser ? TraceAssetBrowser : null);
        try
        {
            relationshipStore = key is null ? null : new RelationshipSnapshotStore(Path.Combine(appSettings, "relationships"), key);
            workspace = new ArchiveWorkspace(worker, protectArchive: projects.ProtectArchive,
                projectionStore: CreateProjectionStore(appSettings, key),
                schedulingTrace: ProfileAssetBrowser ? TraceAssetBrowser : null, relationships: relationshipStore);
        }
        finally { if (key is not null) CryptographicOperations.ZeroMemory(key); }
        recentProjects = new(Path.Combine(appSettings, "recent-projects.json"));
        viewModel = new(workspace, projects, recentProjects, new GameInstallationStore(Path.Combine(appSettings, "game-installation.json")));
        DataContext = viewModel;
        if (ProfileAssetBrowser)
        {
            viewModel.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(viewModel.CatalogIndexStatus))
                    TraceAssetBrowser($"catalog-status allocated={GC.GetTotalAllocatedBytes(false)} gc_heap={GC.GetGCMemoryInfo().HeapSizeBytes} {viewModel.CatalogIndexStatus}");
            };
        }
        ConnectArchivePresentation();
        ProjectExplorerHost.Connect(viewModel, () => WorkspaceTabs.SelectedIndex = 0);
        AddHandler(TreeViewItem.ExpandedEvent, DirectoryExpanded);
        AddHandler(TreeViewItem.CollapsedEvent, PropertyCollapsed);
        Opened += async (_, _) =>
        {
            if (initialArchive is not null) await viewModel.AddArchiveAsync(initialArchive);
            await MeasureAssetBrowserAsync("initial-page", viewModel.RestoreInstallationAsync, startup: true);
            viewModel.StartCatalogIndexing();
        };
        var stateTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        stateTimer.Tick += (_, _) =>
        {
            if (!viewModel.IsBusy) viewModel.FlushWorkspaceState();
        };
        stateTimer.Start();
        var closing = false;
        var disposed = false;
        Closing += async (_, e) =>
        {
            if (disposed)
                return;
            e.Cancel = true;
            if (closing)
                return;
            closing = true;
            stateTimer.Stop();
            await Task.Yield();
            try { await viewModel.DisposeAsync(); }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceError(error.ToString());
#if WK_WINDOWS_W6_DIAGNOSTIC
                Console.Error.WriteLine($"W6_CLOSE_ERROR {error.GetType().Name}: {error.Message}");
#endif
            }
            disposed = true;
            Close();
        };
        KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Escape) { viewModel.CancelCommand.Execute(null); e.Handled = true; }
            if (e.Key == Key.O && (e.KeyModifiers.HasFlag(KeyModifiers.Meta) || e.KeyModifiers.HasFlag(KeyModifiers.Control))) { await PickArchive(); e.Handled = true; }
        };
    }
#if WK_GUI_LAB
    private static Task HoldLabResponse(string path, WorkerRequest request, CancellationToken token)
    {
        var root = Environment.GetEnvironmentVariable("WKQA_INSTALLATION_FIXTURE");
        if (string.IsNullOrEmpty(root) || !File.Exists(Path.Combine(root, ".wkqa-acceptance")) ||
            Path.GetRelativePath(root, path).StartsWith("..", StringComparison.Ordinal))
            return Task.CompletedTask;

        if (request is { Operation: WorkerOperation.QueryArchive, Query.Text: "r:^base/wkqa/page" }
            || request is { Operation: WorkerOperation.DocumentChildren, NodeId: "root/1", Offset: 200 })
        {
            Console.Error.WriteLine($"WKQA_WORKER hold op={request.Operation} offset={request.Offset}");
            return Task.Delay(TimeSpan.FromSeconds(8), token);
        }
        return Task.CompletedTask;
    }
#endif
    private async Task PickArchive()
    {
        if (viewModel.IsBusy) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Add a Cyberpunk 2077 Archive",
                AllowMultiple = false,
                FileTypeFilter = [new("Cyberpunk 2077 Archive") { Patterns = ["*.archive"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) await viewModel.AddArchiveAsync(path);
        }
        catch (Exception ex) { viewModel.ReportError(ex.Message); }
    }
    private async void AddInstallation(object? sender, RoutedEventArgs e)
    {
        if (viewModel.IsBusy) return;
        try
        {
#if WK_GUI_LAB
            var labFixture = Environment.GetEnvironmentVariable("WKQA_INSTALLATION_FIXTURE");
            var candidates = string.IsNullOrEmpty(labFixture)
                ? ArchiveSources.DetectCandidates() : new[] { Path.GetFullPath(labFixture) };
#else
            var candidates = ArchiveSources.DetectCandidates();
#endif
            var suggestedPath = viewModel.InstallationRoot is { } saved && Directory.Exists(saved)
                ? saved : candidates.Count == 1 ? candidates[0] : null;
            var suggestion = suggestedPath is null ? null : await StorageProvider.TryGetFolderFromPathAsync(new Uri(suggestedPath));
            var folders = await StorageProvider.OpenFolderPickerAsync(new()
            {
                Title = "Select Cyberpunk 2077 Installation",
                AllowMultiple = false,
                SuggestedStartLocation = suggestion,
            });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path)
            {
                await viewModel.AddInstallationAsync(path);
                viewModel.StartCatalogIndexing();
            }
        }
        catch (Exception error) { viewModel.ReportError(error.Message); }
    }
    private async void RescanInstallation(object? sender, RoutedEventArgs e)
    {
        await viewModel.RescanInstallationAsync();
        viewModel.StartCatalogIndexing();
    }
    private async void AddArchive(object? sender, RoutedEventArgs e) => await PickArchive();
    private async void NewProject(object? sender, RoutedEventArgs e)
    {
        if (viewModel.IsBusy) return;
        try
        {
            var defaults = NewProjectDefaults.Load();
            var wizard = new NewProjectWizard(defaults);
            if (!await wizard.ShowDialog<bool>(this)) return;
            await viewModel.CreateProjectAsync(wizard.Model.Parent, wizard.Model.Metadata);
            if (!viewModel.HasError && viewModel.HasProject)
                defaults.Remember(wizard.Model);
        }
        catch (Exception ex) { viewModel.ReportError(ex.Message); }
    }
    private async void OpenProject(object? sender, RoutedEventArgs e)
    {
        if (viewModel.IsBusy) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Open a WolvenKit Project",
                AllowMultiple = false,
                FileTypeFilter = [new("WolvenKit Project") { Patterns = ["*.cpmodproj"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) await viewModel.OpenProjectAsync(path);
        }
        catch (Exception ex) { viewModel.ReportError(ex.Message); }
    }
    private async void ShowRecentProjects(object? sender, RoutedEventArgs e)
    {
        if (!viewModel.IsBusy) await new RecentProjectsDialog(viewModel, recentProjects).ShowDialog(this);
    }
    private async void ShowProjectSettings(object? sender, RoutedEventArgs e)
    {
        if (viewModel.IsBusy || viewModel.BeginProjectSettings() is not { } draft) return;
        await new ProjectSettingsDialog(viewModel, draft).ShowDialog(this);
    }
    private async void ShowLegacyMigration(object? sender, RoutedEventArgs e)
    {
        if (viewModel.IsBusy || !viewModel.HasProject) return;
        try
        {
            using var migration = viewModel.BeginLegacyMigration();
            var dialog = new LegacyMigrationDialog(viewModel, migration);
            await dialog.ShowDialog(this);
        }
        catch (Exception error) { viewModel.ReportError(error.Message); }
    }
    private void CloseProject(object? sender, RoutedEventArgs e) => viewModel.CloseProject();
    private async void RefreshProject(object? sender, RoutedEventArgs e) => await viewModel.RefreshProjectAsync();
    private void ResetArchiveTree(object? sender, RoutedEventArgs e) => viewModel.ResetArchiveTree();
    private async void CloseArchive(object? sender, RoutedEventArgs e) => await viewModel.CloseArchiveAsync();
    private async void BrowseGame(object? sender, RoutedEventArgs e) => await viewModel.SwitchBrowserScopeAsync(ArchiveBrowserScope.Game);
    private async void BrowseMods(object? sender, RoutedEventArgs e) => await viewModel.SwitchBrowserScopeAsync(ArchiveBrowserScope.Mods);
    private async void BrowseAllSources(object? sender, RoutedEventArgs e) => await viewModel.SwitchBrowserScopeAsync(ArchiveBrowserScope.AllSources);
    private async void ClearCatalogFilters(object? sender, RoutedEventArgs e) => await viewModel.ClearCatalogFiltersAsync();
    private async void ApplySearch(object? sender, RoutedEventArgs e) => await MeasureAssetBrowserAsync("search", viewModel.SearchAsync);
    private async void NextPage(object? sender, RoutedEventArgs e) => await viewModel.NextPageAsync();
    private async void PreviousPage(object? sender, RoutedEventArgs e) => await viewModel.PreviousPageAsync();
    private async void ReloadDocument(object? sender, RoutedEventArgs e) => await viewModel.ReloadDocumentAsync();
    private async void CloseDocument(object? sender, RoutedEventArgs e) => await viewModel.CloseDocumentAsync();
    private async void FindProperties(object? sender, RoutedEventArgs e) => await viewModel.FindPropertiesAsync();
    private async void ArchiveSelected(object? sender, SelectionChangedEventArgs e)
    { if (viewModel is not null && !viewModel.IsBusy && e.AddedItems.OfType<ArchiveDescriptor>().FirstOrDefault() is { } item) await viewModel.SelectArchiveAsync(item); }
    private async void GoToResourceFolder(object? sender, RoutedEventArgs e)
    {
        if (ResourceList.SelectedItem is WorkspaceResource resource)
            await viewModel.GoToResourceFolderAsync(resource);
    }
    private async void DocumentSelected(object? sender, SelectionChangedEventArgs e)
    { if (viewModel is not null && !viewModel.IsBusy && e.AddedItems.OfType<ReadOnlyDocument>().FirstOrDefault() is { } item) await MeasureAssetBrowserAsync("activate-document", () => viewModel.ActivateDocumentAsync(item)); }
    private async void FolderSelected(object? sender, SelectionChangedEventArgs e)
    { if (viewModel is not null && !viewModel.IsBusy && e.AddedItems.OfType<FolderNode>().FirstOrDefault() is { } item) await MeasureAssetBrowserAsync("select-folder", () => viewModel.ChooseFolderAsync(item)); }
    private async void DirectoryExpanded(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TreeViewItem { DataContext: FolderNode { Scope: FolderScope.Archive } node })
            await MeasureAssetBrowserAsync("expand-folder", () => viewModel.LoadFolderAsync(node));
        else if (e.Source is TreeViewItem { DataContext: PropertyNode property } &&
            PropertyTreeExpansion.Record(property, expanded: true))
            await viewModel.ExpandPropertyAsync(property);
    }
    private void PropertyCollapsed(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TreeViewItem { DataContext: PropertyNode property })
            PropertyTreeExpansion.Record(property, expanded: false);
    }
    private async void PropertySelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.OfType<PropertyNode>().FirstOrDefault() is not { } item) return;
        if (item.NodeId.StartsWith("page:", StringComparison.Ordinal))
        {
            if (sender is TreeView tree) tree.SelectedItem = null;
            await viewModel.ExpandPropertyAsync(item);
        }
        else viewModel.FocusProperty(item);
    }
    private async void SearchPropertySelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.OfType<PropertyNode>().FirstOrDefault() is { } hit)
            await viewModel.NavigatePropertyAsync(hit, SelectPropertyInTree);
    }

    private bool SelectPropertyInTree(IReadOnlyList<PropertyNode> ancestry)
    {
        ItemsControl parent = PropertyTree;
        for (var level = 0; level < ancestry.Count; level++)
        {
            var node = ancestry[level];
            var isTarget = level == ancestry.Count - 1;
            if (!isTarget) PropertyTreeExpansion.Record(node, expanded: true);
            PropertyTree.UpdateLayout();
            if (parent.ContainerFromItem(node) is not TreeViewItem container)
                return false;
            if (isTarget)
            {
                PropertyTree.SelectedItem = node;
                container.BringIntoView();
                return ReferenceEquals(PropertyTree.SelectedItem, node);
            }
            container.SetCurrentValue(TreeViewItem.IsExpandedProperty, true);
            parent = container;
        }
        return false;
    }
    private async void FindUses(object? sender, RoutedEventArgs e) =>
        await MeasureAssetBrowserAsync("find-uses", () => viewModel.FindDependenciesAsync(DependencyDirection.UsedBy));
    private async void FindUsing(object? sender, RoutedEventArgs e) =>
        await MeasureAssetBrowserAsync("find-using", () => viewModel.FindDependenciesAsync(DependencyDirection.Using));
    private async void PreviousDependencyPage(object? sender, RoutedEventArgs e) =>
        await viewModel.PageDependenciesAsync(-1);
    private async void NextDependencyPage(object? sender, RoutedEventArgs e) =>
        await viewModel.PageDependenciesAsync(1);

    private async void DependencyResultSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (viewModel is not null && !viewModel.IsBusy && e.AddedItems.OfType<WorkspaceResource>().FirstOrDefault() is { } item)
        {
            if (sender is ListBox list) list.SelectedItem = null;
            await viewModel.OpenDependencyResultAsync(item);
        }
    }

    private async void DependencySelected(object? sender, SelectionChangedEventArgs e)
    {
        if (viewModel is not null && !viewModel.IsBusy && e.AddedItems.OfType<ImportMetadata>().FirstOrDefault() is { } item)
        {
            if (sender is ListBox list) list.SelectedItem = null;
            await viewModel.OpenDependencyAsync(item);
        }
    }
}
