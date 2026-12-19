using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using WolvenKit.App.Models;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public sealed class SaveGameRow : IDisposable
{
    public SaveGame Model { get; }
    public string DirName => Model.DirName;
    public DateTime LastModified => Model.LastModified;
    public string LastModifiedDisplay => Model.LastModified.ToString("g");
    public Bitmap? Thumbnail { get; }

    public SaveGameRow(SaveGame model)
    {
        Model = model;
        if (!string.IsNullOrWhiteSpace(model.Screenshot) && File.Exists(model.Screenshot))
        {
            try
            {
                Thumbnail = new Bitmap(model.Screenshot);
            }
            catch
            {
                Thumbnail = null;
            }
        }
    }

    public void Dispose() => Thumbnail?.Dispose();
}

public partial class SaveGameSelectionDialog : Window
{
    private readonly List<SaveGameRow> _allRows = [];
    private readonly ObservableCollection<SaveGameRow> _filteredRows = [];

    public SaveGameSelectionDialogModel ViewModel { get; }

    public SaveGameSelectionDialog() : this(new SaveGameSelectionDialogModel(), null)
    {
    }

    public SaveGameSelectionDialog(SaveGameSelectionDialogModel viewModel, string? currentSaveName = null)
    {
        ViewModel = viewModel;
        if (!string.IsNullOrEmpty(currentSaveName))
        {
            ViewModel.SetSelectedSave(currentSaveName);
        }

        DataContext = ViewModel;
        InitializeComponent();

        foreach (var sg in ViewModel.SaveGames)
        {
            _allRows.Add(new SaveGameRow(sg));
        }

        SaveDataGrid.ItemsSource = _filteredRows;
        RebuildRows();

        if (ViewModel.SelectedEntry is not null)
        {
            SaveDataGrid.SelectedItem = _filteredRows.FirstOrDefault(r => r.Model == ViewModel.SelectedEntry);
        }
    }

    private void OnFilterTextChanged(object? sender, TextChangedEventArgs e) => RebuildRows();

    private void RebuildRows()
    {
        _filteredRows.Clear();
        var query = FilterTextBox.Text?.Trim() ?? string.Empty;
        foreach (var row in _allRows)
        {
            if (string.IsNullOrEmpty(query) ||
                row.DirName.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                _filteredRows.Add(row);
            }
        }
    }

    private void OnSaveSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        ViewModel.SelectedEntry = (SaveDataGrid.SelectedItem as SaveGameRow)?.Model;
    }

    private void OnSaveDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ViewModel.SelectedEntry is not null)
        {
            Close(true);
        }
    }

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Close(true);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(false);
        }
    }

    private void OnFinishClick(object? sender, RoutedEventArgs e) => Close(true);
    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    protected override void OnClosed(EventArgs e)
    {
        foreach (var row in _allRows)
        {
            row.Dispose();
        }

        _allRows.Clear();
        base.OnClosed(e);
    }
}
