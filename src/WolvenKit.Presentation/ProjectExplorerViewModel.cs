using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using WolvenKit.Projects;

namespace WolvenKit.Presentation;

public sealed partial class ProjectExplorerViewModel(ProjectStore store) : ObservableObject, IDisposable
{
    private const int PageSize = 100;
    private ProjectSession? project;
    private ProjectFileOperations? operations;
    private ProjectChangeMonitor? monitor;
    private int pageOffset;
    private ProjectWorkspaceStateStore? stateStore;
    private readonly Dictionary<string, HashSet<string>> restoredTreeEntries = new(StringComparer.Ordinal);
    private bool restoring;
    private bool expansionDirty;
    private bool selectionDirty;
    private bool stateWriteFailed;
    private string? operationsError;
    [ObservableProperty] private FolderNode? selectedTree;
    [ObservableProperty] private FolderNode? selectedList;
    [ObservableProperty] private bool listMode;
    [ObservableProperty] private string currentFolder = "";
    [ObservableProperty] private string page = "";
    [ObservableProperty] private string warning = "";
    public ObservableCollection<FolderNode> Roots { get; } = [];
    public ObservableCollection<FolderNode> Entries { get; } = [];
    public Guid Session { get; private set; }
    public string? RootPath => project?.RootPath;
    public FolderNode? Selection => ListMode ? SelectedList : SelectedTree;
    public event Action<ProjectChanges>? Changed;

    internal void Attach(ProjectSession? next, bool preserveView = false)
    {
        operations?.Dispose();
        operations = null;
        operationsError = null;
        project = next;
        if (!preserveView)
        {
            restoring = true;
            stateStore?.Dispose();
            stateStore = null;
            restoredTreeEntries.Clear();
            expansionDirty = selectionDirty = stateWriteFailed = false;
            monitor?.Dispose();
            monitor = null;
            Session = Guid.NewGuid();
            Warning = "";
            SelectedTree = null;
            SelectedList = null;
            ListMode = false;
            Roots.Clear();
            Entries.Clear();
            CurrentFolder = "";
            Page = "";
            pageOffset = 0;
            restoring = false;
        }
        if (next is null) return;
        try { operations = store.OpenFileOperations(); }
        catch (Exception e) when (IsIoError(e)) { operationsError = e.Message; }
        if (preserveView) return;

        var root = Path.GetRelativePath(next.RootPath, next.SourcePath).Replace(Path.DirectorySeparatorChar, '/');
        var node = new FolderNode(next.Metadata.Name, root, FolderScope.Project);
        restoring = true;
        try
        {
            Roots.Add(node);
            CurrentFolder = root;
            SelectedTree = node;
            stateStore = store.OpenWorkspaceState(next);
            RestoreView(node);
        }
        finally { restoring = false; }
        try
        {
            monitor = new ProjectChangeMonitor(next.RootPath, Session);
            monitor.Changed += ForwardChanges;
        }
        catch (Exception e) when (IsIoError(e))
        {
            Warning = $"Live project refresh is unavailable. Use Refresh. {e.Message}";
        }
    }

    partial void OnSelectedTreeChanged(FolderNode? value)
    {
        if (restoring) return;
        MarkSelectionDirty();
        if (value?.IsDirectory == true) SelectFolder(value);
        else if (value?.IsMore == true) Load(value);
    }

    partial void OnSelectedListChanged(FolderNode? value) => MarkSelectionDirty();
    partial void OnCurrentFolderChanged(string value) => MarkSelectionDirty();
    partial void OnListModeChanged(bool value) => MarkSelectionDirty();

    private void MarkSelectionDirty()
    {
        if (restoring || stateStore is null) return;
        selectionDirty = true;
        stateWriteFailed = false;
    }

    public void SetExpanded(FolderNode node, bool expanded)
    {
        if (!Belongs(node) || !node.IsDirectory || node.IsPlaceholder || node.IsMore) return;
        node.IsExpanded = expanded;
        if (expanded) Load(node);
        if (restoring || stateStore is null) return;
        var key = ToStatePath(node.Path)!;
        if (stateStore.Expansion.TryGetValue(key, out var old) && old == expanded) return;
        if (!stateStore.Expansion.ContainsKey(key) && stateStore.Expansion.Count >= 4096) return;
        stateStore.Expansion[key] = expanded;
        expansionDirty = true;
        stateWriteFailed = false;
    }

    internal string? FlushState(bool retry = true)
    {
        if (stateStore is null || (!expansionDirty && !selectionDirty) || (!retry && stateWriteFailed)) return null;
        try
        {
            stateStore.Save(stateStore.Expansion, new ProjectWorkspaceSelection(Folder: ToStatePath(CurrentFolder) ?? "",
                Selected: ToStatePath(Selection is { IsMore: false, IsPlaceholder: false } node ? node.Path : null), ListMode: ListMode),
                expansionDirty, selectionDirty);
            expansionDirty = selectionDirty = stateWriteFailed = false;
            return null;
        }
        catch (Exception error) when (IsIoError(error) || error is InvalidDataException)
        {
            stateWriteFailed = true;
            Warning = $"Workspace state was not saved. {error.Message}";
            return Warning;
        }
    }

