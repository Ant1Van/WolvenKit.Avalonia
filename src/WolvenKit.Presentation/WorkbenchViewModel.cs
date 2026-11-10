using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Projects;
namespace WolvenKit.Presentation;

/// <summary>Presentation state/commands only. Project IO, catalog queries and documents belong to independent services.</summary>
public sealed partial class WorkbenchViewModel : ObservableObject, IAsyncDisposable
{
    private readonly ArchiveWorkspace workspace;
    private readonly ProjectStore projects;
    private CancellationTokenSource? operation;
    private PropertyNode? isolated, focused;
    private Guid? lastDocument;
    private string directory = "";
    private int offset;
    private ArchiveDescriptor? selectedArchive;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string error = "";
    [ObservableProperty] private string status = "Add an archive or open a local project.";
    [ObservableProperty] private string filter = "";
    [ObservableProperty] private string extension = "";
    [ObservableProperty] private string knownRootType = "";
    [ObservableProperty] private bool searchAllArchives;
    [ObservableProperty] private string propertySearch = "";
    [ObservableProperty] private string author = "";
    [ObservableProperty] private string version = "";
    [ObservableProperty] private string modName = "";
    [ObservableProperty] private string description = "";
    [ObservableProperty] private IReadOnlyList<WorkspaceResource> resources = [];
    [ObservableProperty] private IReadOnlyList<PropertyNode> propertyHits = [];
    [ObservableProperty] private int matchCount;
    public WorkbenchViewModel(ArchiveWorkspace workspace, ProjectStore projects)
    { this.workspace = workspace; this.projects = projects; CancelCommand = new RelayCommand(() => operation?.Cancel(), () => IsBusy); }
    public RelayCommand CancelCommand { get; }
    public bool CanOperate => !IsBusy;
    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool HasProject => projects.Current is not null;
    public string ProjectName => projects.Current?.Metadata.Name ?? "No project open";
    public string ProjectLocation => projects.Current is { } p ? System.IO.Path.GetFileName(p.FilePath) + " · " + System.IO.Path.GetFileName(p.SourcePath) : "Project files are separate from the game installation.";
    public string ProjectWarnings => string.Join("\n", projects.Current?.Warnings ?? []);
    public IReadOnlyList<ArchiveDescriptor> Archives => workspace.Archives;
    public ArchiveDescriptor? SelectedArchive { get => selectedArchive; private set => SetProperty(ref selectedArchive, value); }
    public ObservableCollection<FolderNode> ArchiveFolders { get; } = [];
    public ObservableCollection<FolderNode> ProjectFolders { get; } = [];
    public IReadOnlyList<ReadOnlyDocument> Documents => workspace.Documents;
    public ReadOnlyDocument? SelectedDocument => workspace.ActiveDocument;
    public string DocumentTitle => SelectedDocument?.Name ?? "Resource Properties";
    public string DocumentInfo => SelectedDocument?.Content is { } d ? $"{d.RootType} · {SelectedDocument.State} · CR2W {d.Metadata?.Version} · Buffers: {d.BufferCount} · Reference slots: {d.ImportCount} · Dependencies: {d.Metadata?.Imports.Count ?? 0}" : SelectedDocument?.Error ?? "Select a resource to inspect its read-only CR2W data.";
    public string ClassHierarchy => string.Join(" → ", SelectedDocument?.Content?.Metadata?.ClassHierarchy ?? []);
    public string Diagnostics => string.Join("\n", SelectedDocument?.Content?.Diagnostics ?? []);
    public IReadOnlyList<PropertyNode> Properties => isolated is { } p ? [p] : SelectedDocument?.Content?.Properties ?? [];
    public IReadOnlyList<ImportMetadata> Imports => SelectedDocument?.Content?.Metadata?.Imports ?? [];
    public IReadOnlyList<BufferMetadata> Buffers => SelectedDocument?.Content?.Metadata?.Buffers ?? [];
    public string NodeDetails => focused is { } p ? $"{p.Path}\nRED: {p.Metadata?.RedType ?? p.Type} · Declared by: {p.Metadata?.DeclaringType} · Ordinal: {p.Metadata?.Ordinal} · {p.Kind}\nReader path: {p.Metadata?.ReaderPath}" : "Select a property to see its metadata. Search covers the loaded document snapshot.";
    public string PageStatus => MatchCount == 0 ? "No matches" : $"{offset + 1}–{offset + Resources.Count} of {MatchCount}";
    partial void OnIsBusyChanged(bool value) { CancelCommand.NotifyCanExecuteChanged(); OnPropertyChanged(nameof(CanOperate)); }
    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    public Task AddArchiveAsync(string path) => Run(async token =>
    {
        var archive = await workspace.AddAsync(path, token); SelectedArchive = archive; directory = ""; offset = 0; Filter = ""; Extension = ""; KnownRootType = "";
        RebuildArchiveRoots(); await Refresh(token); Status = $"Connected {archive.Name}. Archives in workspace: {Archives.Count}.";
    });
    public Task SelectArchiveAsync(ArchiveDescriptor descriptor) => SelectedArchive?.Id == descriptor.Id ? Task.CompletedTask : Run(async token => { SelectedArchive = descriptor; directory = ""; offset = 0; await Refresh(token); });
    public Task CloseArchiveAsync() => Run(async token =>
    {
        if (SelectedArchive is null) return; await workspace.RemoveAsync(SelectedArchive.Id, token); SelectedArchive = workspace.Archives.FirstOrDefault();
        directory = ""; offset = 0; RebuildArchiveRoots(); await Refresh(token); Status = "Removed the archive and closed its documents.";
    });
    public Task SearchAsync() => Run(async token => { offset = 0; await Refresh(token); });
    public Task NextPageAsync() => Run(async token => { if (offset + Resources.Count < MatchCount) offset += 100; await Refresh(token); });
    public Task PreviousPageAsync() => Run(async token => { offset = Math.Max(0, offset - 100); await Refresh(token); });
    public Task ChooseFolderAsync(FolderNode node) => Run(async token =>
    {
        if (node.IsPlaceholder) return;
        if (node.IsMore) { await LoadFolder(node, token); return; }
        if (node.Scope != FolderScope.Archive) return;
        SelectedArchive = Archives.Single(a => a.Id == node.ArchiveId); SearchAllArchives = false; directory = node.Path; offset = 0; await Refresh(token);
    });
    public Task LoadFolderAsync(FolderNode node) => Run(token => LoadFolder(node, token));
    private async Task LoadFolder(FolderNode node, CancellationToken token)
    {
        if (node.IsPlaceholder || (!node.IsDirectory && !node.IsMore) || node.IsLoaded) return;
        var parent = node.IsMore ? node.Parent! : node;
        var children = new List<FolderNode>(); int total;
        if (node.Scope == FolderScope.Archive)
        {
            var page = await workspace.BrowseAsync(node.ArchiveId, new(Directory: node.Path, Recursive: false, FolderOffset: node.Offset), token: token);
            total = page.DirectoryCount;
            children.AddRange(page.Directories.Select(d => new FolderNode($"{d.Name} ({d.ResourceCount})", d.Path, node.Scope, node.ArchiveId, parent: parent)));
        }
        else
        {
            if (projects.Current is not { } project) return;
            var page = projects.ListDirectory(project, node.Path, node.Offset); total = page.Total;
            children.AddRange(page.Entries.Select(e => new FolderNode(e.Name, e.RelativePath, node.Scope, isDirectory: e.IsDirectory, parent: parent)));
        }
        if (CountFolders(ArchiveFolders) + CountFolders(ProjectFolders) - (node.IsMore ? 1 : CountFolders(parent.Children)) + CountFolders(children) + 1 > 4096)
            throw new InvalidOperationException("The tree reached its 4,096-node limit. Reset the tree or remove an archive.");
        if (!node.IsMore) parent.Children.Clear(); else parent.Children.Remove(node);
        foreach (var child in children) parent.Children.Add(child);
        if (node.Offset + children.Count < total) parent.Children.Add(new("More…", node.Path, node.Scope, node.ArchiveId, false, parent, true, node.Offset + children.Count));
        node.IsLoaded = true;
    }
    private static int CountFolders(IEnumerable<FolderNode> roots)
    {
        var stack = new Stack<FolderNode>(roots); var count = 0;
        while (stack.TryPop(out var node)) { count++; foreach (var child in node.Children) stack.Push(child); }
        return count;
    }
    public void ResetArchiveTree() { if (IsBusy) return; ArchiveFolders.Clear(); RebuildArchiveRoots(); }
    private async Task Refresh(CancellationToken token)
    {
        if (SelectedArchive is null) { Resources = []; MatchCount = 0; return; }
        var query = new ArchiveQuery(Filter, Extension, SearchAllArchives ? "" : directory, DirectoryRecursive(), offset, 100);
        var page = SearchAllArchives ? await workspace.BrowseAllAsync(query, KnownRootType, token) : await workspace.BrowseAsync(SelectedArchive.Id, query, KnownRootType, token);
        Resources = page.Entries; MatchCount = page.MatchCount; Status = PageStatus + " · " + (SearchAllArchives ? "all connected archives" : directory.Length == 0 ? SelectedArchive.Name : directory);
    }
    private bool DirectoryRecursive() => directory.Length == 0 || SearchAllArchives;
    private void RebuildArchiveRoots()
    {
        foreach (var old in ArchiveFolders.Where(n => !Archives.Any(a => a.Id == n.ArchiveId)).ToArray()) ArchiveFolders.Remove(old);
        foreach (var archive in Archives.Where(a => !ArchiveFolders.Any(n => n.ArchiveId == a.Id))) ArchiveFolders.Add(new(archive.Name, "", FolderScope.Archive, archive.Id));
    }
    public Task OpenResourceAsync(WorkspaceResource resource) => Run(async token =>
    { isolated = null; focused = null; PropertyHits = []; PropertySearch = ""; await workspace.OpenDocumentAsync(resource.Archive.Id, resource.Entry, token); Status = "Document opened read-only."; });
    public Task ActivateDocumentAsync(ReadOnlyDocument document) => SelectedDocument?.Id == document.Id ? Task.CompletedTask : Run(async token => { await workspace.ActivateAsync(document.Id, token); Error = document.Error ?? ""; });
    public Task CloseDocumentAsync() => Run(async token => { if (SelectedDocument is { } doc) await workspace.CloseDocumentAsync(doc.Id, token); });
    public Task OpenDependencyAsync(ImportMetadata dependency) => Run(async token =>
    {
        var query = new ArchiveQuery(Text: "h:" + dependency.Hash);
        var page = await workspace.BrowseAllAsync(query, token: token);
        if (page.MatchCount == 1) { var resource = page.Entries[0]; await workspace.OpenDocumentAsync(resource.Archive.Id, resource.Entry, token); }
        else { Resources = page.Entries; MatchCount = page.MatchCount; offset = 0; Status = page.MatchCount == 0 ? "The dependency was not found in the connected archives." : "Select a dependency match from the resource list."; }
    });
    public void FindProperties() { PropertyHits = DocumentNavigation.Search(SelectedDocument?.Content?.Properties ?? [], PropertySearch); Status = $"Properties found: {PropertyHits.Count}. Search covers the loaded document snapshot."; }
    public void FocusProperty(PropertyNode node) { focused = node; OnPropertyChanged(nameof(NodeDetails)); }
    public void NavigateProperty(PropertyNode node) { isolated = node; FocusProperty(node); OnPropertyChanged(nameof(Properties)); }
    public void ShowRoot() { isolated = null; focused = null; OnPropertyChanged(nameof(Properties)); OnPropertyChanged(nameof(NodeDetails)); }

