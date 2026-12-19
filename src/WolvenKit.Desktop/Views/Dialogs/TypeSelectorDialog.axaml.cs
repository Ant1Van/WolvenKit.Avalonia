using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs;

public partial class TypeSelectorDialog : UserControl
{
    private readonly ObservableCollection<TypeEntry> _filteredEntries = [];
    private TypeSelectorDialogViewModel? _vm;

    public TypeSelectorDialog()
    {
        InitializeComponent();
        TypeDataGrid.ItemsSource = _filteredEntries;
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) =>
        {
            RebuildEntries();
            FilterTextBox.Focus();
        };
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.Entries.CollectionChanged -= OnEntriesCollectionChanged;
        }

        _vm = DataContext as TypeSelectorDialogViewModel;
        if (_vm is not null)
        {
            _vm.Entries.CollectionChanged += OnEntriesCollectionChanged;
        }

        FilterTextBox.Text = string.Empty;
        RebuildEntries();
    }

    private void OnEntriesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildEntries();

    private void OnFilterTextChanged(object? sender, TextChangedEventArgs e) => RebuildEntries();

    private void RebuildEntries()
    {
        _filteredEntries.Clear();
        if (_vm is null)
        {
            return;
        }

        var query = FilterTextBox.Text?.Trim() ?? string.Empty;
        foreach (var entry in _vm.Entries)
        {
            if (string.IsNullOrEmpty(query) ||
                entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                entry.Description.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                _filteredEntries.Add(entry);
            }
        }
    }

    private void OnTypeGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm?.OkCommand.CanExecute(null) == true)
        {
            _vm.OkCommand.Execute(null);
        }
    }

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm?.OkCommand.CanExecute(null) == true)
        {
            e.Handled = true;
            _vm.OkCommand.Execute(null);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _vm?.CancelCommand.Execute(null);
        }
    }
}