    private string? ToStatePath(string? path)
    {
        if (path is null || Roots.Count == 0) return null;
        var root = Roots[0].Path;
        if (path == root) return "";
        return path.StartsWith(root + "/", StringComparison.Ordinal)
            ? ProjectWorkspaceStateStore.NormalizeKey(path[(root.Length + 1)..]) : null;
    }

    private void RestoreView(FolderNode root)
    {
        if (stateStore?.Warning is { } warning) Warning = warning;
        var selection = stateStore?.Selection ?? new ProjectWorkspaceSelection();
        var budget = 256;
        if (stateStore is not null)
        {
            foreach (var (path, expanded) in stateStore.Expansion.Where(entry => entry.Value)
                         .OrderBy(entry => entry.Key.Count(c => c == '/')).Take(256))
            {
                if (budget <= 0) break;
                var node = RevealTree(root, path, ref budget);
                if (node?.IsDirectory == true && ToStatePath(node.Path) == path)
                {
                    SetExpanded(node, expanded);
                    for (var parent = node.Parent; parent is not null; parent = parent.Parent)
                    {
                        if (stateStore.Expansion.TryGetValue(ToStatePath(parent.Path)!, out var ancestor) && !ancestor) break;
                        SetExpanded(parent, true);
                    }
                }
            }
        }

        budget = 64;
        var folder = RevealTree(root, selection.Folder, ref budget);
        CurrentFolder = folder is { IsDirectory: true } ? folder.Path : folder?.Parent?.Path ?? root.Path;
        ListMode = selection.ListMode;
        if (!ListMode)
        {
            budget = 64;
            SelectedTree = selection.Selected is null ? folder ?? root : RevealTree(root, selection.Selected, ref budget) ?? root;
            for (var parent = SelectedTree.Parent; parent is not null; parent = parent.Parent)
                SetExpanded(parent, true);
        }
        ReadList(ListMode && selection.Selected is { } selected && selected.Length > 0
            ? root.Path + "/" + selected : null, locate: ListMode);
    }

    private FolderNode? RevealTree(FolderNode root, string key, ref int budget)
    {
        if (key.Length == 0) return root;
        var parent = root;
        foreach (var name in key.Split('/'))
        {
            if (budget-- <= 0 || !parent.IsDirectory) return parent;
            Load(parent);
            var child = parent.Children.FirstOrDefault(entry => !entry.IsMore && entry.Name == name);
            if (child is null)
            {
                try
                {
                    var entry = ReadPage(parent.Path, 0, 1, name).Entries.SingleOrDefault();
                    if (entry is null || Walk(Roots).Take(4096).Count() >= 4096) return parent;
                    if (!restoredTreeEntries.TryGetValue(parent.Path, out var names))
                        restoredTreeEntries[parent.Path] = names = new(StringComparer.Ordinal);
                    names.Add(name);
                    child = ToNode(entry, parent);
                    var index = parent.Children.ToList().FindIndex(item => item.IsMore);
                    parent.Children.Insert(index < 0 ? parent.Children.Count : index, child);
                }
                catch (Exception error) when (IsIoError(error)) { Warning = error.Message; return parent; }
            }
            parent = child;
        }
        return parent;
    }

    internal void WorkspaceMigrationApplied()
    {
        if (stateStore is null) return;
        var pendingExpansion = expansionDirty ? stateStore.Expansion : null;
        stateStore.Reload();
        if (pendingExpansion is not null)
            foreach (var (path, expanded) in pendingExpansion)
                stateStore.Expansion[path] = expanded;
        Warning = stateStore.Warning ?? "";
        stateWriteFailed = false;
    }

    private void ForwardChanges(ProjectChanges changes) => Changed?.Invoke(changes);

    public void Load(FolderNode node)
    {
        if (project is null || !Belongs(node) || (!node.IsDirectory && !node.IsMore) || node.IsLoaded) return;
        var parent = node.IsMore ? node.Parent! : node;
        try { Reload(parent, node.Offset + PageSize); }
        catch (Exception e) when (IsIoError(e)) { Warning = e.Message; }
    }

    public void SelectFolder(FolderNode node)
    {
        if (project is null || !node.IsDirectory || node.IsMore || node.IsPlaceholder ||
            (!Belongs(node) && !Entries.Contains(node))) return;
        CurrentFolder = node.Path;
        pageOffset = 0;
        ReadList(null);
    }

