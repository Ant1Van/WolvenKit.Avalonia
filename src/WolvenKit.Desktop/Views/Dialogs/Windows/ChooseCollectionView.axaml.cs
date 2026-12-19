using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class ChooseCollectionView : Window
{
    private readonly ObservableCollection<IDisplayable> _filteredAvailable = [];
    private readonly ObservableCollection<IDisplayable> _filteredSelected = [];

    public ChooseCollectionViewModel ViewModel { get; }

    public ChooseCollectionView() : this(new ChooseCollectionViewModel())
    {
    }

    public ChooseCollectionView(ChooseCollectionViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();

        AvailableDataGrid.ItemsSource = _filteredAvailable;
        SelectedDataGrid.ItemsSource = _filteredSelected;

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        AttachCollections();
        RebuildAvailable();
        RebuildSelected();
    }

    private void AttachCollections()
    {
        ViewModel.AvailableItems.CollectionChanged -= OnAvailableCollectionChanged;
        ViewModel.AvailableItems.CollectionChanged += OnAvailableCollectionChanged;
        ViewModel.SelectedItems.CollectionChanged -= OnSelectedCollectionChanged;
        ViewModel.SelectedItems.CollectionChanged += OnSelectedCollectionChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChooseCollectionViewModel.AvailableItems))
        {
            AttachCollections();
            RebuildAvailable();
        }
        else if (e.PropertyName == nameof(ChooseCollectionViewModel.SelectedItems))
        {
            AttachCollections();
            RebuildSelected();
        }
    }

    private void OnAvailableCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildAvailable();
    private void OnSelectedCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildSelected();

    private void OnAvailableFilterChanged(object? sender, TextChangedEventArgs e) => RebuildAvailable();
    private void OnSelectedFilterChanged(object? sender, TextChangedEventArgs e) => RebuildSelected();

    private void RebuildAvailable()
    {
        _filteredAvailable.Clear();
        var query = AvailableFilterBox.Text?.Trim() ?? string.Empty;
        foreach (var item in ViewModel.AvailableItems)
        {
            if (string.IsNullOrEmpty(query) ||
                item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Info.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Path.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                _filteredAvailable.Add(item);
            }
        }
    }

    private void RebuildSelected()
    {
        _filteredSelected.Clear();
        var query = SelectedFilterBox.Text?.Trim() ?? string.Empty;
        foreach (var item in ViewModel.SelectedItems)
        {
            if (string.IsNullOrEmpty(query) ||
                item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Path.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                _filteredSelected.Add(item);
            }
        }
    }

    private void OnAvailableSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        ViewModel.SelectedAvailableItem = AvailableDataGrid.SelectedItem as IDisplayable;
        ViewModel.SelectedAvailableItems = new ObservableCollection<object>(
            AvailableDataGrid.SelectedItems?.Cast<object>() ?? []);
    }

    private void OnSelectedSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        ViewModel.SelectedSelectedItem = SelectedDataGrid.SelectedItem as IDisplayable;
        ViewModel.SelectedSelectedItems = new ObservableCollection<object>(
            SelectedDataGrid.SelectedItems?.Cast<object>() ?? []);
    }

    private void OnAvailableDoubleTapped(object? sender, TappedEventArgs e) => ViewModel.AddItemCommand.Execute(null);
    private void OnSelectedDoubleTapped(object? sender, TappedEventArgs e) => ViewModel.RemoveItemCommand.Execute(null);

    private void OnFinishClick(object? sender, RoutedEventArgs e) => Close(true);
    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
