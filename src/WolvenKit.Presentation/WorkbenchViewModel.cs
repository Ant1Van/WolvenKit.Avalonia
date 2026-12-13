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
    private readonly RecentProjectsStore? recentProjects;
    private readonly GameInstallationStore? installationStore;
    private GameInstallation? savedInstallation;
    public bool CanRescanInstallation => CanOperate && savedInstallation is not null;
    public string InstallationButtonText => savedInstallation is null ? "Choose Installation…" : "Change Installation…";
    public string? InstallationRoot => savedInstallation?.Root;
    private CancellationTokenSource? operation;
    private PropertyNode? focused;
    private Guid? lastDocument;
    private long? lastTreeVersion;
    private string directory = "";
    private int offset;
    private int dependencyOffset, dependencyCount;
    private bool dependencyHasMore;
    private DependencyDirection dependencyDirection;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasHistoricalCatalogResults))]
    private IReadOnlyList<WorkspaceResource> historicalCatalogResults = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasHistoricalDependencyResults))]
    private IReadOnlyList<WorkspaceResource> historicalDependencyResults = [];
    public bool HasHistoricalCatalogResults => HistoricalCatalogResults.Count != 0;
    public bool HasHistoricalDependencyResults => HistoricalDependencyResults.Count != 0;

    public Task RunRelationshipMaintenanceAsync(Func<CancellationToken, Task<string>> action) =>
        Run(async token => Status = await action(token), "Preparing relationship data…");

    public IReadOnlyList<(string Id, RelationshipArchive Source)> RelationshipSources() => workspace.RelationshipSources();

    public Task<ArchiveWorkspace.RelationshipGeneration> GenerateArchiveRelationshipsAsync(string archiveId,
        Action<RelationshipArchive> begin, Action<ulong, IReadOnlyList<ulong>, bool> save, Action<int, int>? progress,
        CancellationToken token) => workspace.GenerateRelationshipsAsync(archiveId, begin, save, progress, token);

    private DependencyCoverage? catalogDependencyCoverage;
    private (WorkspaceResource Source, DependencyDirection Direction)? catalogDependencySearch;
    private ArchiveCoverage? catalogCoverage;
    private bool hasMoreCatalog;
    [ObservableProperty] private ArchiveBrowserScope browserScope = ArchiveBrowserScope.Archive;
    public string BrowserScopeLabel => BrowserScope == ArchiveBrowserScope.AllSources ? "All Sources" : BrowserScope.ToString();
    public bool ShowCatalogPaging => !workspace.UsesDirectReader;
    public bool CanNextCatalogPage => hasMoreCatalog ||
        (selectedCatalogFolder is null && offset + Resources.Count < MatchCount);
    public string NextCatalogLabel => catalogCoverage?.CanContinue == true && Resources.Count < 100 ? "Continue" : "Next";
    private ArchiveDescriptor? selectedArchive;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string error = "";
    [ObservableProperty] private string status = "Add an archive or open a local project.";
    [ObservableProperty] private string filter = "";
    [ObservableProperty] private string extension = "";
    [ObservableProperty] private string knownRootType = "";
    [ObservableProperty] private bool searchAllArchives;
    [ObservableProperty] private string propertySearch = "";
    [ObservableProperty] private IReadOnlyList<WorkspaceResource> resources = [];
    [ObservableProperty] private IReadOnlyList<PropertyNode> propertyHits = [];
    [ObservableProperty] private int matchCount;
    [ObservableProperty] private IReadOnlyList<WorkspaceResource> dependencyResults = [];
    [ObservableProperty] private string dependencyStatus = "";
    public WorkbenchViewModel(ArchiveWorkspace workspace, ProjectStore projects, RecentProjectsStore? recentProjects = null,
        GameInstallationStore? installationStore = null)
    {
        this.workspace = workspace;
        this.projects = projects;
        this.recentProjects = recentProjects;
        this.installationStore = installationStore;
        ProjectExplorer = new ProjectExplorerViewModel(projects);
        workspace.DocumentLoading += ShowDocumentLoading;
        CancelCommand = new RelayCommand(CancelActiveWork, () => IsBusy || catalogIndexing is not null);
    }

    private void ShowDocumentLoading()
    {
        focused = null;
        PropertyHits = [];
        ResetDependencies();
        foreach (var name in new[] { nameof(SelectedDocument), nameof(DocumentTitle), nameof(DocumentInfo),
                     nameof(Properties), nameof(Diagnostics), nameof(ClassHierarchy), nameof(Imports), nameof(ImportHeading), nameof(Buffers), nameof(NodeDetails), nameof(HasReadyDocument) })
            OnPropertyChanged(name);
    }
    public RelayCommand CancelCommand { get; }
    public bool CanOperate => !IsBusy;
    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool HasProject => projects.Current is not null;
    public string ProjectName => projects.Current?.Metadata.Name ?? "No project open";
    public string ProjectLocation => projects.Current is { } p ? System.IO.Path.GetFileName(p.FilePath) + " · " + System.IO.Path.GetFileName(p.SourcePath) : "Project files are separate from the game installation.";
    public string? ProjectRootPath => projects.Current?.RootPath;
    public string? ProjectSourcePath => projects.Current?.SourcePath;
    public string? ProjectModDirectory => projects.Current is { } p ? System.IO.Path.Combine(p.SourcePath, "archive") : null;
    public string ProjectWarnings => string.Join("\n", projects.Current?.Warnings ?? []);
    public IReadOnlyList<ArchiveDescriptor> Archives => workspace.Archives;
    public ArchiveDescriptor? SelectedArchive { get => selectedArchive; private set => SetProperty(ref selectedArchive, value); }
    public ObservableCollection<FolderNode> ArchiveFolders { get; } = [];
    public ProjectExplorerViewModel ProjectExplorer { get; }
    public ObservableCollection<FolderNode> ProjectFolders => ProjectExplorer.Roots;
    public IReadOnlyList<ReadOnlyDocument> Documents => workspace.Documents;
    public ReadOnlyDocument? SelectedDocument => workspace.ActiveDocument;
    public string DocumentTitle => SelectedDocument?.Name ?? "Resource Properties";
    public string DocumentInfo => SelectedDocument switch
    {
        { State: DocumentState.Loading } => "Loading document…",
        { State: DocumentState.Ready, Content: { } content } document when !workspace.CanExpandDocument(document)
            => $"{content.RootType} · Loaded properties available. New pages reopen the document.",
        { Content: { } content } document => $"{content.RootType} · {document.State} · CR2W {content.Metadata?.Version} · Buffers: {content.BufferCount} · Reference slots: {content.ImportCount} · Dependencies: {content.Metadata?.Imports.Count ?? 0}",
        { Error: { } message } => message,
        _ => "Select a resource to inspect its read-only CR2W data."
    };
    public string ClassHierarchy => string.Join(" → ", SelectedDocument?.Content?.Metadata?.ClassHierarchy ?? []);
    public string Diagnostics => string.Join("\n", SelectedDocument?.Content?.Diagnostics ?? []);
    public IReadOnlyList<PropertyNode> Properties => SelectedDocument?.Content?.Properties ?? [];
    public IReadOnlyList<ImportMetadata> Imports => SelectedDocument?.Content?.Metadata?.Imports ?? [];
    public IReadOnlyList<BufferMetadata> Buffers => SelectedDocument?.Content?.Metadata?.Buffers ?? [];
    public string NodeDetails => focused is { } p ? $"{p.Path}\nRED: {p.Metadata?.RedType ?? p.Type} · Declared by: {p.Metadata?.DeclaringType} · Ordinal: {p.Metadata?.Ordinal} · {p.Kind}\nReader path: {p.Metadata?.ReaderPath ?? "Unavailable"}" : "Select a property to see its metadata.";
    public string ImportHeading => SelectedDocument?.Content?.Metadata?.ImportsPartial == true
        ? "Document imports (truncated)" : "Document imports";
    public bool HasReadyDocument => SelectedDocument?.State == DocumentState.Ready;
    public bool HasPreviousDependencyPage => dependencyOffset > 0;
    public bool HasNextDependencyPage => dependencyHasMore || dependencyOffset + DependencyResults.Count < dependencyCount;
    public string PageStatus
    {
        get
        {
            if (catalogCoverage is { } catalog && catalog.State != ArchiveReadState.Complete)
            {
                var range = Resources.Count == 0 ? "" : $"{offset + 1}–{offset + Resources.Count} · ";
                var dependencies = catalogDependencyCoverage is { } data ? " · " + DependencySummary(data, MatchCount) : "";
                return $"{range}{catalog.State} · {catalog.Detail}{dependencies}";
            }
            return catalogDependencyCoverage is { } coverage ? DependencySummary(coverage, MatchCount)
                : MatchCount == 0 ? selectedCatalogFolder is null ? "No matches" : "No files in this folder" : $"{offset + 1}–{offset + Resources.Count} of {MatchCount}";
        }
    }
    partial void OnBrowserScopeChanged(ArchiveBrowserScope value) => OnPropertyChanged(nameof(BrowserScopeLabel));
    partial void OnSearchAllArchivesChanged(bool value)
    {
        if (value) BrowserScope = ArchiveBrowserScope.AllSources;
        else if (BrowserScope == ArchiveBrowserScope.AllSources) BrowserScope = ArchiveBrowserScope.Archive;
    }
    partial void OnIsBusyChanged(bool value) { CancelCommand.NotifyCanExecuteChanged(); OnPropertyChanged(nameof(CanOperate)); OnPropertyChanged(nameof(CanRescanInstallation)); }
    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    public Task AddArchiveAsync(string path) => Run(async token =>
    {
        var archive = await workspace.AddAsync(path, token); BrowserScope = ArchiveBrowserScope.Archive; SearchAllArchives = false; SelectedArchive = archive; directory = ""; offset = 0; Filter = ""; Extension = ""; KnownRootType = "";
        RebuildArchiveRoots(); await Refresh(token); Status = $"Connected {archive.Name}. Archives in workspace: {Archives.Count}.";
    });
    public Task AddInstallationAsync(string root) => Run(token => LoadInstallationAsync(root, null, save: true, token),
        "Finding Cyberpunk 2077 archives…");

    public Task RestoreInstallationAsync() => Run(async token =>
    {
        savedInstallation = installationStore?.Load();
        if (savedInstallation is { } saved)
        {
            await LoadInstallationAsync(saved.Root, saved.Layout, save: false, token);
            return;
        }

        var candidates = await Task.Run(() =>
        {
            var valid = new List<GameInstallation>();
            foreach (var candidate in ArchiveSources.DetectCandidates())
            {
                token.ThrowIfCancellationRequested();
                try { valid.Add(ArchiveSources.Scan(candidate, token).Installation); }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { }
                if (valid.Count == 2) break;
            }
            return valid;
        }, token);
        if (candidates.Count == 1)
            await LoadInstallationAsync(candidates[0].Root, candidates[0].Layout, save: true, token);
        else
            Status = candidates.Count == 0
                ? "Cyberpunk 2077 was not found. Choose its installation or add individual archives."
                : "Multiple Cyberpunk 2077 installations were found. Choose the one to browse.";
    }, "Looking for Cyberpunk 2077…");

    public Task RescanInstallationAsync() => savedInstallation is { } saved
        ? Run(token => LoadInstallationAsync(saved.Root, saved.Layout, save: false, token), "Rescanning Cyberpunk 2077…")
        : RestoreInstallationAsync();

    private async Task LoadInstallationAsync(string root, ArchiveLayout? layout, bool save, CancellationToken token)
    {
        Action<GameInstallation>? persist = save && installationStore is { } store ? store.Save : null;
        IReadOnlyList<ArchiveDescriptor> sources;
        var previousInstallationVersion = workspace.InstallationVersion;
        try
        {
            sources = await workspace.AddInstallationAsync(root, token, layout, persist);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            Error = error.Message;
            Status = "Installation unavailable. Retry Rescan or choose another installation.";
            return;
        }
        if (previousInstallationVersion == workspace.InstallationVersion)
        {
            savedInstallation = workspace.Installation;
            Status = "Installation unchanged. Existing catalog and selection retained.";
            return;
        }
        var changedInstallation = savedInstallation != workspace.Installation;
        savedInstallation = workspace.Installation;
        var previousId = SelectedArchive?.Id;
        SelectedArchive = Archives.FirstOrDefault(archive => archive.Id == previousId) ??
            sources.FirstOrDefault(archive => archive.Source is ArchiveSourceKind.Base or ArchiveSourceKind.Expansion);
        if (previousId is null || (BrowserScope == ArchiveBrowserScope.Archive && SelectedArchive?.Id != previousId))
        {
            BrowserScope = ArchiveBrowserScope.Game;
            SearchAllArchives = false;
            directory = "";
            offset = 0;
        }
        if (changedInstallation || BrowserScope != ArchiveBrowserScope.Archive)
        {
            directory = "";
            offset = 0;
        }
        InvalidateArchiveFolderView();
        ArchiveFolders.Clear();
        RebuildArchiveRoots();
        ClearCatalogResults();
        await Refresh(token, allowCold: catalogIndexing is null);
        if (workspace.InstallationWarnings.Count != 0 && string.IsNullOrEmpty(Error))
            Error = string.Join("\n", workspace.InstallationWarnings.Take(10));
    }

    public Task SwitchBrowserScopeAsync(ArchiveBrowserScope scope) => Run(async token =>
    {
        BrowserScope = scope;
        SearchAllArchives = scope == ArchiveBrowserScope.AllSources;
        directory = "";
        offset = 0;
        RebuildArchiveRoots();
        ClearCatalogResults();
        await Refresh(token);
    }, $"Loading {scope} resources…");

    public Task SelectArchiveAsync(ArchiveDescriptor descriptor) => Run(async token =>
    {
        BrowserScope = ArchiveBrowserScope.Archive;
        SearchAllArchives = false;
        SelectedArchive = descriptor;
        directory = "";
        offset = 0;
        RebuildArchiveRoots();
        await Refresh(token);
    });

    public Task CloseArchiveAsync() => Run(async token =>
    {
        if (SelectedArchive is null) return;
        await workspace.RemoveAsync(SelectedArchive.Id, token);
        SelectedArchive = Archives.FirstOrDefault();
        directory = "";
        offset = 0;
        RebuildArchiveRoots();
        await Refresh(token);
    });
    public Task RefreshReaderAssetsAsync() => Run(token => Refresh(token));

    public Task SearchAsync() => Run(async token =>
    {
        offset = 0;
        ClearCatalogResults();
        await Refresh(token);
    }, "Searching archive metadata…");

    private Task PageCachedFolderAsync(FolderNode folder, int direction)
    {
        if (IsBusy || (direction > 0 && !hasMoreCatalog)) return Task.CompletedTask;
        offset = Math.Max(0, offset + direction * 100);
        return ShowCachedFolderFilesAsync(folder, ++directorySelectionVersion);
    }

    public Task NextPageAsync() => selectedCatalogFolder is { } folder ? PageCachedFolderAsync(folder, 1) : Run(async token =>
    {
        if (!hasMoreCatalog && offset + Resources.Count >= MatchCount) return;
        if (catalogDependencySearch is { } search)
        {
            var start = hasMoreCatalog && Resources.Count < 100 ? offset : offset + 100;
            await RefreshCatalogDependenciesAsync(search.Source, search.Direction, start, token);
            return;
        }
        var continueCold = catalogCoverage?.CanContinue == true && Resources.Count < 100;
        if (Resources.Count == 100) offset += 100;
        await Refresh(token, allowCold: continueCold);
    }, "Reading more archive metadata…");

    public Task PreviousPageAsync() => selectedCatalogFolder is { } folder ? PageCachedFolderAsync(folder, -1) : Run(async token =>
    {
        if (catalogDependencySearch is { } search)
        {
            await RefreshCatalogDependenciesAsync(search.Source, search.Direction, Math.Max(0, offset - 100), token);
            return;
        }
        offset = Math.Max(0, offset - 100);
        await Refresh(token);
    });

    public Task ChooseFolderAsync(FolderNode node) => workspace.SupportsCatalogSnapshots
        ? SelectCachedFolderAsync(node) : Run(async token =>
    {
        if (node.IsPlaceholder || node.Scope != FolderScope.Archive) return;
        if (node.IsMore) { await LoadFolder(node, token); return; }
        if (node.ArchiveId.Length == 0) BrowserScope = ArchiveBrowserScope.Game;
        else
        {
            BrowserScope = ArchiveBrowserScope.Archive;
            SelectedArchive = Archives.Single(a => a.Id == node.ArchiveId);
        }
        SearchAllArchives = false;
        directory = node.Path;
        offset = 0;
        await Refresh(token);
    }, "Reading archive folder…");

    public Task LoadFolderAsync(FolderNode node) => workspace.SupportsCatalogSnapshots
        ? ReadArchiveFolderAsync(node) : Run(token => LoadFolder(node, token), "Reading archive folders…");

    private async Task LoadFolder(FolderNode node, CancellationToken token)
    {
        if (node.IsPlaceholder || (!node.IsDirectory && !node.IsMore) || node.IsLoaded || node.Scope != FolderScope.Archive) return;
        var parent = node.IsMore ? node.Parent! : node;
        var game = node.ArchiveId.Length == 0;
        var query = new ArchiveQuery(Directory: node.Path, Recursive: false, FolderOffset: node.Offset, FoldersOnly: true);
        var page = game ? await workspace.BrowseScopedAsync(ArchiveBrowserScope.Game, query, token: token)
            : await workspace.BrowseAsync(node.ArchiveId, query, token: token);
        var children = page.Directories.Select(item => new FolderNode(game ? item.Name : $"{item.Name} ({item.ResourceCount})",
            item.Path, node.Scope, node.ArchiveId, parent: parent)).ToList();
        if (!workspace.UsesReaderArchives && CountFolders(ArchiveFolders) - (node.IsMore ? 1 : CountFolders(parent.Children)) + CountFolders(children) + 1 > 4096)
            throw new InvalidOperationException("The tree reached its 4,096-node limit. Reset the tree or browse an individual archive.");
        if (!node.IsMore) parent.Children.Clear(); else parent.Children.Remove(node);
        foreach (var child in children) parent.Children.Add(child);
        if (node.Offset + children.Count < page.DirectoryCount || page.Coverage?.CanContinue == true)
            parent.Children.Add(new(page.Coverage?.CanContinue == true ? "More archive folders…" : "More…",
                node.Path, node.Scope, node.ArchiveId, false, parent, true, node.Offset + children.Count));
        node.IsLoaded = true;
        if (page.Coverage is { } coverage)
        {
            Status = $"{coverage.State} · {coverage.Detail}";
            if (coverage.State is ArchiveReadState.Failed or ArchiveReadState.Blocked) Error = coverage.Detail;
        }
    }
    private static int CountFolders(IEnumerable<FolderNode> roots)
    {
        var stack = new Stack<FolderNode>(roots); var count = 0;
        while (stack.TryPop(out var node)) { count++; foreach (var child in node.Children) stack.Push(child); }
        return count;
    }
    public void ResetArchiveTree() { if (IsBusy) return; InvalidateArchiveFolderView(); ArchiveFolders.Clear(); RebuildArchiveRoots(); }
    private void ClearCatalogResults()
    {
        catalogDependencySearch = null;
        Resources = [];
        HistoricalCatalogResults = [];
        MatchCount = 0;
        catalogCoverage = null;
        catalogDependencyCoverage = null;
        hasMoreCatalog = false;
        OnPropertyChanged(nameof(NextCatalogLabel));
        OnPropertyChanged(nameof(CanNextCatalogPage));
    }

    private async Task Refresh(CancellationToken token, bool allowCold = false)
    {
        catalogDependencySearch = null;
        selectedCatalogFolder = null;
        directorySelectionVersion++;
        var scope = BrowserScope;
        if (scope == ArchiveBrowserScope.Archive && SelectedArchive is null)
        {
            ClearCatalogResults();
            return;
        }

        var limit = workspace.UsesDirectReader ? 100_000 : 100;
        var query = new ArchiveQuery(Filter, Extension, scope == ArchiveBrowserScope.AllSources ? "" : directory,
            directory.Length == 0 || scope == ArchiveBrowserScope.AllSources, offset, limit);
        var readyOnly = workspace.SupportsCatalogSnapshots && !allowCold && !ArchiveWorkspace.RequiresDependencySearch(query);
        var page = readyOnly
            ? await workspace.BrowseReadyAsync(scope, SelectedArchive?.Id, query, KnownRootType, token)
            : scope == ArchiveBrowserScope.Archive
            ? await workspace.BrowseAsync(SelectedArchive!.Id, query, KnownRootType, token)
            : await workspace.BrowseScopedAsync(scope, query, KnownRootType, token);
        token.ThrowIfCancellationRequested();
        Resources = page.Entries;
        HistoricalCatalogResults = page.Historical ?? [];
        MatchCount = page.MatchCount;
        catalogDependencyCoverage = page.Dependencies;
        catalogCoverage = page.Coverage;
        hasMoreCatalog = page.HasMore;
        OnPropertyChanged(nameof(NextCatalogLabel));
        OnPropertyChanged(nameof(CanNextCatalogPage));
        Status = PageStatus + " · " + (scope != ArchiveBrowserScope.Archive ? BrowserScopeLabel : directory.Length == 0 ? SelectedArchive!.Name : directory);
        if (catalogCoverage?.State is ArchiveReadState.Blocked or ArchiveReadState.Failed)
            Error = catalogCoverage.Detail;
    }

    private void RebuildArchiveRoots()
    {
        var gameTree = BrowserScope == ArchiveBrowserScope.Game;
        var archives = gameTree ? [] : BrowserScope == ArchiveBrowserScope.Mods
            ? Archives.Where(item => item.Source is ArchiveSourceKind.RedMod or ArchiveSourceKind.LegacyMod).ToArray()
            : Archives.ToArray();
        foreach (var old in ArchiveFolders.Where(node => gameTree ? node.ArchiveId.Length != 0 : !archives.Any(item => item.Id == node.ArchiveId)).ToArray())
            ArchiveFolders.Remove(old);
        if (gameTree && ArchiveFolders.Count == 0) ArchiveFolders.Add(new("Game", "", FolderScope.Archive));
        foreach (var archive in archives.Where(item => !ArchiveFolders.Any(node => node.ArchiveId == item.Id)))
            ArchiveFolders.Add(new(archive.Name, "", FolderScope.Archive, archive.Id));
    }

    public Task GoToResourceFolderAsync(WorkspaceResource resource) => Run(async token =>
    {
        SelectedArchive = Archives.Single(archive => archive.Id == resource.Archive.Id);
        BrowserScope = ArchiveBrowserScope.Archive;
        SearchAllArchives = false;
        RebuildArchiveRoots();
        var name = resource.Entry.Name.Replace('\\', '/');
        var separator = name.LastIndexOf('/');
        directory = separator < 0 ? "" : name[..separator];
        Filter = ""; Extension = ""; KnownRootType = ""; offset = 0;
        await Refresh(token);
    });
    public Task OpenResourceAsync(WorkspaceResource resource) => Run(async token =>
    { focused = null; PropertyHits = []; PropertySearch = ""; await workspace.OpenDocumentAsync(resource, token); Status = "Document opened read-only."; });
    public Task ActivateDocumentAsync(ReadOnlyDocument document) => Run(async token =>
    {
        await workspace.ActivateAsync(document.Id, token);
        Status = "Document selected.";
    });
    public Task ReloadDocumentAsync() => Run(async token =>
    {
        if (SelectedDocument is { } document)
            await workspace.ReloadAsync(document.Id, token);
        Status = "Document opened read-only.";
    });
    public Task CloseDocumentAsync() => Run(async token => { if (SelectedDocument is { } doc) await workspace.CloseDocumentAsync(doc.Id, token); });
    public Task OpenDependencyAsync(ImportMetadata dependency) => Run(async token =>
    {
        var resource = await workspace.ResolveAsync(dependency.Hash, token);
        if (resource is null)
        {
            Status = $"Dependency {dependency.Path} is missing from the connected archives.";
            return;
        }
        await workspace.OpenDocumentAsync(resource, token);
        Status = $"Opened dependency from {resource.Archive.Name}.";
    });

    public Task FindDependenciesAsync(DependencyDirection direction) => LoadDependenciesAsync(direction, 0);
    public Task FindCatalogDependenciesAsync(WorkspaceResource selection, DependencyDirection direction) =>
        Run(token => RefreshCatalogDependenciesAsync(selection, direction, 0, token), "Reading dependencies…");

    private async Task RefreshCatalogDependenciesAsync(WorkspaceResource selection, DependencyDirection direction,
        int start, CancellationToken token)
    {
        directorySelectionVersion++;
        var page = await workspace.BrowseResourceDependenciesAsync(selection, direction, start, token);
        token.ThrowIfCancellationRequested();
        selectedCatalogFolder = null;
        catalogDependencySearch = (selection, direction);
        offset = start;
        Resources = page.Entries;
        HistoricalCatalogResults = page.Historical ?? [];
        MatchCount = page.MatchCount;
        catalogDependencyCoverage = page.Dependencies;
        catalogCoverage = page.Coverage;
        hasMoreCatalog = page.HasMore;
        OnPropertyChanged(nameof(NextCatalogLabel));
        OnPropertyChanged(nameof(CanNextCatalogPage));
        var coverage = page.Dependencies!;
        var label = direction == DependencyDirection.Using ? "Used by" : "Uses";
        Status = $"{label} · {DependencySummary(coverage, page.MatchCount)} · {coverage.Scope}. {coverage.Detail}";
    }

    public Task PageDependenciesAsync(int change)
    {
        if (change > 0 && !HasNextDependencyPage) return Task.CompletedTask;
        var start = change > 0 && dependencyHasMore && DependencyResults.Count < 100
            ? dependencyOffset : Math.Max(0, dependencyOffset + change * 100);
        return LoadDependenciesAsync(dependencyDirection, start);
    }

    public Task OpenDependencyResultAsync(WorkspaceResource resource) => Run(async token =>
    {
        if (!DependencyResults.Contains(resource)) return;
        await workspace.OpenDocumentAsync(resource, token);
        Status = "Dependency opened read-only.";
    });

    private WorkspaceResource? readerDocumentSource;

    public void RecordReaderType(ResourceKey key, string rootType) => workspace.RecordReaderType(key, rootType);

    public void SelectReaderDocumentSource(WorkspaceResource? source)
    {
        readerDocumentSource = source;
        ResetDependencies();
    }

    private Task LoadDependenciesAsync(DependencyDirection direction, int start, bool liveOnly = false) => Run(async token =>
    {
        var readerSource = readerDocumentSource;
        var document = SelectedDocument;
        if (readerSource is null && document is not { State: DocumentState.Ready }) return;
        var version = document?.TreeVersion;
        if (start == 0) ResetDependencies();
        var page = readerSource is not null
            ? await workspace.BrowseReaderDocumentDependenciesAsync(readerSource, direction, start,
                BrowserScope, SelectedArchive?.Id, token)
            : await workspace.BrowseDocumentDependenciesAsync(document!.Id, version!.Value,
                direction, start, token, BrowserScope, SelectedArchive?.Id, liveOnly);
        token.ThrowIfCancellationRequested();
        if (readerSource != readerDocumentSource || document != SelectedDocument) return;
        if (document?.TreeVersion != version)
        {
            Status = "The document changed. Reload it before searching for dependencies.";
            return;
        }
        dependencyDirection = direction;
        dependencyOffset = start;
        dependencyCount = page.MatchCount;
        dependencyHasMore = page.HasMore;
        DependencyResults = page.Entries;
        HistoricalDependencyResults = page.Historical ?? [];
        var coverage = page.Dependencies!;
        var label = direction == DependencyDirection.Using ? "Used by" : "Uses";
        var range = page.Entries.Count == 0 ? "" : $" ({start + 1}–{start + page.Entries.Count})";
        DependencyStatus = $"{label} · {DependencySummary(coverage, page.MatchCount)}{range} · {coverage.Scope}. {coverage.Detail}";
        Status = DependencyStatus;
    }, "Reading dependencies…");

    private void ResetDependencies()
    {
        dependencyOffset = dependencyCount = 0;
        dependencyHasMore = false;
        DependencyResults = [];
        HistoricalDependencyResults = [];
        DependencyStatus = "";
    }

    private static string DependencySummary(DependencyCoverage coverage, int matches) => coverage.Availability switch
    {
        DependencyAvailability.NoData => "No dependency data",
        DependencyAvailability.Partial => $"Partial results · {matches} matches so far",
        _ => matches switch { 0 => "No matches", 1 => "1 match", _ => $"{matches} matches" }
    };

    public Task FindPropertiesAsync() => Run(async token =>
    {
        if (SelectedDocument is not { State: DocumentState.Ready } document)
        {
            Status = "Open a CR2W document to search its properties.";
            return;
        }
        var version = document.TreeVersion;
        PropertyHits = [];
        var result = await workspace.SearchDocumentAsync(document.Id, version, PropertySearch, token);
        if (document != SelectedDocument) return;
        if (document.TreeVersion != version)
        {
            Status = "The document changed during search. Reload it before searching again.";
            return;
        }
        PropertyHits = result.Hits;
        Status = result.State switch
        {
            PropertySearchState.Completed => $"Property search complete. Matches: {result.Hits.Count}.",
            PropertySearchState.Partial => $"Partial property search. Matches: {result.Hits.Count}. {result.Detail}",
            PropertySearchState.Canceled => "Property search canceled.",
            _ => "Property search failed."
        };
        if (result.State == PropertySearchState.Error)
            Error = result.Detail ?? "The Worker could not search the document.";
    }, "Searching document properties…");

    public Task NavigatePropertyAsync(PropertyNode hit, Func<IReadOnlyList<PropertyNode>, bool> selectInTree)
    {
        if (SelectedDocument is not { State: DocumentState.Ready } document ||
            !PropertyHits.Any(candidate => ReferenceEquals(candidate, hit)))
            return Task.CompletedTask;

        var version = document.TreeVersion;
        return Run(async token =>
        {
            var ancestry = await workspace.RevealPropertyAsync(document.Id, version, hit, token);
            token.ThrowIfCancellationRequested();
            if (document != SelectedDocument || document.TreeVersion != version) return;
            FocusProperty(ancestry[^1]);
            Status = selectInTree(ancestry)
                ? "Property selected."
                : "Property loaded. The tree row could not be brought into view.";
        }, "Revealing property…");
    }
    public Task ExpandPropertyAsync(PropertyNode node)
    {
        var document = SelectedDocument;
        if (document?.Content is not { } content ||
            !ReferenceEquals(DocumentNavigation.Find(content.Properties, node.NodeId), node))
            return Task.CompletedTask;
        var marker = node.NodeId.StartsWith("page:", StringComparison.Ordinal) ? node
            : node.Children.FirstOrDefault(item => item.NodeId.StartsWith("page:0:", StringComparison.Ordinal));
        if (marker is null) return Task.CompletedTask;
        if (!ArchiveWorkspace.TryGetDocumentContinuation(marker, out var offset, out var nodeId))
            return Task.CompletedTask;

        var version = document.TreeVersion;
        return Run(async token =>
        {
            await workspace.LoadDocumentPageAsync(document.Id, nodeId, offset, token, version);
            Status = "Document properties loaded.";
        }, "Loading document properties…");
    }
    public void FocusProperty(PropertyNode node) { focused = node; OnPropertyChanged(nameof(NodeDetails)); }

    public Task CreateProjectAsync(string parent, ProjectMetadata metadata) => Run(async token =>
    {
        var warning = ProjectExplorer.FlushState();
        var project = await projects.CreateNewAsync(parent, metadata, token);
        LoadProjectView();
        Status = RecordRecent(project, warning is null ? "Project created." : $"Project created. {warning}");
    });

    public Task OpenProjectAsync(string path) => OpenRecentProjectAsync(path, relocatedFrom: null);

    public async Task<bool> OpenRecentProjectAsync(string path, string? relocatedFrom)
    {
        var opened = false;
        await Run(async token =>
        {
            var warning = ProjectExplorer.FlushState();
            var project = await projects.OpenAsync(path, token);
            LoadProjectView();
            opened = true;
            Status = RecordRecent(project, warning is null ? "Project opened." : $"Project opened. {warning}", relocatedFrom);
        });
        return opened;
    }

    private string RecordRecent(ProjectSession project, string status, string? relocatedFrom = null)
    {
        try { recentProjects?.RecordOpened(project.FilePath, relocatedFrom); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        { return $"{status} {error.Message}"; }
        return status;
    }

    public ProjectSettingsDraft? BeginProjectSettings() =>
        projects.Current is { } project ? new(project) : null;

    public async Task<bool> SaveProjectSettingsAsync(ProjectSettingsDraft draft)
    {
        if (IsBusy) return false;
        var applied = false;
        await Run(async token =>
        {
            if (!ReferenceEquals(projects.Current, draft.Session))
                throw new InvalidOperationException("The project changed. Open Project Settings again.");
            var saved = await projects.SaveAsync(draft.Session, draft.GetMetadata(), token);
            ProjectExplorer.Attach(saved, preserveView: true);
            Status = "Saved project settings.";
            applied = true;
        });
        return applied;
    }

    public void CloseProject()
    {
        if (IsBusy) return;
        var warning = ProjectExplorer.FlushState();
        projects.Close();
        ProjectExplorer.Attach(null);
        Status = warning ?? "Project closed.";
        Notify();
    }

    public void FlushWorkspaceState() => ProjectExplorer.FlushState(retry: false);

    public Task RefreshProjectAsync() => Run(_ => { ProjectExplorer.Refresh(); return Task.CompletedTask; });

    private void LoadProjectView() => ProjectExplorer.Attach(projects.Current);

    public ProjectLegacyMigration BeginLegacyMigration() => projects.OpenLegacyMigration();

    public async Task<LegacyMigrationPlan?> PreviewLegacyMigrationAsync(ProjectLegacyMigration migration,
        bool useAuthorDirectory, CancellationToken cancellationToken)
    {
        LegacyMigrationPlan? plan = null;
        await Run(async token =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cancellationToken);
            plan = await migration.PreviewAsync(useAuthorDirectory, linked.Token);
        }, "Preparing the legacy migration preview…");
        return plan;
    }

    public async Task<LegacyMigrationResult?> ApplyLegacyMigrationAsync(ProjectLegacyMigration migration,
        LegacyMigrationPlan plan, CancellationToken cancellationToken)
    {
        LegacyMigrationResult? result = null;
        await Run(async token =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cancellationToken);
            result = await migration.ApplyAsync(plan, confirmed: true, linked.Token);
            if (result.Items.Any(item => item.State is ProjectItemState.Applied or ProjectItemState.NeedsReconciliation))
            {
                if (result.Items.Any(item => item.Source == "fileTreeState.json" && item.State == ProjectItemState.Applied))
                    ProjectExplorer.WorkspaceMigrationApplied();
                ProjectExplorer.Refresh();
            }
            Status = $"Legacy Migration: {result.State}.";
        }, "Applying legacy migration…");
        return result;
    }

    public async Task<ProjectOperationPlan?> PreviewProjectAsync(IReadOnlyList<ProjectMutation> requests)
    {
        ProjectOperationPlan? result = null;
        await Run(async token => result = await ProjectExplorer.PreviewAsync(requests, token), "Preparing project preview…");
        return result;
    }

    public async Task<ProjectOperationResult?> ApplyProjectAsync(ProjectOperationPlan plan,
        IReadOnlyDictionary<int, ProjectConflictDecision> decisions, bool confirmDepotPathChange)
    {
        ProjectOperationResult? result = null;
        await Run(async token =>
        {
            result = await ProjectExplorer.ApplyAsync(plan, decisions, confirmDepotPathChange, token);
            ProjectExplorer.Refresh();
            Status = $"{result.State} · {result.Items.Count(item => item.State == ProjectItemState.Applied)} project changes applied.";
        }, "Applying project changes…");
        return result;
    }

    public async Task<bool> FindProjectResourceAsync(FolderNode node)
    {
        var path = ProjectExplorer.DepotPath(node);
        if (path is null) return false;
        var found = false;
        await Run(async token =>
        {
            var exact = @"r:\A" + System.Text.RegularExpressions.Regex.Escape(path).Replace(">", @"\x3e", StringComparison.Ordinal) + @"\z";
            var result = await workspace.BrowseScopedAsync(ArchiveBrowserScope.AllSources,
                new ArchiveQuery(Text: exact, Limit: 1), token: token);
            var match = result.Entries.FirstOrDefault(entry => entry.Entry.Name.Replace((char)92, '/').Equals(path, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                Status = result.Coverage is { State: not ArchiveReadState.Complete } coverage
                    ? $"Lookup incomplete. {coverage.Detail}" + (coverage.CanContinue ? ". Repeat this action to continue." : "")
                    : Archives.Count == 0 ? "Connect game archives before opening this resource in Asset Browser." : $"No archive resource matches {path}.";
                return;
            }
            SelectedArchive = match.Archive;
            BrowserScope = ArchiveBrowserScope.Archive;
            SearchAllArchives = false;
            RebuildArchiveRoots();
            directory = "";
            offset = 0;
            Filter = exact; Extension = ""; KnownRootType = "";
            Resources = [match];
            MatchCount = 1;
            catalogDependencyCoverage = null;
            catalogDependencySearch = null;
            Status = $"Found {path} in {match.Archive.Name}.";
            found = true;
        });
        return found;
    }

    public void ReportStatus(string message) { Error = ""; Status = message; }

    public void ReportError(string message) { Error = message; Status = "Operation failed."; }
    private async Task Run(Func<CancellationToken, Task> action, string? busyStatus = null)
    {
        if (IsBusy) return; using var cts = new CancellationTokenSource(); operation = cts; IsBusy = true; Error = "";
        if (busyStatus is not null) Status = busyStatus;
        try { await action(cts.Token); }
        catch (OperationCanceledException) { Status = "Operation canceled."; }
        catch (Exception ex) { Error = ex.Message; Status = "Operation failed. Try again or choose another file."; }
        finally { operation = null; try { Notify(); } finally { IsBusy = false; TryStartCatalogIndexing(); } }
    }
    private void Notify()
    {
        if (lastDocument != SelectedDocument?.Id || lastTreeVersion != SelectedDocument?.TreeVersion) { lastDocument = SelectedDocument?.Id; lastTreeVersion = SelectedDocument?.TreeVersion; focused = null; PropertyHits = []; PropertySearch = ""; ResetDependencies(); }
        foreach (var name in new[] { nameof(Archives), nameof(SelectedArchive), nameof(InstallationRoot), nameof(InstallationButtonText), nameof(CanRescanInstallation), nameof(Documents), nameof(SelectedDocument), nameof(Properties), nameof(DocumentTitle), nameof(DocumentInfo), nameof(ClassHierarchy), nameof(Diagnostics), nameof(Imports), nameof(ImportHeading), nameof(Buffers), nameof(NodeDetails), nameof(PageStatus), nameof(HasReadyDocument), nameof(HasPreviousDependencyPage), nameof(HasNextDependencyPage), nameof(HasProject), nameof(ProjectName), nameof(ProjectLocation), nameof(ProjectWarnings) }) OnPropertyChanged(name);
    }
    public async ValueTask DisposeAsync() { folderLifetime.Cancel(); folderLifetime.Dispose(); autoIndex = false; catalogIndexing?.Cancel(); operation?.Cancel(); ProjectExplorer.FlushState(); ProjectExplorer.Dispose(); workspace.DocumentLoading -= ShowDocumentLoading; await workspace.DisposeAsync(); projects.Close(); }
}