    public string DestinationFolder(FolderNode? node) =>
        node is null || node.IsMore || node.IsPlaceholder ? CurrentFolder :
        node.IsDirectory ? node.Path : ParentOf(node.Path);

    public string? ClipboardPath(FolderNode node)
    {
        if (project is null || node.IsMore || node.IsPlaceholder) return null;
        return ProjectPaths.ResolveRelative(project.RootPath, node.Path);
    }

    public ProjectMutation Paste(string path, string target, bool copy = true)
    {
        if (project is null) throw new InvalidOperationException("Open a project first.");
        var full = Path.GetFullPath(path);
        var relative = Path.GetRelativePath(project.RootPath, full).Replace(Path.DirectorySeparatorChar, '/');
        var inside = relative != "." && Roots.Any(root => relative.StartsWith(root.Path + "/", StringComparison.Ordinal));
        var kind = inside ? (copy ? ProjectMutationKind.Copy : ProjectMutationKind.Move) : ProjectMutationKind.ExternalCopy;
        return new(kind, inside ? relative : full, target + "/" + Path.GetFileName(full));
    }

    public string? DepotPath(FolderNode node)
    {
        if (Roots.Count != 1 || node.IsDirectory || node.IsMore || node.IsPlaceholder) return null;
        var prefix = Roots[0].Path + "/";
        if (!node.Path.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var relative = node.Path[prefix.Length..];
        var slash = relative.IndexOf('/');
        if (slash <= 0 || !(relative[..slash].Equals("archive", StringComparison.OrdinalIgnoreCase) ||
                            relative[..slash].Equals("mod", StringComparison.OrdinalIgnoreCase)))
            return null;
        return relative[(slash + 1)..];
    }

    public void Up()
    {
        if (Roots.Count == 0 || CurrentFolder == Roots[0].Path) return;
        CurrentFolder = ParentOf(CurrentFolder);
        pageOffset = 0;
        ReadList(null);
    }

    public void TurnPage(int direction)
    {
        if (project is null || direction == 0) return;
        var next = Math.Max(0, pageOffset + Math.Sign(direction) * PageSize);
        if (next == pageOffset) return;
        try
        {
            if (next > pageOffset && ReadPage(CurrentFolder, next, 1).Entries.Count == 0) return;
            pageOffset = next;
            ReadList(null);
        }
        catch (Exception e) when (IsIoError(e)) { Warning = e.Message; }
    }

    public void Refresh() => Reconcile(new(Session, [], true));

    public bool Reconcile(ProjectChanges changes)
    {
        if (project is null || changes.Session != Session) return false;
        var affected = changes.Paths.ToHashSet(StringComparer.Ordinal);
        var treePath = SelectedTree?.Path;
        var listPath = SelectedList?.Path;
        foreach (var node in Walk(Roots).Where(n => n.IsDirectory && n.IsLoaded).ToArray())
        {
            if (!Belongs(node) || (!changes.Rescan && !affected.Contains(node.Path))) continue;
            try { Reload(node, Math.Max(PageSize, node.Children.Count)); }
            catch (Exception e) when (IsIoError(e)) { Warning = e.Message; }
        }
        if (treePath is not null)
        {
            restoring = true;
            try { SelectedTree = Walk(Roots).FirstOrDefault(n => !n.IsMore && n.Path == treePath) ?? Roots.FirstOrDefault(); }
            finally { restoring = false; }
        }

        var originalFolder = CurrentFolder;
        while (Roots.Count != 0 && CurrentFolder != Roots[0].Path &&
            !Directory.Exists(Path.Combine(project.RootPath, CurrentFolder)))
        {
            CurrentFolder = ParentOf(CurrentFolder);
            pageOffset = 0;
        }
        if (changes.Rescan || affected.Contains(CurrentFolder) || originalFolder != CurrentFolder)
            ReadList(listPath);
        return true;
    }

    private bool Belongs(FolderNode node)
    {
        while (node.Parent is { } parent) node = parent;
        return Roots.Contains(node);
    }

    private void Reload(FolderNode node, int count)
    {
        var children = new List<FolderNode>();
        var old = node.Children.Where(child => !child.IsMore && !child.IsPlaceholder).ToDictionary(child => child.Path, StringComparer.Ordinal);
        var total = 0;
        var offset = 0;
        var remaining = Math.Max(0, 4096 - Walk(Roots).Count() + old.Count);
        count = Math.Min(count, remaining);
        if (count == 0)
        {
            Warning = "The project tree reached its 4,096-node limit. Use list view to browse this folder.";
            return;
        }
        while (offset < count)
        {
            var limit = Math.Min(PageSize, count - offset);
            var page = ReadPage(node.Path, offset, limit);
            total = page.Total;
            if (page.Entries.Count == 0) break;
            foreach (var entry in page.Entries)
                children.Add(old.TryGetValue(entry.RelativePath, out var prior) && prior.IsDirectory == entry.IsDirectory
                    ? prior : ToNode(entry, node));
            offset += page.Entries.Count;
        }
        if (restoredTreeEntries.TryGetValue(node.Path, out var revealed))
            foreach (var name in revealed)
            {
                if (children.Count >= remaining || children.Any(child => child.Name == name)) continue;
                if (ReadPage(node.Path, 0, 1, name).Entries.SingleOrDefault() is { } entry)
                    children.Add(old.TryGetValue(entry.RelativePath, out var prior) && prior.IsDirectory == entry.IsDirectory
                        ? prior : ToNode(entry, node));
            }
        if (offset < total && children.Count < remaining)
        {
            children.Add(new("More…", node.Path, FolderScope.Project, isDirectory: false, parent: node, isMore: true, offset: offset));
        }
        UpdateNodes(node.Children, children);
        node.IsLoaded = true;
    }

    private ProjectDirectoryPage ReadPage(string path, int offset, int limit, string? name = null) =>
        store.ListDirectory(project!, path, offset, limit, static (entryName, isDirectory) =>
            isDirectory || !OperatingSystem.IsMacOS() || entryName != ".DS_Store", name);

    private void ReadList(string? selectedPath, bool locate = false)
    {
        if (project is null || string.IsNullOrEmpty(CurrentFolder)) return;
        try
        {
            var target = locate && selectedPath is not null && ParentOf(selectedPath) == CurrentFolder
                ? selectedPath[(selectedPath.LastIndexOf('/') + 1)..] : null;
            var result = ReadPage(CurrentFolder, pageOffset, PageSize, target);
            pageOffset = result.Offset;
            if ((target is not null || pageOffset > 0) && result.Entries.Count == 0)
            {
                pageOffset = 0;
                result = ReadPage(CurrentFolder, pageOffset, PageSize);
            }
            UpdateNodes(Entries, result.Entries.Select(entry => ToNode(entry)).ToArray());
            SelectedList = Entries.FirstOrDefault(entry => entry.Path == selectedPath);
            Page = result.Total == 0 ? "Empty folder" : $"{result.Offset + 1}–{result.Offset + result.Entries.Count} of {result.Total}";
        }
        catch (Exception e) when (IsIoError(e)) { Warning = e.Message; Entries.Clear(); SelectedList = null; Page = ""; }
    }

    private static void UpdateNodes(ObservableCollection<FolderNode> current, IReadOnlyList<FolderNode> desired)
    {
        for (var i = current.Count - 1; i >= 0; i--)
            if (!desired.Contains(current[i])) current.RemoveAt(i);
        for (var i = 0; i < desired.Count; i++)
        {
            var existingIndex = current.IndexOf(desired[i]);
            if (existingIndex < 0) current.Insert(i, desired[i]);
            else if (existingIndex != i) current.Move(existingIndex, i);
        }
    }

    private static IEnumerable<FolderNode> Walk(IEnumerable<FolderNode> roots)
    {
        foreach (var root in roots)
        {
            if (!root.IsMore && !root.IsPlaceholder)
                yield return root;
            foreach (var child in Walk(root.Children))
                yield return child;
        }
    }

    private static FolderNode ToNode(ProjectEntry entry, FolderNode? parent = null) =>
        new(entry.Name, entry.RelativePath, FolderScope.Project, isDirectory: entry.IsDirectory, parent: parent);

    private static string ParentOf(string path)
    {
        var separator = path.LastIndexOf('/');
        return separator < 0 ? "" : path[..separator];
    }

    internal Task<ProjectOperationPlan> PreviewAsync(IReadOnlyList<ProjectMutation> requests, CancellationToken token)
    {
        if (requests.Any(request => request.Kind == ProjectMutationKind.Trash))
            throw new InvalidOperationException("Delete is pending acceptance and unavailable in Project Explorer.");
        return RequireOperations().PreviewAsync(requests, token);
    }

    internal Task<ProjectOperationResult> ApplyAsync(ProjectOperationPlan plan,
        IReadOnlyDictionary<int, ProjectConflictDecision> decisions, bool confirmDepotPathChange, CancellationToken token)
    {
        if (plan.Items.Any(item => item.Kind == ProjectMutationKind.Trash))
            throw new InvalidOperationException("Delete is pending acceptance and unavailable in Project Explorer.");
        return RequireOperations().ApplyAsync(plan, decisions, confirmDepotPathChange, token);
    }

    private ProjectFileOperations RequireOperations() =>
        operations ?? throw new InvalidOperationException(operationsError ?? "Open a project first.");

    private static bool IsIoError(Exception e) =>
        e is IOException or UnauthorizedAccessException or InvalidDataException or PlatformNotSupportedException;

    public void Dispose() => Attach(null);
}
