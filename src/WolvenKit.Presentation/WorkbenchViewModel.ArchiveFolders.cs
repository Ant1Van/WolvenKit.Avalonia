using System.Collections.ObjectModel;
using WolvenKit.Application;

namespace WolvenKit.Presentation;

public sealed partial class WorkbenchViewModel
{
    private readonly HashSet<FolderNode> readingFolders = [];
    private readonly HashSet<FolderNode> partialFolders = [];
    private CancellationTokenSource folderLifetime = new();
    private bool folderRefreshScheduled;
    private FolderNode? selectedCatalogFolder;
    private long directorySelectionVersion;
    private ulong[] retainedFolderFileOrder = [];
    public event Action? ArchiveTreeUpdating;
    public event Action? ArchiveTreeUpdated;
    public event Action? ArchiveFilesUpdating;
    public event Action? ArchiveFilesUpdated;

    private static ArchiveBrowserScope FolderBrowser(FolderNode folder) =>
        folder.ArchiveId.Length == 0 ? ArchiveBrowserScope.Game : ArchiveBrowserScope.Archive;

    private bool CurrentArchiveFolder(FolderNode folder)
    {
        while (folder.Parent is { } parent)
        {
            if (!parent.Children.Contains(folder)) return false;
            folder = parent;
        }
        return ArchiveFolders.Contains(folder);
    }

    private async Task ReadArchiveFolderAsync(FolderNode node)
    {
        var update = await PrepareArchiveFolderAsync(node, refresh: false);
        if (update is not null) PublishArchiveFolders([update]);
    }