    public Task CreateProjectAsync(string path) => Run(async token =>
    { var name = System.IO.Path.GetFileNameWithoutExtension(path); await projects.CreateAsync(path, new(name, name), token); LoadProjectView(); Status = "Local project created outside the game installation."; });
    public Task OpenProjectAsync(string path) => Run(async token => { await projects.OpenAsync(path, token); LoadProjectView(); Status = "Project opened without migrating files."; });
    public Task SaveProjectAsync() => Run(async token =>
    {
        if (projects.Current is not { } project) throw new InvalidOperationException("Open a project first.");
        await projects.SaveAsync(project, project.Metadata with { Author = Author, Version = Version, ModName = ModName, Description = Description }, token);
        Status = "Saved .cpmodproj metadata. Game resources are unchanged.";
    });
    public void CloseProject() { if (IsBusy) return; projects.Close(); ProjectFolders.Clear(); Author = ""; Version = ""; ModName = ""; Description = ""; Notify(); }
    public Task RefreshProjectAsync() => Run(_ => { LoadProjectView(); return Task.CompletedTask; });
    private void LoadProjectView()
    {
        ProjectFolders.Clear(); if (projects.Current is not { } project) return;
        Author = project.Metadata.Author ?? ""; Version = project.Metadata.Version ?? ""; Description = project.Metadata.Description ?? ""; ModName = project.Metadata.ModName;
        ProjectFolders.Add(new(project.Metadata.Name, "", FolderScope.Project));
    }
    public void ReportError(string message) { Error = message; Status = "Operation failed."; }
    private async Task Run(Func<CancellationToken, Task> action)
    {
        if (IsBusy) return; using var cts = new CancellationTokenSource(); operation = cts; IsBusy = true; Error = "";
        try { await action(cts.Token); }
        catch (OperationCanceledException) { Status = "Operation canceled."; }
        catch (Exception ex) { Error = ex.Message; Status = "Operation failed. Try again or choose another file."; }
        finally { operation = null; try { Notify(); } finally { IsBusy = false; } }
    }
    private void Notify()
    {
        if (lastDocument != SelectedDocument?.Id) { lastDocument = SelectedDocument?.Id; isolated = null; focused = null; PropertyHits = []; PropertySearch = ""; }
        foreach (var name in new[] { nameof(Archives), nameof(SelectedArchive), nameof(Documents), nameof(SelectedDocument), nameof(Properties), nameof(DocumentTitle), nameof(DocumentInfo), nameof(ClassHierarchy), nameof(Diagnostics), nameof(Imports), nameof(Buffers), nameof(NodeDetails), nameof(PageStatus), nameof(HasProject), nameof(ProjectName), nameof(ProjectLocation), nameof(ProjectWarnings) }) OnPropertyChanged(name);
    }
    public async ValueTask DisposeAsync() { operation?.Cancel(); await workspace.DisposeAsync(); projects.Close(); }
}
