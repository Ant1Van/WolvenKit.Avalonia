using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Presentation;
using WolvenKit.Projects;
namespace WolvenKit.Desktop;

public partial class MainWindow : Window
{
    private readonly WorkbenchViewModel viewModel;
    public MainWindow() : this(null) { }
    public MainWindow(string? initialArchive)
    {
        InitializeComponent();
        var projects = ProjectStore.CreateDefault();
        var workspace = new ArchiveWorkspace(new WorkerClient(Path.Combine(AppContext.BaseDirectory, "worker", "WolvenKit.Worker.dll")), protectArchive: projects.ProtectArchive);
        viewModel = new(workspace, projects); DataContext = viewModel;
        AddHandler(TreeViewItem.ExpandedEvent, DirectoryExpanded);
        if (initialArchive is not null) Opened += async (_, _) => await viewModel.AddArchiveAsync(initialArchive);
        Closed += async (_, _) => await viewModel.DisposeAsync();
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
    private async void AddArchive(object? sender, RoutedEventArgs e) => await PickArchive();
    private async void NewProject(object? sender, RoutedEventArgs e)
    {
        if (viewModel.IsBusy) return;
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = "Create a WolvenKit Project",
                SuggestedFileName = "NewProject.cpmodproj",
                DefaultExtension = "cpmodproj",
                FileTypeChoices = [new("WolvenKit Project") { Patterns = ["*.cpmodproj"] }]
            });
            if (file?.TryGetLocalPath() is { } path) await viewModel.CreateProjectAsync(path);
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
    private async void SaveProject(object? sender, RoutedEventArgs e) => await viewModel.SaveProjectAsync();
    private void CloseProject(object? sender, RoutedEventArgs e) => viewModel.CloseProject();
    private async void RefreshProject(object? sender, RoutedEventArgs e) => await viewModel.RefreshProjectAsync();
    private void ResetArchiveTree(object? sender, RoutedEventArgs e) => viewModel.ResetArchiveTree();
    private async void CloseArchive(object? sender, RoutedEventArgs e) => await viewModel.CloseArchiveAsync();
    private async void ApplySearch(object? sender, RoutedEventArgs e) => await viewModel.SearchAsync();
    private async void NextPage(object? sender, RoutedEventArgs e) => await viewModel.NextPageAsync();
    private async void PreviousPage(object? sender, RoutedEventArgs e) => await viewModel.PreviousPageAsync();
    private async void CloseDocument(object? sender, RoutedEventArgs e) => await viewModel.CloseDocumentAsync();
    private void FindProperties(object? sender, RoutedEventArgs e) => viewModel.FindProperties();
    private void ShowRoot(object? sender, RoutedEventArgs e) => viewModel.ShowRoot();
    private async void ArchiveSelected(object? sender, SelectionChangedEventArgs e)
    { if (viewModel is not null && !viewModel.IsBusy && e.AddedItems.OfType<ArchiveDescriptor>().FirstOrDefault() is { } item) await viewModel.SelectArchiveAsync(item); }
    private async void ResourceSelected(object? sender, SelectionChangedEventArgs e)
    { if (viewModel is not null && !viewModel.IsBusy && e.AddedItems.OfType<WorkspaceResource>().FirstOrDefault() is { } item) await viewModel.OpenResourceAsync(item); }
    private async void DocumentSelected(object? sender, SelectionChangedEventArgs e)
    { if (viewModel is not null && !viewModel.IsBusy && e.AddedItems.OfType<ReadOnlyDocument>().FirstOrDefault() is { } item) await viewModel.ActivateDocumentAsync(item); }
    private async void FolderSelected(object? sender, SelectionChangedEventArgs e)
    { if (viewModel is not null && !viewModel.IsBusy && e.AddedItems.OfType<FolderNode>().FirstOrDefault() is { } item) await viewModel.ChooseFolderAsync(item); }
    private async void DirectoryExpanded(object? sender, RoutedEventArgs e)
    { if (e.Source is TreeViewItem { DataContext: FolderNode node }) await viewModel.LoadFolderAsync(node); }
    private void PropertySelected(object? sender, SelectionChangedEventArgs e)
    { if (e.AddedItems.OfType<PropertyNode>().FirstOrDefault() is { } item) viewModel.FocusProperty(item); }
    private void SearchPropertySelected(object? sender, SelectionChangedEventArgs e)
    { if (e.AddedItems.OfType<PropertyNode>().FirstOrDefault() is { } item) viewModel.NavigateProperty(item); }
    private async void DependencySelected(object? sender, SelectionChangedEventArgs e)
    { if (viewModel is not null && !viewModel.IsBusy && e.AddedItems.OfType<ImportMetadata>().FirstOrDefault() is { } item) await viewModel.OpenDependencyAsync(item); }
}