    private async Task<Action?> PrepareArchiveFolderAsync(FolderNode node, bool refresh)
    {
        if (node.IsPlaceholder || (!node.IsDirectory && !node.IsMore) || node.Scope != FolderScope.Archive ||
            (!refresh && node.IsLoaded) || !CurrentArchiveFolder(node)) return null;
        var parent = node.IsMore ? node.Parent! : node;
        if (!readingFolders.Add(parent)) return null;
        var token = folderLifetime.Token;
        try
        {
            if (!refresh && !node.IsMore) parent.ArchiveState = "Loading contents…";
            var shown = parent.Children.Where(child => child.IsDirectory).Select(child => child.Path).ToArray();
            var limit = node.IsMore ? 100 : Math.Max(0, 100 - shown.Length);
            var page = await workspace.BrowseCachedDirectoryAsync(FolderBrowser(parent), parent.ArchiveId,
                parent.Path, 0, 0, token, retainedFolders: shown, folderLimit: limit);
            return () =>
            {
                if (token.IsCancellationRequested || !CurrentArchiveFolder(parent) ||
                    (node.IsMore && !parent.Children.Contains(node))) return;
                var currentPaths = parent.Children.Where(child => child.IsDirectory).Select(child => child.Path).ToHashSet(StringComparer.Ordinal);
                var children = page.Directories.Where(item => currentPaths.Add(item.Path)).Select(item =>
                    new FolderNode(item.Name, item.Path, FolderScope.Archive, parent.ArchiveId, parent: parent)).ToArray();
                if (CountFolders(ArchiveFolders) + CountFolders(children) + 1 > 4096)
                {
                    parent.ArchiveState = "Folder limit reached. Reset the tree or browse an individual archive.";
                    return;
                }

                var needsMore = page.Coverage?.CanContinue != true && children.Length < page.DirectoryCount;
                var needsPlaceholder = page.Coverage?.State == ArchiveReadState.Partial &&
                    children.Length == 0 && shown.Length == 0 && !needsMore;
                var canKeepMore = !node.IsMore && children.Length == 0 && needsMore;
                foreach (var old in parent.Children.Where(child => !child.IsDirectory &&
                    (child.IsMore ? !canKeepMore : !needsPlaceholder || child.Name != "Waiting for source catalogs…")).ToArray())
                    parent.Children.Remove(old);
                foreach (var child in children) parent.Children.Add(child);
                if (needsMore && !parent.Children.Any(child => child.IsMore))
                    parent.Children.Add(new("More folders…", parent.Path, parent.Scope, parent.ArchiveId, false, parent, true));
                if (needsPlaceholder && !parent.Children.Any(child => child.IsPlaceholder))
                    parent.Children.Add(new("Waiting for source catalogs…", "", parent.Scope,
                        isDirectory: false, parent: parent, isPlaceholder: true));

                if (page.Coverage?.State == ArchiveReadState.Partial) partialFolders.Add(parent);
                else partialFolders.Remove(parent);
                parent.ArchiveState = page.Coverage?.State switch
                {
                    ArchiveReadState.Partial => $"Partial · {page.MatchCount} files · {page.Coverage.Detail}",
                    ArchiveReadState.Blocked => page.Coverage.Detail,
                    ArchiveReadState.Failed => $"Error · {page.Coverage.Detail}",
                    _ when page.MatchCount > 0 => $"{page.MatchCount} files",
                    _ when shown.Length == 0 && children.Length == 0 => "Empty folder",
                    _ => ""
                };
                node.IsLoaded = true;
            };
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
        {
            return () =>
            {
                if (CurrentArchiveFolder(parent)) parent.ArchiveState = $"Error · {error.Message}";
            };
        }
        finally { readingFolders.Remove(parent); }
    }

    private void PublishArchiveFolders(IReadOnlyList<Action> updates)
    {
        if (updates.Count == 0) return;
        ArchiveTreeUpdating?.Invoke();
        try { foreach (var update in updates) update(); }
        finally { ArchiveTreeUpdated?.Invoke(); }
    }

    private async Task SelectCachedFolderAsync(FolderNode node)
    {
        if (IsBusy || node.IsPlaceholder || !CurrentArchiveFolder(node)) return;
        if (node.IsMore) { await ReadArchiveFolderAsync(node); return; }
        var archive = node.ArchiveId.Length == 0 ? null : Archives.FirstOrDefault(item => item.Id == node.ArchiveId);
        if (node.ArchiveId.Length != 0 && archive is null) return;
        BrowserScope = FolderBrowser(node);
        if (archive is not null) SelectedArchive = archive;
        SearchAllArchives = false;
        directory = node.Path;
        Filter = Extension = KnownRootType = "";
        offset = 0;
        HistoricalCatalogResults = [];
        selectedCatalogFolder = node;
        retainedFolderFileOrder = [];
        var version = ++directorySelectionVersion;
        ClearCatalogResults();
        Resources = new ObservableCollection<WorkspaceResource>();
        Status = "Loading folder files…";
        await ShowCachedFolderFilesAsync(node, version);
    }

    private async Task ShowCachedFolderFilesAsync(FolderNode folder, long version)
    {
        var token = folderLifetime.Token;
        var start = offset;
        try
        {
            var page = await workspace.BrowseCachedDirectoryAsync(FolderBrowser(folder), folder.ArchiveId,
                folder.Path, 0, start, token, retainedFiles: retainedFolderFileOrder, folderLimit: 0);
            if (token.IsCancellationRequested || version != directorySelectionVersion || !CurrentArchiveFolder(folder)) return;
            if (start == 0) retainedFolderFileOrder = page.Entries.Select(entry => entry.Key.Hash).ToArray();
            if (Resources is not ObservableCollection<WorkspaceResource> rows)
                Resources = rows = new ObservableCollection<WorkspaceResource>();
            if (!rows.SequenceEqual(page.Entries))
            {
                ArchiveFilesUpdating?.Invoke();
                try
                {
                    for (var i = rows.Count - 1; i >= 0; i--)
                        if (!page.Entries.Any(item => item.Key.Hash == rows[i].Key.Hash)) rows.RemoveAt(i);
                    for (var i = 0; i < page.Entries.Count; i++)
                    {
                        var entry = page.Entries[i];
                        if (i == rows.Count) rows.Add(entry);
                        else if (rows[i] != entry)
                        {
                            var existing = rows.FirstOrDefault(item => item.Key.Hash == entry.Key.Hash);
                            if (existing is null) rows.Insert(i, entry);
                            else
                            {
                                var from = rows.IndexOf(existing);
                                if (from != i) rows.Move(from, i);
                                if (existing != entry) rows[i] = entry;
                            }
                        }
                    }
                }
                finally { ArchiveFilesUpdated?.Invoke(); }
            }
            MatchCount = page.MatchCount;
            catalogCoverage = page.Coverage;
            catalogDependencyCoverage = null;
            hasMoreCatalog = page.HasMore && page.Coverage?.CanContinue != true;
            Status = $"{PageStatus} · {(folder.Path.Length == 0 ? folder.Name : folder.Path)}";
            OnPropertyChanged(nameof(PageStatus));
            OnPropertyChanged(nameof(NextCatalogLabel));
            OnPropertyChanged(nameof(CanNextCatalogPage));
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
        {
            if (version == directorySelectionVersion) Status = $"Folder error · {error.Message}";
        }
    }

    private void ScheduleArchiveFolderRefresh()
    {
        if (folderRefreshScheduled || (partialFolders.Count == 0 &&
            (selectedCatalogFolder is null || catalogCoverage?.State != ArchiveReadState.Partial))) return;
        folderRefreshScheduled = true;
        _ = RefreshPublishedFoldersAsync();
    }

    private async Task RefreshPublishedFoldersAsync()
    {
        try
        {
            await Task.Delay(350, folderLifetime.Token);
            var updates = new List<Action>();
            foreach (var folder in partialFolders.ToArray())
            {
                if (!CurrentArchiveFolder(folder)) partialFolders.Remove(folder);
                else if (await PrepareArchiveFolderAsync(folder, refresh: true) is { } update) updates.Add(update);
            }
            PublishArchiveFolders(updates);
            if (!IsBusy && selectedCatalogFolder is { } selected && offset == 0 && catalogCoverage?.State == ArchiveReadState.Partial)
                await ShowCachedFolderFilesAsync(selected, ++directorySelectionVersion);
        }
        catch (OperationCanceledException) { }
        finally { folderRefreshScheduled = false; }
    }

    private void InvalidateArchiveFolderView()
    {
        selectedCatalogFolder = null;
        retainedFolderFileOrder = [];
        directorySelectionVersion++;
        partialFolders.Clear();
        folderLifetime.Cancel();
        folderLifetime.Dispose();
        folderLifetime = new();
    }

    public Task ClearCatalogFiltersAsync()
    {
        Filter = Extension = KnownRootType = "";
        return selectedCatalogFolder is { } folder ? SelectCachedFolderAsync(folder) : SearchAsync();
    }
}
