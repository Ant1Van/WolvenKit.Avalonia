using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.Common.Model;

namespace WolvenKit.Desktop.Views.Dialogs;

public partial class NewFileView : UserControl
{
    private readonly ObservableCollection<AddFileModel> _filteredFiles = [];
    private NewFileViewModel? _vm;

    public NewFileView()
    {
        InitializeComponent();
        FilesGrid.ItemsSource = _filteredFiles;
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) => RebuildFiles();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _vm = DataContext as NewFileViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnViewModelPropertyChanged;
        }

        TemplateDropdown.IsVisible = _vm?.RedTypeTemplateDropdownViewModel is not null;
        RebuildFiles();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NewFileViewModel.SelectedCategory))
        {
            RebuildFiles();
        }
    }

    private void OnCategorySelectionChanged(object? sender, SelectionChangedEventArgs e) => RebuildFiles();

    private void OnFileFilterTextChanged(object? sender, TextChangedEventArgs e) => RebuildFiles();

    private void RebuildFiles()
    {
        _filteredFiles.Clear();
        var files = _vm?.SelectedCategory?.Files;
        if (files is null)
        {
            return;
        }

        var query = FileFilterTextBox.Text?.Trim() ?? string.Empty;
        foreach (var file in files)
        {
            if (string.IsNullOrEmpty(query) ||
                (file.FullText?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (file.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (file.Extension?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (file.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                _filteredFiles.Add(file);
            }
        }
    }

    private void OnFilesGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm?.OkCommand.CanExecute(null) == true)
        {
            _vm.OkCommand.Execute(null);
        }
    }

    private void OnFileNameKeyDown(object? sender, KeyEventArgs e)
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
