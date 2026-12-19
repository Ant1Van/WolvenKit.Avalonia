using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using WolvenKit.Core.Interfaces;
using WolvenKit.App.Extensions;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Desktop.Controls;

namespace WolvenKit.Desktop.Views.Tools;

public static class ProjectExplorerConverters
{
    public static readonly IValueConverter ExpanderGeometry = new FuncValueConverter<bool, Geometry?>(expanded =>
    {
        var key = expanded ? "WolvenKitChevronDownGeometry" : "WolvenKitChevronRightGeometry";
        if (Avalonia.Application.Current?.TryFindResource(key, out var res) == true && res is Geometry geom)
        {
            return geom;
        }

        return null;
    });

    public static readonly IValueConverter OpenIconType = new FuncValueConverter<bool, string>(expanded =>
        expanded ? "Open" : string.Empty);
}

public partial class ProjectExplorerView : UserControl,
    IRecipient<ChalkboardService.WillStartLoadingProjectFiles>,
    IRecipient<ChalkboardService.DidFinishLoadingProjectFiles>
{
    private readonly ObservableCollection<FlatTreeRow> _treeRows = [];
    private readonly ObservableCollection<FileSystemModel> _flatRows = [];
    private readonly HashSet<FileSystemModel> _subscribedNodes = [];
    private readonly DispatcherTimer _searchDebounceTimer;
    private readonly DispatcherTimer _rebuildDebounceTimer;
    private readonly Button[] _filterTabs;

    private ProjectExplorerViewModel? _vm;
    private ISettingsManager? _settings;
    private ProjectExplorerSortOrder _sortOrder = ProjectExplorerSortOrder.FoldersOnTop;
    private string _currentFolderQuery = string.Empty;
    private HashSet<string>? _searchVisiblePaths;
    private bool _isShowingLoadingIndicator;
    private bool _searchMutatedExpansion;
    private int _deferDepth;
    private bool _rebuildPending;
    private bool _syncingSelection;
    private ProjectExplorerViewModel.LoadingMode _loadingMode = ProjectExplorerViewModel.LoadingMode.Ready;

    // Drag & Drop state
    private static readonly DataFormat<string> ProjectExplorerNodesFormat =
        DataFormat.CreateStringApplicationFormat(ProjectExplorerDropHelper.TreeNodeDataFormat);
    private static readonly IBrush DropHighlightBackground = new SolidColorBrush(Color.FromArgb(48, 82, 241, 255));
    private static readonly IBrush DropHighlightBorder = new SolidColorBrush(Color.Parse("#52F1FF"));
    private const double DragStartThreshold = 6.0;

    private Point _dragStartPoint;
    private PointerPressedEventArgs? _dragStartEventArgs;
    private FileSystemModel? _dragCandidateModel;
    private Control? _dragSourceControl;
    private bool _isDragging;
    private IReadOnlyList<string>? _activeInternalDragPaths;
    private Control? _dropHighlightItem;
    private IBrush? _dropHighlightSavedBackground;
    private IBrush? _dropHighlightSavedBorderBrush;
    private Thickness _dropHighlightSavedBorderThickness;

    public ProjectExplorerView()
    {
        InitializeComponent();

        _filterTabs = [SourceTabButton, ArchiveTabButton, RawTabButton, ResourcesTabButton];

        TreeGrid.Rows = _treeRows;
        TreeGridFlat.ItemsSource = _flatRows;

        if (Resources.TryGetResource("TreeGridContextMenu", ActualThemeVariant, out var menuObj) &&
            menuObj is ContextMenu contextMenu)
        {
            TreeGrid.InnerListBox.ContextMenu = contextMenu;
            TreeGridFlat.ContextMenu = contextMenu;
        }

        _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _searchDebounceTimer.Tick += SearchDebounceTimer_Tick;

        _rebuildDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _rebuildDebounceTimer.Tick += RebuildDebounceTimer_Tick;

        TreeGrid.RowToggleRequested += OnTreeRowToggleRequested;
        TreeGrid.RowActivated += OnTreeRowActivated;
        TreeGrid.RowsSelectionChanged += OnTreeRowsSelectionChanged;

        ConfigureDragAndDrop(TreeGrid.InnerListBox);
        ConfigureDragAndDrop(TreeGridFlat);

        WeakReferenceMessenger.Default.RegisterAll(this);

        DataContextChanged += OnDataContextChanged;
        DetachedFromVisualTree += OnDetachedFromVisualTree;

        if (Splat.Locator.Current.GetService(typeof(ISettingsManager)) is ISettingsManager settings)
        {
            _settings = settings;
            _sortOrder = settings.ProjectExplorerSortOrder;
            _settings.PropertyChanged += OnSettingsPropertyChanged;
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ISettingsManager.ProjectExplorerSortOrder) && _settings is not null)
        {
            var newOrder = _settings.ProjectExplorerSortOrder;
            Dispatcher.UIThread.Post(() =>
            {
                _sortOrder = newOrder;
                RebuildViews();
            });
        }
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _searchDebounceTimer.Stop();
        _rebuildDebounceTimer.Stop();
        if (_settings is not null)
        {
            _settings.PropertyChanged -= OnSettingsPropertyChanged;
            _settings = null;
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        DetachViewModel();

        if (DataContext is not ProjectExplorerViewModel vm)
        {
            return;
        }

        _vm = vm;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.OnProjectChanged += ResetUiElements;
        _vm.OnToggleFlatMode += OnToggleFlatMode;
        _vm.OnSetLoading += OnSetLoading;
        _vm.OnFileMaterialized += RevealMaterializedModel;
        _vm.BeginDeferredRefreshContext = BeginDeferredRefreshContext;
        _vm.FileTree.CollectionChanged += OnSourceCollectionChanged;
        _vm.FileList.CollectionChanged += OnSourceCollectionChanged;

        UpdateFilterTabStyles();
        UpdateFlatModeIcon();
        UpdatePaneVisibility();
        RebuildViews();
    }

    private void DetachViewModel()
    {
        if (_vm is null)
        {
            return;
        }

        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.OnProjectChanged -= ResetUiElements;
        _vm.OnToggleFlatMode -= OnToggleFlatMode;
        _vm.OnSetLoading -= OnSetLoading;
        _vm.OnFileMaterialized -= RevealMaterializedModel;
        _vm.FileTree.CollectionChanged -= OnSourceCollectionChanged;
        _vm.FileList.CollectionChanged -= OnSourceCollectionChanged;

        foreach (var node in _subscribedNodes)
        {
            node.Children.CollectionChanged -= OnSourceCollectionChanged;
        }

        _subscribedNodes.Clear();
        _vm = null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(ProjectExplorerViewModel.SelectedTabIndex):
                Dispatcher.UIThread.Post(() =>
                {
                    UpdateFilterTabStyles();
                    RebuildViews();
                });
                break;
            case nameof(ProjectExplorerViewModel.IsFlatModeEnabled):
                Dispatcher.UIThread.Post(() =>
                {
                    UpdateFlatModeIcon();
                    UpdatePaneVisibility();
                    RebuildViews();
                });
                break;
            case nameof(ProjectExplorerViewModel.ActiveProject):
                Dispatcher.UIThread.Post(() =>
                {
                    if (_vm?.ActiveProject is null)
                    {
                        _isShowingLoadingIndicator = false;
                    }

                    UpdatePaneVisibility();
                    ScheduleRebuild();
                });
                break;
        }
    }

    private void OnSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_deferDepth > 0)
        {
            _rebuildPending = true;
            return;
        }

        ScheduleRebuild();
    }

    private void ScheduleRebuild()
    {
        _rebuildPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (!_rebuildDebounceTimer.IsEnabled)
            {
                _rebuildDebounceTimer.Start();
            }
        });
    }

    private void RebuildDebounceTimer_Tick(object? sender, EventArgs e)
    {
        _rebuildDebounceTimer.Stop();
        if (_deferDepth == 0 && _rebuildPending)
        {
            _rebuildPending = false;
            RebuildViews();
        }
    }

    public void Receive(ChalkboardService.WillStartLoadingProjectFiles message)
    {
        Dispatcher.UIThread.Post(() => _deferDepth++);
    }

    public void Receive(ChalkboardService.DidFinishLoadingProjectFiles message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_deferDepth > 0)
            {
                _deferDepth--;
            }

            if (_deferDepth == 0)
            {
                _rebuildPending = false;
                RebuildViews();
            }
        });
    }

    private async Task BeginDeferredRefreshContext(Func<Task> doBeforeRefresh)
    {
        await Dispatcher.UIThread.InvokeAsync(() => _deferDepth++);
        try
        {
            await doBeforeRefresh();
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_deferDepth > 0)
                {
                    _deferDepth--;
                }

                if (_deferDepth == 0)
                {
                    _rebuildPending = false;
                    RebuildViews();
                }
            });
        }
    }

    private void OnSetLoading(object? sender, ProjectExplorerViewModel.LoadingMode mode)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var isStartingProject = mode is ProjectExplorerViewModel.LoadingMode.LoadingNewProject
                or ProjectExplorerViewModel.LoadingMode.ReloadingSameProject;
            var isReady = mode == ProjectExplorerViewModel.LoadingMode.Ready;

            if (isStartingProject && _loadingMode == ProjectExplorerViewModel.LoadingMode.Ready)
            {
                ResetSearchFilter();
                if (mode == ProjectExplorerViewModel.LoadingMode.LoadingNewProject)
                {
                    _isShowingLoadingIndicator = true;
                }
            }
            else if (mode == ProjectExplorerViewModel.LoadingMode.ShowLoadingDuringOperation &&
                     _loadingMode == ProjectExplorerViewModel.LoadingMode.Ready)
            {
                _isShowingLoadingIndicator = true;
            }
            else if (isReady)
            {
                _isShowingLoadingIndicator = false;
            }

            _loadingMode = mode;
            UpdatePaneVisibility();
        });
    }

    private void ResetUiElements()
    {
        Dispatcher.UIThread.Post(() =>
        {
            _isShowingLoadingIndicator = false;
            ResetSearchFilter();
            UpdatePaneVisibility();
            RebuildViews();
        });
    }

    private void ResetSearchFilter()
    {
        _currentFolderQuery = string.Empty;
        _searchVisiblePaths = null;
        _searchMutatedExpansion = false;
        if (PESearchBar.Text != string.Empty)
        {
            PESearchBar.Text = string.Empty;
        }

        ClearSearchButton.IsVisible = false;
    }

    private void UpdatePaneVisibility()
    {
        var isFlat = _vm?.IsFlatModeEnabled ?? false;
        var isLoading = _isShowingLoadingIndicator && _vm?.ActiveProject is not null;

        LoadingText.IsVisible = isLoading;
        TreeGrid.IsVisible = !isLoading && !isFlat;
        TreeGridFlat.IsVisible = !isLoading && isFlat;
    }

    private void UpdateFilterTabStyles()
    {
        var activeIndex = _vm?.SelectedTabIndex ?? 0;
        for (var i = 0; i < _filterTabs.Length; i++)
        {
            _filterTabs[i].Classes.Set("active", i == activeIndex);
        }
    }

    private void UpdateFlatModeIcon()
    {
        var isFlat = _vm?.IsFlatModeEnabled ?? false;
        ToggleFlatModeIcon.Kind = isFlat ? "FileTree" : "ViewList";
    }

    private void OnFilterTabClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not Button btn || !int.TryParse(btn.Tag?.ToString(), out var tabIndex))
        {
            return;
        }

        _vm.SelectedTabIndex = tabIndex;
        UpdateFilterTabStyles();
        RebuildViews();
    }

    private void OnToggleFlatMode(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            UpdateFlatModeIcon();
            UpdatePaneVisibility();
            RebuildViews();
        });
    }

    private void OnToggleFlatModeClick(object? sender, RoutedEventArgs e)
    {
        UpdateFlatModeIcon();
        UpdatePaneVisibility();
        RebuildViews();
    }

    private void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
    {
        ClearSearchButton.IsVisible = !string.IsNullOrEmpty(PESearchBar.Text);
        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private void OnClearSearchClick(object? sender, RoutedEventArgs e)
    {
        PESearchBar.Text = string.Empty;
        _searchDebounceTimer.Stop();
        _currentFolderQuery = string.Empty;
        ReapplySearchFilter();
    }

    private void SearchDebounceTimer_Tick(object? sender, EventArgs e)
    {
        _searchDebounceTimer.Stop();
        _currentFolderQuery = PESearchBar.Text ?? string.Empty;
        ReapplySearchFilter();
    }

    private void ReapplySearchFilter()
    {
        var hasQuery = !string.IsNullOrWhiteSpace(_currentFolderQuery);
        RebuildSearchVisiblePaths();

        if (hasQuery)
        {
            _searchMutatedExpansion = true;
        }
        else if (_searchMutatedExpansion)
        {
            _searchMutatedExpansion = false;
        }

        RebuildViews();
    }

    private bool MatchesSearchQuery(FileSystemModel fm)
    {
        if (string.IsNullOrWhiteSpace(_currentFolderQuery))
        {
            return true;
        }

        return fm.Name.Contains(_currentFolderQuery, StringComparison.OrdinalIgnoreCase)
               || fm.RawRelativePath.Contains(_currentFolderQuery, StringComparison.OrdinalIgnoreCase);
    }

    private void RebuildSearchVisiblePaths()
    {
        if (string.IsNullOrWhiteSpace(_currentFolderQuery) || _vm is null)
        {
            _searchVisiblePaths = null;
            return;
        }

        var visible = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fm in _vm.FileList)
        {
            if (!MatchesSearchQuery(fm))
            {
                continue;
            }

            for (var p = fm; p is not null; p = p.Parent)
            {
                if (!visible.Add(p.RawRelativePath))
                {
                    break;
                }
            }
        }

        _searchVisiblePaths = visible;
    }

    private bool IsFileInActiveTabAndSearch(FileSystemModel fm)
    {
        if (_searchVisiblePaths is not null && !_searchVisiblePaths.Contains(fm.RawRelativePath))
        {
            return false;
        }

        var tab = _vm?.SelectedTabIndex ?? 0;
        return tab switch
        {
            0 => true,
            1 => IsUnderRoot(fm, "archive"),
            2 => IsUnderRoot(fm, "raw"),
            3 => IsUnderRoot(fm, "resources"),
            _ => true,
        };
    }

    private static bool IsUnderRoot(FileSystemModel fm, string rootFolder)
    {
        var rel = fm.RawRelativePath.Replace('\\', '/');
        return string.Equals(rel, rootFolder, StringComparison.OrdinalIgnoreCase)
               || rel.StartsWith(rootFolder + "/", StringComparison.OrdinalIgnoreCase);
    }

    private static string NaturalSortKey(string text) =>
        Regex.Replace(text, @"\d+", m => m.Value.PadLeft(16, '0'));

    public static IEnumerable<FileSystemModel> OrderNodes(
        IEnumerable<FileSystemModel> items,
        ProjectExplorerSortOrder sortOrder = ProjectExplorerSortOrder.FoldersOnTop) =>
        sortOrder == ProjectExplorerSortOrder.FoldersOnTop
            ? items
                .OrderByDescending(x => x.IsDirectory)
                .ThenBy(x => NaturalSortKey(x.Name), StringComparer.OrdinalIgnoreCase)
            : items
                .OrderBy(x => NaturalSortKey(x.Name), StringComparer.OrdinalIgnoreCase);

    private void EnsureSubscribed(FileSystemModel node)
    {
        if (_subscribedNodes.Add(node))
        {
            node.Children.CollectionChanged += OnSourceCollectionChanged;
        }
    }

    private bool IsNodeExpanded(FileSystemModel dir, int depth)
    {
        if (!string.IsNullOrWhiteSpace(_currentFolderQuery))
        {
            return true;
        }

        var saved = _vm?.GetExpansionStateOrNull(dir.RawRelativePath);
        if (saved.HasValue)
        {
            return saved.Value;
        }

        // Top-level source folders default expanded so files are immediately visible
        return depth == 0;
    }

    private void RebuildViews()
    {
        if (_vm is null)
        {
            _treeRows.Clear();
            _flatRows.Clear();
            return;
        }

        var previouslySelected = _vm.SelectedItem;

        // Rebuild flat file list
        _flatRows.Clear();
        foreach (var file in OrderNodes(_vm.FileList.Where(f => !f.IsDirectory && IsFileInActiveTabAndSearch(f)), _sortOrder))
        {
            _flatRows.Add(file);
        }

        // Rebuild hierarchical tree projection
        var projected = new List<FlatTreeRow>();
        foreach (var root in OrderNodes(_vm.FileTree.Where(IsFileInActiveTabAndSearch), _sortOrder))
        {
            ProjectNode(root, 0, projected);
        }

        _syncingSelection = true;
        try
        {
            _treeRows.Clear();
            foreach (var row in projected)
            {
                _treeRows.Add(row);
            }

            if (previouslySelected is not null)
            {
                var matchingRow = _treeRows.FirstOrDefault(r => ReferenceEquals(r.Item, previouslySelected));
                if (matchingRow is not null)
                {
                    TreeGrid.SelectedRow = matchingRow;
                }
            }
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void ProjectNode(FileSystemModel node, int depth, List<FlatTreeRow> output)
    {
        EnsureSubscribed(node);

        var visibleChildren = node.IsDirectory
            ? OrderNodes(node.Children.Where(IsFileInActiveTabAndSearch), _sortOrder).ToList()
            : [];

        var hasChildren = node.IsDirectory && visibleChildren.Count > 0;
        var isExpanded = hasChildren && IsNodeExpanded(node, depth);

        output.Add(new FlatTreeRow(node, depth, hasChildren, isExpanded));

        if (isExpanded)
        {
            foreach (var child in visibleChildren)
            {
                ProjectNode(child, depth + 1, output);
            }
        }
    }

    private void SetNodeExpanded(FileSystemModel dir, bool expanded, bool recursive = false)
    {
        if (_vm is null || !dir.IsDirectory)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_currentFolderQuery))
        {
            _vm.SaveNodeExpansionState(dir.RawRelativePath, expanded);
        }
        else
        {
            _vm.ExpansionStateDictionary[dir.RawRelativePath] = expanded;
        }

        if (recursive)
        {
            foreach (var child in dir.Children.Where(c => c.IsDirectory))
            {
                SetNodeExpanded(child, expanded, recursive: true);
            }
        }
    }

    private void OnRowExpanderClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: FlatTreeRow row })
        {
            ToggleRow(row);
            e.Handled = true;
        }
    }

    private void OnTreeRowToggleRequested(object? sender, FlatTreeRow row) => ToggleRow(row);

    private void ToggleRow(FlatTreeRow row)
    {
        if (row.Item is not FileSystemModel { IsDirectory: true } dir)
        {
            return;
        }

        var nextState = !row.IsExpanded;
        var recursive = ModifierViewStateService.IsCtrlBeingHeld || ModifierViewStateService.IsShiftBeingHeld;
        SetNodeExpanded(dir, nextState, recursive);
        RebuildViews();
    }

    private void OnTreeRowActivated(object? sender, FlatTreeRow row)
    {
        if (row.Item is not FileSystemModel model)
        {
            return;
        }

        if (model.IsDirectory)
        {
            ToggleRow(row);
            return;
        }

        _vm?.GetAppViewModel().OpenFileCommand.SafeExecute(model);
    }

    private void OnTreeRowsSelectionChanged(object? sender, IReadOnlyList<FlatTreeRow> rows)
    {
        if (_syncingSelection || _vm is null)
        {
            return;
        }

        var models = rows.Select(r => r.Item).OfType<FileSystemModel>().ToList();
        _vm.TreeSelectedItems ??= [];
        _vm.TreeSelectedItems.Clear();
        foreach (var model in models)
        {
            _vm.TreeSelectedItems.Add(model);
        }

        var primary = TreeGrid.SelectedRow?.Item as FileSystemModel ?? models.LastOrDefault();
        _vm.SelectedItem = primary;
        _vm.HasSelectedItem = primary is not null;
        NotifySelectionCommandsChanged();

        if (primary is not null)
        {
            _vm.GetAppViewModel().GetToolViewModel<PropertiesViewModel>().ExecuteSelectFile(primary);
        }
    }

    private void OnFlatGridSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection || _vm is null)
        {
            return;
        }

        var models = TreeGridFlat.SelectedItems?.OfType<FileSystemModel>().ToList() ?? [];
        _vm.FlatSelectedItems ??= [];
        _vm.FlatSelectedItems.Clear();
        foreach (var model in models)
        {
            _vm.FlatSelectedItems.Add(model);
        }

        var primary = TreeGridFlat.SelectedItem as FileSystemModel ?? models.LastOrDefault();
        _vm.SelectedItem = primary;
        _vm.HasSelectedItem = primary is not null;
        NotifySelectionCommandsChanged();

        if (primary is not null)
        {
            _vm.GetAppViewModel().GetToolViewModel<PropertiesViewModel>().ExecuteSelectFile(primary);
        }
    }

    private void OnFlatGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (TreeGridFlat.SelectedItem is FileSystemModel { IsDirectory: false } model)
        {
            _vm?.GetAppViewModel().OpenFileCommand.SafeExecute(model);
        }
    }

    private void NotifySelectionCommandsChanged()
    {
        if (_vm is null)
        {
            return;
        }

        _vm.DeleteFileCommand.NotifyCanExecuteChanged();
        _vm.ConvertArchiveFileCommand.NotifyCanExecuteChanged();
        _vm.ConvertRawFileCommand.NotifyCanExecuteChanged();
        _vm.ExportArchiveFileCommand.NotifyCanExecuteChanged();
        _vm.ImportRawFileCommand.NotifyCanExecuteChanged();
        _vm.AddDependenciesCommand.NotifyCanExecuteChanged();
    }

    private void SelectRowItem(FileSystemModel model)
    {
        if (_vm is null)
        {
            return;
        }

        _vm.SelectedItem = model;
        _vm.HasSelectedItem = true;
        _vm.TreeSelectedItems ??= [];
        if (!_vm.TreeSelectedItems.Contains(model))
        {
            _vm.TreeSelectedItems.Clear();
            _vm.TreeSelectedItems.Add(model);
        }

        NotifySelectionCommandsChanged();
    }

    private void OnRowCopyRelPathClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: FlatTreeRow { Item: FileSystemModel model } } && _vm is not null)
        {
            SelectRowItem(model);
            _vm.CopyRelPathCommand.SafeExecute(model);
            e.Handled = true;
        }
    }

    private void OnRowOpenInExplorerClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: FlatTreeRow { Item: FileSystemModel model } } && _vm is not null)
        {
            SelectRowItem(model);
            _vm.OpenInFileExplorerCommand.SafeExecute(model);
            e.Handled = true;
        }
    }

    private void OnRowOpenFileClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: FlatTreeRow { Item: FileSystemModel model } } && _vm is not null)
        {
            SelectRowItem(model);
            _vm.OpenFileCommand.SafeExecute(model);
            e.Handled = true;
        }
    }

    private void OnRowDeleteFileClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: FlatTreeRow { Item: FileSystemModel model } } && _vm is not null)
        {
            SelectRowItem(model);
            _vm.DeleteFileCommand.SafeExecute(null);
            e.Handled = true;
        }
    }

    private void ExpandAll_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        foreach (var root in _vm.FileTree.Where(IsFileInActiveTabAndSearch))
        {
            SetNodeExpanded(root, true, recursive: true);
        }

        RebuildViews();
    }

    private void CollapseAll_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        foreach (var root in _vm.FileTree.Where(IsFileInActiveTabAndSearch))
        {
            SetNodeExpanded(root, false, recursive: true);
        }

        RebuildViews();
    }

    private void ExpandChildren_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.SelectedItem is { IsDirectory: true } dir)
        {
            SetNodeExpanded(dir, true, recursive: true);
            RebuildViews();
        }
    }

    private void CollapseChildren_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.SelectedItem is { IsDirectory: true } dir)
        {
            foreach (var child in dir.Children.Where(c => c.IsDirectory))
            {
                SetNodeExpanded(child, false, recursive: true);
            }

            SetNodeExpanded(dir, true, recursive: false);
            RebuildViews();
        }
    }

    private void ScrollToOpenFile_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.GetActiveEditorFile() is not IDocumentViewModel activeFile)
        {
            return;
        }

        var target = _vm.FileList.FirstOrDefault(f =>
            string.Equals(f.FullName, activeFile.FilePath, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return;
        }

        RevealMaterializedModel(target);
    }

    private void RevealMaterializedModel(FileSystemModel model)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_vm is null || _deferDepth > 0 || !string.IsNullOrEmpty(_currentFolderQuery))
            {
                return;
            }

            for (var dir = model.IsDirectory ? model : model.Parent; dir is not null; dir = dir.Parent)
            {
                if (dir.Name != FileSystemModel.ProjectDirName)
                {
                    SetNodeExpanded(dir, true, recursive: false);
                }
            }

            RebuildViews();

            var row = _treeRows.FirstOrDefault(r => ReferenceEquals(r.Item, model));
            if (row is not null)
            {
                TreeGrid.SelectedRow = row;
                TreeGrid.ScrollIntoView(row);
            }
        }, DispatcherPriority.Background);
    }

    private void OnContextMenuOpening(object? sender, CancelEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        _vm.ModifierStateService.RefreshModifierStates();
        RefreshContextMenuDynamicState();
    }

    private void OnContextMenuKeyStateChanged(object? sender, KeyEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        _vm.ModifierStateService.OnKeystateChanged(e);
        _vm.ModifierStateService.RefreshModifierStates();
        RefreshContextMenuDynamicState();
    }

    private void RefreshContextMenuDynamicState()
    {
        if (_vm is null)
        {
            return;
        }

        if (Resources.TryGetResource("TreeGridContextMenu", ActualThemeVariant, out var menuObj) &&
            menuObj is ContextMenu menu)
        {
            // Upstream hides conditional menu items when their Command.CanExecute is false
            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                if (item.Name is "OpenInMlsbMenuItem" or "ConvertToJsonMenuItem" or "ConvertFromJsonMenuItem"
                    or "ExportMenuItem" or "ImportMenuItem" or "CopyRelPathMenuItem" or "CopyAbsPathFileMenuItem"
                    or "CopyAbsPathFolderMenuItem" or "CopyAbsPathRawMenuItem" or "CopyAbsPathArchiveMenuItem"
                    or "OpenInAssetBrowserMenuItem" or "OverwriteWithGameFileMenuItem" or "AddDependenciesMenuItem"
                    or "CreateNewDirectoryMenuItem")
                {
                    var canRun = item.Command?.CanExecute(item.CommandParameter) ?? false;
                    item.IsVisible = canRun;
                }

                if (item.Name == "ConvertToJsonMenuItem")
                {
                    item.Header = _vm.IsShiftKeyPressed ? "Convert from raw JSON" : "Convert to JSON";
                }
                else if (item.Name == "ConvertFromJsonMenuItem")
                {
                    item.Header = _vm.IsShiftKeyPressed ? "Convert game file to JSON" : "Convert from JSON";
                }
            }
        }
    }

    private void OnViewKeyDown(object? sender, KeyEventArgs e)
    {
        _vm?.OnKeyStateChanged(e);
        if (!PESearchBar.IsFocused && e.Key == Key.F7)
        {
            _vm?.CreateNewDirectoryCommand.SafeExecute(null);
            e.Handled = true;
        }
    }

    private void OnViewKeyUp(object? sender, KeyEventArgs e)
    {
        _vm?.OnKeyStateChanged(e);
        if (PESearchBar.IsFocused)
        {
            return;
        }

        if (e.Key == Key.F2)
        {
            _vm?.RenameFileCommand.SafeExecute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            _vm?.DeleteFileCommand.SafeExecute(null);
            e.Handled = true;
        }
    }

    #region Drag & Drop

    private void ConfigureDragAndDrop(Control target)
    {
        DragDrop.SetAllowDrop(target, true);
        target.AddHandler(PointerPressedEvent, OnListBoxPointerPressed, RoutingStrategies.Tunnel);
        target.AddHandler(PointerMovedEvent, OnListBoxPointerMoved, RoutingStrategies.Tunnel);
        target.AddHandler(PointerReleasedEvent, OnListBoxPointerReleased, RoutingStrategies.Tunnel);
        target.AddHandler(DragDrop.DragOverEvent, OnListBoxDragOver);
        target.AddHandler(DragDrop.DragLeaveEvent, OnListBoxDragLeave);
        target.AddHandler(DragDrop.DropEvent, OnListBoxDrop);
    }

    private void OnListBoxPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _dragCandidateModel = null;
        _dragSourceControl = null;
        _dragStartEventArgs = null;

        if (_isDragging || _vm is null || sender is not Control control)
        {
            return;
        }

        var props = e.GetCurrentPoint(control).Properties;
        if (!props.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is Visual sourceVisual)
        {
            // Do not hijack clicks on expander buttons or scrollbar thumbs
            if (sourceVisual.FindAncestorOfType<Avalonia.Controls.Primitives.ToggleButton>() is not null ||
                sourceVisual.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>() is not null)
            {
                return;
            }

            var item = FindRowContainer(sourceVisual);
            var model = ExtractFileSystemModel(item?.DataContext);
            if (model is not null && model.Parent is not null)
            {
                _dragStartPoint = e.GetPosition(control);
                _dragStartEventArgs = e;
                _dragCandidateModel = model;
                _dragSourceControl = control;
            }
        }
    }

    private void OnListBoxPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _dragCandidateModel = null;
        _dragSourceControl = null;
        _dragStartEventArgs = null;
    }

    private async void OnListBoxPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_isDragging || _dragCandidateModel is null || _dragSourceControl is null || _dragStartEventArgs is null || _vm is null)
        {
            return;
        }

        if (!e.GetCurrentPoint(_dragSourceControl).Properties.IsLeftButtonPressed)
        {
            _dragCandidateModel = null;
            _dragSourceControl = null;
            _dragStartEventArgs = null;
            return;
        }

        var currentPos = e.GetPosition(_dragSourceControl);
        var delta = currentPos - _dragStartPoint;
        if (Math.Abs(delta.X) < DragStartThreshold && Math.Abs(delta.Y) < DragStartThreshold)
        {
            return;
        }

        var candidate = _dragCandidateModel;
        var triggerEvent = _dragStartEventArgs;
        _dragCandidateModel = null;
        _dragSourceControl = null;
        _dragStartEventArgs = null;

        var selected = GetSelectedFileSystemModels();
        var draggedModels = selected.Contains(candidate)
            ? selected.Where(static m => m.Parent is not null).ToList()
            : new List<FileSystemModel> { candidate };

        if (draggedModels.Count == 0)
        {
            return;
        }

        var paths = draggedModels.Select(static m => m.FullName).ToList();

        _isDragging = true;
        _vm.IsDragging = true;
        _activeInternalDragPaths = paths;
        try
        {
            var dataTransfer = new DataTransfer();
            dataTransfer.Add(DataTransferItem.Create(ProjectExplorerNodesFormat, string.Join('\n', paths)));
            await DragDrop.DoDragDropAsync(triggerEvent, dataTransfer, DragDropEffects.Move | DragDropEffects.Copy);
        }
        catch (Exception ex)
        {
            (Splat.Locator.Current.GetService(typeof(ILoggerService)) as ILoggerService)?.Warning($"Drag & drop failed: {ex.Message}");
        }
        finally
        {
            ClearDropHighlight();
            _activeInternalDragPaths = null;
            _isDragging = false;
            if (_vm is not null)
            {
                _vm.IsDragging = false;
            }
        }
    }

    private void OnListBoxDragOver(object? sender, DragEventArgs e)
    {
        if (_vm is null)
        {
            e.DragEffects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var item = FindRowContainer(e.Source as Visual);
        var targetModel = ExtractFileSystemModel(item?.DataContext);
        var payload = ReadDropPayload(e);
        var isCopy = IsCopyGesture(e.KeyModifiers);
        var plan = ProjectExplorerDropHelper.PlanDrop(targetModel, payload, GetSelectedFileSystemModels(), isCopy);

        if (plan.IsActionable)
        {
            e.DragEffects = isCopy ? DragDropEffects.Copy : DragDropEffects.Move;
            SetDropHighlight(item);
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
            ClearDropHighlight();
        }

        e.Handled = true;
    }

    private void OnListBoxDragLeave(object? sender, DragEventArgs e)
    {
        ClearDropHighlight();
    }

    private void OnListBoxDrop(object? sender, DragEventArgs e)
    {
        ClearDropHighlight();

        if (_vm is null)
        {
            e.DragEffects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var item = FindRowContainer(e.Source as Visual);
        var targetModel = ExtractFileSystemModel(item?.DataContext);
        var payload = ReadDropPayload(e);
        var isCopy = IsCopyGesture(e.KeyModifiers);
        var plan = ProjectExplorerDropHelper.PlanDrop(targetModel, payload, GetSelectedFileSystemModels(), isCopy);

        ReportDropRefusals(plan);

        if (!plan.IsActionable || plan.TargetDirectory is null)
        {
            e.DragEffects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        _vm.ProcessFileAction(plan.Files, plan.TargetDirectory, isCopyOverride: isCopy);
        e.DragEffects = isCopy ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Handled = true;
    }

    private ProjectExplorerDropHelper.DropPayload ReadDropPayload(DragEventArgs e)
    {
        var internalData = e.DataTransfer.TryGetValue(ProjectExplorerNodesFormat);
        if (!string.IsNullOrEmpty(internalData))
        {
            var paths = internalData.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return new ProjectExplorerDropHelper.DropPayload(ProjectExplorerDropHelper.DropSource.TreeRows, paths);
        }

        if (_activeInternalDragPaths is { Count: > 0 })
        {
            return new ProjectExplorerDropHelper.DropPayload(
                ProjectExplorerDropHelper.DropSource.TreeRows,
                _activeInternalDragPaths);
        }

        var storageItems = e.DataTransfer.TryGetFiles();
        if (storageItems is { Length: > 0 })
        {
            var externalPaths = storageItems
                .Select(static s => s.TryGetLocalPath())
                .Where(static p => !string.IsNullOrWhiteSpace(p))
                .Cast<string>()
                .ToList();
            if (externalPaths.Count > 0)
            {
                return new ProjectExplorerDropHelper.DropPayload(
                    ProjectExplorerDropHelper.DropSource.ExternalFiles,
                    externalPaths);
            }
        }

        return new ProjectExplorerDropHelper.DropPayload(ProjectExplorerDropHelper.DropSource.None, []);
    }

    private void ReportDropRefusals(ProjectExplorerDropHelper.DropPlan plan)
    {
        var logger = Splat.Locator.Current.GetService(typeof(ILoggerService)) as ILoggerService;
        if (logger is null)
        {
            return;
        }

        if (plan.Rejection == ProjectExplorerDropHelper.DropRejection.ProjectRoot)
        {
            logger.Warning("Cannot drop files into the project root. Drop them into archive, raw, or resources.");
            return;
        }

        foreach (var dir in plan.RefusedDirectories)
        {
            logger.Warning($"Cannot move directory '{Path.GetFileName(dir)}' into one of its own subdirectories.");
        }
    }

    private IReadOnlyList<FileSystemModel> GetSelectedFileSystemModels()
    {
        if (_vm is null)
        {
            return [];
        }

        var list = _vm.SelectedItems?.OfType<FileSystemModel>().ToList() ?? [];
        if (list.Count == 0 && _vm.SelectedItem is not null)
        {
            list.Add(_vm.SelectedItem);
        }

        return list;
    }

    private static Control? FindRowContainer(Visual? visual)
    {
        if (visual is null)
        {
            return null;
        }

        return (Control?)visual.FindAncestorOfType<ListBoxItem>()
            ?? visual.FindAncestorOfType<DataGridRow>();
    }

    private static FileSystemModel? ExtractFileSystemModel(object? dataContext) =>
        dataContext switch
        {
            FlatTreeRow { Item: FileSystemModel m } => m,
            FileSystemModel m => m,
            _ => null
        };

    private static bool IsCopyGesture(KeyModifiers modifiers) =>
        modifiers.HasFlag(KeyModifiers.Control)
        || modifiers.HasFlag(KeyModifiers.Meta)
        || modifiers.HasFlag(KeyModifiers.Alt);

    private void SetDropHighlight(Control? item)
    {
        if (ReferenceEquals(_dropHighlightItem, item))
        {
            return;
        }

        ClearDropHighlight();
        if (item is not Avalonia.Controls.Primitives.TemplatedControl templated)
        {
            return;
        }

        _dropHighlightItem = item;
        _dropHighlightSavedBackground = templated.Background;
        _dropHighlightSavedBorderBrush = templated.BorderBrush;
        _dropHighlightSavedBorderThickness = templated.BorderThickness;

        templated.Background = DropHighlightBackground;
        templated.BorderBrush = DropHighlightBorder;
        templated.BorderThickness = new Thickness(1);
    }

    private void ClearDropHighlight()
    {
        if (_dropHighlightItem is not Avalonia.Controls.Primitives.TemplatedControl templated)
        {
            _dropHighlightItem = null;
            return;
        }

        templated.Background = _dropHighlightSavedBackground;
        templated.BorderBrush = _dropHighlightSavedBorderBrush;
        templated.BorderThickness = _dropHighlightSavedBorderThickness;
        _dropHighlightItem = null;
        _dropHighlightSavedBackground = null;
        _dropHighlightSavedBorderBrush = null;
        _dropHighlightSavedBorderThickness = default;
    }

    #endregion
}
