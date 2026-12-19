using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using WolvenKit.App.ViewModels.Exporters;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Common.Model.Arguments;

namespace WolvenKit.Desktop.Views.Exporters;

public partial class ExportView : UserControl
{
    private static readonly HashSet<string> s_collectionProps =
    [
        nameof(MeshExportArgs.Rig),
        nameof(MeshExportArgs.MultiMeshMeshes),
        nameof(MeshExportArgs.MultiMeshRigs),
        nameof(OpusExportArgs.SelectedForExport),
    ];

    private readonly ObservableCollection<ImportExportItemViewModel> _filteredItems = [];
    private ExportViewModel? _vm;

    public ExportView()
    {
        InitializeComponent();

        ExportGrid.ItemsSource = _filteredItems;
        OverlayPropertyGrid.ValueChanged += OnPropertyValueChanged;
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) => _vm?.RefreshCommand.Execute(null);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        DetachViewModel();

        if (DataContext is not ExportViewModel vm)
        {
            return;
        }

        _vm = vm;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.Items.CollectionChanged += OnItemsCollectionChanged;
        _vm.OnRefresh += OnVmRefreshed;

        RebuildFilteredItems();
        BindPropertyGrid(_vm.SelectedObject?.Properties);
        NotifyCommands();
    }

    private void BindPropertyGrid(ImportExportArgs? args)
    {
        OverlayPropertyGrid.SetObject(
            args,
            collectionPropertyNames: s_collectionProps,
            collectionEditorCallback: (targetObj, propName) =>
            {
                if (_vm is not null && targetObj is ExportArgs exportArgs)
                {
                    return _vm.InitCollectionEditor(new CallbackArguments(exportArgs, propName));
                }

                return Task.CompletedTask;
            });
    }

    private void DetachViewModel()
    {
        if (_vm is null)
        {
            return;
        }

        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.Items.CollectionChanged -= OnItemsCollectionChanged;
        _vm.OnRefresh -= OnVmRefreshed;
        _vm = null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        if (e.PropertyName == nameof(AbstractImportExportViewModel.SelectedObject))
        {
            Dispatcher.UIThread.Post(() => BindPropertyGrid(_vm?.SelectedObject?.Properties));
        }
        else if (e.PropertyName == nameof(AbstractImportExportViewModel.Items))
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_vm?.Items is not null)
                {
                    _vm.Items.CollectionChanged += OnItemsCollectionChanged;
                }

                RebuildFilteredItems();
            });
        }
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Dispatcher.UIThread.Post(RebuildFilteredItems);

    private void OnVmRefreshed(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            RebuildFilteredItems();
            NotifyCommands();
        });

    private void OnFilterTextChanged(object? sender, TextChangedEventArgs e) => RebuildFilteredItems();

    private void RebuildFilteredItems()
    {
        _filteredItems.Clear();
        if (_vm is null)
        {
            return;
        }

        var query = FilterTextBox.Text?.Trim() ?? string.Empty;
        _vm.VisibleItemPaths.Clear();

        foreach (var item in _vm.Items)
        {
            if (string.IsNullOrEmpty(query) ||
                item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.FullPath.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                _filteredItems.Add(item);
                _vm.VisibleItemPaths.Add(item.BaseFile);
            }
        }

        _vm.HasItems = _vm.Items.Count > 0;
        NotifyCommands();
    }

    private void OnSelectAllClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb)
        {
            return;
        }

        var isChecked = cb.IsChecked == true;
        foreach (var item in _filteredItems)
        {
            item.IsChecked = isChecked;
        }

        NotifyCommands();
    }

    private void OnRowCheckChanged(object? sender, RoutedEventArgs e) => NotifyCommands();

    private void OnGridSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        foreach (var added in e.AddedItems.OfType<ImportExportItemViewModel>())
        {
            added.IsChecked = true;
        }

        _vm.SelectedObject = ExportGrid.SelectedItem as ImportExportItemViewModel;
        BindPropertyGrid(_vm.SelectedObject?.Properties);
        NotifyCommands();
    }

    private void OnPropertyValueChanged()
    {
        if (_vm?.SelectedObject is { } selected)
        {
            selected.PropertiesDisplay = selected.Properties.ToString();
        }
    }

    private void NotifyCommands()
    {
        if (_vm is null)
        {
            return;
        }

        _vm.ProcessAllCommand.NotifyCanExecuteChanged();
        _vm.ProcessSelectedCommand.NotifyCanExecuteChanged();
        _vm.CopyArgumentsTemplateToCommand.NotifyCanExecuteChanged();
        _vm.PasteArgumentsTemplateToCommand.NotifyCanExecuteChanged();
        _vm.ImportSettingsCommand.NotifyCanExecuteChanged();
    }
}
