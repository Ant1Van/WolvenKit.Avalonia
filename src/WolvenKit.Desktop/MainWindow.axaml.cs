using System.Security.Cryptography;
using Avalonia.Controls;
using WolvenKit.Relationships;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Common;
using WolvenKit.Core.Services;
using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Presentation;
using WolvenKit.Projects;
namespace WolvenKit.Desktop;

public partial class MainWindow : Window
{
    private readonly WorkbenchViewModel viewModel;
    private readonly RecentProjectsStore recentProjects;
    public MainWindow(string? initialArchive, ProjectStore projects, AppViewModel readerShell,
        IArchiveManager readerArchives, IModifierViewStateService readerModifiers,
        ISettingsManager readerSettings, IArchiveManagerLoader readerArchiveLoader)
    {
        InitializeComponent();
        var appSettings = ProfileAssetBrowser && Environment.GetEnvironmentVariable("WK_ASSET_BROWSER_PROFILE_SETTINGS") is { Length: > 0 } profileSettings
            ? Path.GetFullPath(profileSettings)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WolvenKit.Avalonia");
        ArchiveWorkspace workspace;
        var key = MacArchiveProjectionKey.TryGetOrCreate(ProfileAssetBrowser ? TraceAssetBrowser : null)
            ?? GetOrCreateLocalRelationshipKey(Path.Combine(appSettings, "relationships"));
        try
        {
            relationshipStore = key is null ? null : new RelationshipSnapshotStore(Path.Combine(appSettings, "relationships"), key);
            workspace = new ArchiveWorkspace(null, protectArchive: projects.ProtectArchive,
                schedulingTrace: ProfileAssetBrowser ? TraceAssetBrowser : null, relationships: relationshipStore,
                readerArchives: readerArchives, readerGameRoot: () => (readerArchives as IAppArchiveManager)?.RootNode,
                readerModRoots: () => (readerArchives as IAppArchiveManager)?.ModRoots ?? []);
        }
        finally { if (key is not null) CryptographicOperations.ZeroMemory(key); }
        recentProjects = new(Path.Combine(appSettings, "recent-projects.json"));
        viewModel = new(workspace, projects, recentProjects, new GameInstallationStore(Path.Combine(appSettings, "game-installation.json")));
        DataContext = viewModel;
        ConnectReaderDocuments(readerShell, readerArchives, readerModifiers);
        this.readerSettings = readerSettings;
        this.readerArchiveLoader = readerArchiveLoader;
        if (ProfileAssetBrowser)
        {
            viewModel.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(viewModel.CatalogIndexStatus))
                    TraceAssetBrowser($"catalog-status allocated={GC.GetTotalAllocatedBytes(false)} gc_heap={GC.GetGCMemoryInfo().HeapSizeBytes} {viewModel.CatalogIndexStatus}");
            };
        }
        ConnectArchivePresentation();
        ProjectExplorerHost.Connect(viewModel, () => WorkspaceTabs.SelectedIndex = 0,
            path => _ = OpenProjectFileAsync(path),
            path => _ = ConvertProjectFileToJsonAsync(path),
            path => _ = ConvertProjectFileFromJsonAsync(path),
            path => _ = CopyProjectRelativePathAsync(path),
            RevealInFileManager,
            path => _ = ExportProjectFileAsync(path),
            path => _ = ImportProjectFileAsync(path));
        AddHandler(TreeViewItem.ExpandedEvent, DirectoryExpanded);
        Opened += async (_, _) =>
        {
            if (initialArchive is not null) await viewModel.AddArchiveAsync(initialArchive);
            await MeasureAssetBrowserAsync("initial-page", viewModel.RestoreInstallationAsync, startup: true);
            await MeasureAssetBrowserAsync("reader-ready", LoadReaderInstallationAsync, startup: true);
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
            if (readerShell is { } shell)
            {
                var dirtyDocs = shell.DockedViews
                    .OfType<WolvenKit.App.ViewModels.Documents.RedDocumentViewModel>()
                    .Where(d => !d.IsReadOnly && d.IsDirty)
                    .ToArray();
                foreach (var dirty in dirtyDocs)
                {
                    if (!await ConfirmCloseDocumentAsync(dirty))
                    {
                        closing = false;
                        stateTimer.Start();
                        return;
                    }
                }
            }
            try
            {
                CloseReaderDocuments();
                await viewModel.DisposeAsync();
            }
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
            var candidates = ArchiveSources.DetectCandidates();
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
                await LoadReaderInstallationAsync();
                }
        }
        catch (Exception error) { viewModel.ReportError(error.Message); }
    }
    private async void RescanInstallation(object? sender, RoutedEventArgs e)
    {
        await viewModel.RescanInstallationAsync();
        await LoadReaderInstallationAsync();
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
    private async void CloseArchive(object? sender, RoutedEventArgs e)
    {
        var source = viewModel.SelectedArchive;
        await viewModel.CloseArchiveAsync();
        if (source is not null && viewModel.Archives.All(archive => archive.Id != source.Id))
            RemoveReaderArchive(source.Path);
    }
    private async void BrowseGame(object? sender, RoutedEventArgs e) => await viewModel.SwitchBrowserScopeAsync(ArchiveBrowserScope.Game);
    private async void BrowseMods(object? sender, RoutedEventArgs e) => await viewModel.SwitchBrowserScopeAsync(ArchiveBrowserScope.Mods);
    private async void BrowseAllSources(object? sender, RoutedEventArgs e) => await viewModel.SwitchBrowserScopeAsync(ArchiveBrowserScope.AllSources);
    private async void ClearCatalogFilters(object? sender, RoutedEventArgs e) => await viewModel.ClearCatalogFiltersAsync();
    private async void ApplySearch(object? sender, RoutedEventArgs e) => await MeasureAssetBrowserAsync("search", viewModel.SearchAsync);
    private async void NextPage(object? sender, RoutedEventArgs e) => await viewModel.NextPageAsync();
    private async void PreviousPage(object? sender, RoutedEventArgs e) => await viewModel.PreviousPageAsync();
    private async void ArchiveSelected(object? sender, SelectionChangedEventArgs e)
    { if (viewModel is not null && !viewModel.IsBusy && e.AddedItems.OfType<ArchiveDescriptor>().FirstOrDefault() is { } item) await viewModel.SelectArchiveAsync(item); }
    private async void GoToResourceFolder(object? sender, RoutedEventArgs e)
    {
        if (ResourceList.SelectedItem is WorkspaceResource resource)
            await viewModel.GoToResourceFolderAsync(resource);
    }
    private async void FolderSelected(object? sender, SelectionChangedEventArgs e)
    { if (viewModel is not null && !viewModel.IsBusy && e.AddedItems.OfType<FolderNode>().FirstOrDefault() is { } item) await MeasureAssetBrowserAsync("select-folder", () => viewModel.ChooseFolderAsync(item)); }
    private async void DirectoryExpanded(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TreeViewItem { DataContext: FolderNode { Scope: FolderScope.Archive } node })
            await MeasureAssetBrowserAsync("expand-folder", () => viewModel.LoadFolderAsync(node));
    }
    private static byte[] GetOrCreateLocalRelationshipKey(string relationshipsDir)
    {
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(relationshipsDir);
        else
        {
            const UnixFileMode ownerOnlyDir = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Directory.CreateDirectory(relationshipsDir, ownerOnlyDir);
            File.SetUnixFileMode(relationshipsDir, ownerOnlyDir);
        }
        var keyFile = Path.Combine(relationshipsDir, "local.key");
        if (File.Exists(keyFile))
        {
            var existing = File.ReadAllBytes(keyFile);
            if (existing.Length == 32) return existing;
        }
        var created = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(keyFile, created);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(keyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return created;
    }

    private void DependencySelected(object? sender, SelectionChangedEventArgs e)
    {
        if (viewModel is not null && !viewModel.IsBusy && e.AddedItems.OfType<ImportMetadata>().FirstOrDefault() is { } item)
        {
            if (sender is ListBox list) list.SelectedItem = null;
            readerShell?.OpenFileFromDepotPath(item.Hash);
        }
    }
}
