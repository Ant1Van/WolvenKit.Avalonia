using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Splat;
using WolvenKit.App.Extensions;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Common.Interfaces;
using WolvenKit.Common.Model;
using WolvenKit.Core.Interfaces;
using WolvenKit.Core.Services;
using WolvenKit.Desktop.Controls;
using WolvenKit.Desktop.Views.Templates;

namespace WolvenKit.Desktop.Views.Tools;

public partial class AssetBrowserView : UserControl
{
    private readonly ObservableCollection<FlatTreeRow> _leftRows = [];
    private readonly IModifierViewStateService? _modifierViewSvc;

    private AssetBrowserViewModel? _vm;
    private bool _isMenuOpen;
    private bool _syncingLeftSelection;
    private bool _initializedRootExpansion;

    [GeneratedRegex(@"(?<=archive:)([^><|&]+)")]
    private static partial Regex ArchiveSearchRegex();

    public AssetBrowserView()
    {
        InitializeComponent();

        _modifierViewSvc = Locator.Current.GetService<IModifierViewStateService>();
        if (_modifierViewSvc is not null)
        {
            _modifierViewSvc.ModifierStateChanged += OnModifierStateChanged;
        }

        LeftNavigation.Rows = _leftRows;
        LeftNavigation.RowToggleRequested += OnLeftRowToggleRequested;
        LeftNavigation.RowActivated += OnLeftRowActivated;
        LeftNavigation.RowsSelectionChanged += OnLeftRowsSelectionChanged;
        LeftNavigation.InnerListBox.ContextMenu = BuildLeftContextMenu();

        DataContextChanged += OnDataContextChanged;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_modifierViewSvc is not null)
        {
            _modifierViewSvc.ModifierStateChanged -= OnModifierStateChanged;
        }
    }

    private ContextMenu BuildLeftContextMenu()
    {
        var menu = new ContextMenu();

        var expandItem = new MenuItem
        {
            Header = "Expand",
            Icon = new IconBox { IconPack = IconPackType.Material, Kind = "ArrowExpandVertical", Size = 14 },
        };
        expandItem.Click += (_, _) => ExpandSelectedLeftNode();

        var collapseItem = new MenuItem
        {
            Header = "Collapse",
            Icon = new IconBox { IconPack = IconPackType.Material, Kind = "ArrowCollapseVertical", Size = 14 },
        };
        collapseItem.Click += (_, _) => CollapseSelectedLeftNode();

        var collapseAllItem = new MenuItem
        {
            Header = "Collapse all",
            Icon = new IconBox { IconPack = IconPackType.Material, Kind = "CollapseAll", Size = 14 },
        };
        collapseAllItem.Click += (_, _) => CollapseAllLeftNodes();

        menu.Items.Add(expandItem);
        menu.Items.Add(collapseItem);
        menu.Items.Add(collapseAllItem);
        return menu;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        DetachViewModel();

        if (DataContext is not AssetBrowserViewModel vm)
        {
            return;
        }

        _vm = vm;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        SubscribeLeftItems(_vm.LeftItems);
        _initializedRootExpansion = false;
        RebuildLeftTree();
    }

    private void DetachViewModel()
    {
        if (_vm is null)
        {
            return;
        }

        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        if (_vm.LeftItems is not null)
        {
            _vm.LeftItems.CollectionChanged -= OnLeftItemsCollectionChanged;
        }

        _vm = null;
    }

    private void SubscribeLeftItems(ObservableCollection<RedFileSystemModel>? items)
    {
        if (items is not null)
        {
            items.CollectionChanged += OnLeftItemsCollectionChanged;
        }
    }

    private void OnLeftItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(RebuildLeftTree);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(AssetBrowserViewModel.LeftItems):
                Dispatcher.UIThread.Post(() =>
                {
                    SubscribeLeftItems(_vm?.LeftItems);
                    _initializedRootExpansion = false;
                    RebuildLeftTree();
                });
                break;

            case nameof(AssetBrowserViewModel.LeftSelectedItem):
                if (!_syncingLeftSelection)
                {
                    Dispatcher.UIThread.Post(SyncLeftSelectionFromViewModel);
                }
                break;

            case nameof(AssetBrowserViewModel.RightSelectedItem):
                Dispatcher.UIThread.Post(() =>
                {
                    if (_vm?.RightSelectedItem is { } selected &&
                        !ReferenceEquals(RightFileView.SelectedItem, selected))
                    {
                        RightFileView.SelectedItem = selected;
                        RightFileView.ScrollIntoView(selected, null);
                    }
                });
                break;
        }
    }

    private void RebuildLeftTree()
    {
        if (_vm?.LeftItems is null)
        {
            _leftRows.Clear();
            return;
        }

        var selectedModel = _vm.LeftSelectedItem as RedFileSystemModel;

        // Match upstream SfTreeGrid AutoExpandMode="RootNodesExpanded"
        if (!_initializedRootExpansion && _vm.LeftItems.Count > 0)
        {
            foreach (var root in _vm.LeftItems)
            {
                root.IsExpanded = true;
            }

            _initializedRootExpansion = true;
        }

        var projected = new List<FlatTreeRow>();
        foreach (var root in _vm.LeftItems)
        {
            ProjectLeftNode(root, 0, projected);
        }

        _syncingLeftSelection = true;
        try
        {
            _leftRows.Clear();
            foreach (var row in projected)
            {
                _leftRows.Add(row);
            }

            if (selectedModel is not null)
            {
                var matchingRow = _leftRows.FirstOrDefault(r => ReferenceEquals(r.Item, selectedModel));
                if (matchingRow is not null)
                {
                    LeftNavigation.SelectedRow = matchingRow;
                }
            }
        }
        finally
        {
            _syncingLeftSelection = false;
        }
    }

    private static void ProjectLeftNode(RedFileSystemModel node, int depth, List<FlatTreeRow> output)
    {
        var hasChildren = !node.Directories.IsEmpty;
        var isExpanded = hasChildren && node.IsExpanded;
        output.Add(new FlatTreeRow(node, depth, hasChildren, isExpanded));

        if (isExpanded)
        {
            foreach (var child in node.RedFileSystemModels)
            {
                ProjectLeftNode(child, depth + 1, output);
            }
        }
    }

    private void SyncLeftSelectionFromViewModel()
    {
        if (_vm is null)
        {
            return;
        }

        if (_vm.LeftSelectedItem is not RedFileSystemModel target)
        {
            _syncingLeftSelection = true;
            try
            {
                LeftNavigation.SelectedRow = null;
            }
            finally
            {
                _syncingLeftSelection = false;
            }

            return;
        }

        // Ensure rebuild reflects any IsExpanded changes done by BrowseToFolder
        RebuildLeftTree();

        var row = _leftRows.FirstOrDefault(r => ReferenceEquals(r.Item, target));
        if (row is not null)
        {
            _syncingLeftSelection = true;
            try
            {
                LeftNavigation.SelectedRow = row;
                LeftNavigation.ScrollIntoView(row);
            }
            finally
            {
                _syncingLeftSelection = false;
            }

            PopulateRightItemsFromDirectory(target);
        }
    }

    private static string NaturalSortKey(string text) =>
        Regex.Replace(text, @"\d+", m => m.Value.PadLeft(16, '0'));

    private void PopulateRightItemsFromDirectory(RedFileSystemModel model)
    {
        if (_vm is null)
        {
            return;
        }

        _vm.RightItems.SuppressNotification = true;
        _vm.RightItems.Clear();
        _vm.RightItems.AddRange(model.Directories
            .Select(h => new RedDirectoryViewModel(h.Value))
            .OrderBy(el => NaturalSortKey(el.Name), StringComparer.OrdinalIgnoreCase));
        _vm.RightItems.AddRange(model.Files
            .Select(h => new RedFileViewModel(h))
            .OrderBy(el => NaturalSortKey(el.Name), StringComparer.OrdinalIgnoreCase));
        _vm.RightItems.SuppressNotification = false;
    }

    private void OnLeftRowExpanderClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: FlatTreeRow row })
        {
            ToggleLeftRow(row);
            e.Handled = true;
        }
    }

    private void OnLeftRowToggleRequested(object? sender, FlatTreeRow row) => ToggleLeftRow(row);

    private void OnLeftRowActivated(object? sender, FlatTreeRow row) => ToggleLeftRow(row);

    private void ToggleLeftRow(FlatTreeRow row)
    {
        if (row.Item is not RedFileSystemModel model || model.Directories.IsEmpty)
        {
            return;
        }

        model.IsExpanded = !model.IsExpanded;
        RebuildLeftTree();
    }

    private void OnLeftRowsSelectionChanged(object? sender, IReadOnlyList<FlatTreeRow> rows)
    {
        if (_syncingLeftSelection || _vm is null)
        {
            return;
        }

        if (LeftNavigation.SelectedRow?.Item is not RedFileSystemModel model)
        {
            return;
        }

        _syncingLeftSelection = true;
        try
        {
            _vm.LeftSelectedItem = model;
        }
        finally
        {
            _syncingLeftSelection = false;
        }

        PopulateRightItemsFromDirectory(model);
    }

    private void LeftNavigationHomeButton_OnClick(object? sender, RoutedEventArgs e) => CollapseAllLeftNodes();

    private void ExpandSelectedLeftNode()
    {
        if (LeftNavigation.SelectedRow?.Item is RedFileSystemModel model && !model.Directories.IsEmpty)
        {
            model.IsExpanded = true;
            RebuildLeftTree();
        }
    }

    private void CollapseSelectedLeftNode()
    {
        if (LeftNavigation.SelectedRow?.Item is RedFileSystemModel model)
        {
            model.IsExpanded = false;
            RebuildLeftTree();
        }
    }

    private void CollapseAllLeftNodes()
    {
        if (_vm?.LeftItems is null)
        {
            return;
        }

        foreach (var root in _vm.LeftItems)
        {
            CollapseRecursive(root);
        }

        RebuildLeftTree();

        static void CollapseRecursive(RedFileSystemModel node)
        {
            node.IsExpanded = false;
            foreach (var child in node.Directories.Values)
            {
                CollapseRecursive(child);
            }
        }
    }

    private void OnModBrowserToggleClick(object? sender, RoutedEventArgs e)
    {
        _vm?.ToggleModBrowserCommand.SafeExecute(null);
    }

    private void OnSearchBarKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            TriggerSearch();
            e.Handled = true;
        }
    }

    private void OnSearchSubmitClick(object? sender, RoutedEventArgs e) => TriggerSearch();

    private void TriggerSearch()
    {
        if (_vm is null)
        {
            return;
        }

        var query = FileSearchBar.Text ?? string.Empty;
        _vm.SearchBarText = query;
        _ = _vm.PerformSearch(query);
    }

    private void ReloadModBrowserButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        _vm.ScanModArchives();
        _vm.Refresh();
    }

    private void ScanModArchivesButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        if (_vm.LeftSelectedItem is RedFileSystemModel fs &&
            fs.Name.EndsWith(".archive", StringComparison.OrdinalIgnoreCase))
        {
            _vm.ScanModArchives(true, fs.Name);
        }
        else if (_vm.SearchBarText is string s && ArchiveSearchRegex().Match(s) is { Success: true } match)
        {
            _vm.ScanModArchives(true, match.Value.Trim());
        }
        else
        {
            _vm.ScanModArchives(true, null);
        }

        _vm.Refresh();
    }

    private void OnSelectAllCheckBoxClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not CheckBox cb)
        {
            return;
        }

        var checkAll = cb.IsChecked == true;
        foreach (var item in _vm.RightItems)
        {
            item.IsChecked = checkAll;
        }
    }

    private void OnRightFileViewSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        foreach (var item in e.AddedItems)
        {
            if (item is IFileSystemViewModel fsvm)
            {
                fsvm.IsChecked = true;
            }
        }

        foreach (var item in e.RemovedItems)
        {
            if (item is IFileSystemViewModel fsvm)
            {
                fsvm.IsChecked = false;
            }
        }

        _vm.RightSelectedItems.Clear();
        if (RightFileView.SelectedItems is not null)
        {
            foreach (var item in RightFileView.SelectedItems)
            {
                _vm.RightSelectedItems.Add(item);
            }
        }

        _vm.RightSelectedItem = RightFileView.SelectedItem as IFileSystemViewModel
                                ?? _vm.RightSelectedItems.OfType<IFileSystemViewModel>().LastOrDefault();

        if (_vm.RightSelectedItem is { } selectedItem)
        {
            Locator.Current.GetService<PropertiesViewModel>()?.ExecuteSelectFile(selectedItem);
        }

        _vm.UpdateSearchInArchives();
    }

    private void OnRightFileViewDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        if (_vm.RightSelectedItem is RedDirectoryViewModel dirVm)
        {
            dirVm.GetModel().IsExpanded = true;
            if (_vm.LeftSelectedItem is RedFileSystemModel currentLeft)
            {
                currentLeft.IsExpanded = true;
            }
        }

        _vm.OpenFileSystemItemCommand.SafeExecute(null);
    }

    private void OnModifierStateChanged() => Dispatcher.UIThread.Post(() =>
    {
        _vm?.RefreshModifierStates();
        if (_isMenuOpen)
        {
            RefreshRightContextMenuState();
        }
    });

    private void OnRightContextMenuOpening(object? sender, CancelEventArgs e)
    {
        _isMenuOpen = true;
        _vm?.RefreshModifierStates();
        _vm?.UpdateSearchInArchives();
        RefreshRightContextMenuState();
    }

    private void OnRightContextMenuClosed(object? sender, RoutedEventArgs e) => _isMenuOpen = false;

    private void RefreshRightContextMenuState()
    {
        if (_vm is null)
        {
            return;
        }

        // Rebuild dynamic "Add selected from archive" submenu
        AddFromArchiveMenuItem.Items.Clear();
        foreach (var archive in _vm.AddFromArchiveItems)
        {
            var item = new MenuItem
            {
                Header = archive.Name,
                Command = _vm.AddFromArchiveCommand,
                CommandParameter = archive,
            };
            AddFromArchiveMenuItem.Items.Add(item);
        }

        AddFromArchiveMenuItem.IsEnabled = AddFromArchiveMenuItem.Items.Count > 0;

        // Upstream hides Copy menu variants based on Shift/Ctrl CanExecute
        CopyPathMenuItem.IsVisible = _vm.CopyRelPathCommand.CanExecute(null);
        CopyNameMenuItem.IsVisible = _vm.CopyRelPathFileNameCommand.CanExecute(null);
        CopyNameNoExtMenuItem.IsVisible = _vm.CopyRelPathFileNameNoExtensionCommand.CanExecute(null);
    }

    private void OnContextMenuKeyStateChanged(object? sender, KeyEventArgs e)
    {
        if (_isMenuOpen)
        {
            _modifierViewSvc?.OnKeystateChanged(e);
            _vm?.RefreshModifierStates();
            RefreshRightContextMenuState();
        }
    }

    private void OnViewKeyStateChanged(object? sender, KeyEventArgs e)
    {
        if (!_isMenuOpen)
        {
            _modifierViewSvc?.OnKeystateChanged(e);
        }
    }
}
