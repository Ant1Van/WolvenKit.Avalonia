using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.App.ViewModels.Scripting;
using WolvenKit.Modkit.Scripting;

namespace WolvenKit.Desktop.Views.Dialogs;

public sealed class ScriptManagerRow
{
    public ScriptViewModel Model { get; }
    public bool IsDirectory => Model is ScriptDirectoryViewModel;
    public ScriptFileViewModel? FileModel => Model as ScriptFileViewModel;

    public string Name => IsDirectory ? $"▾ {Model.Name}" : Model.Name;
    public string Version => FileModel?.Version ?? string.Empty;
    public bool CanEnable => Model.CanEnable;
    public bool CanExecute => Model.CanExecute;
    public bool CanDelete => Model.CanDelete;
    public Thickness IndentMargin => IsDirectory ? new Thickness(4, 0, 0, 0) : new Thickness(20, 0, 0, 0);
    public FontWeight NameWeight => IsDirectory ? FontWeight.SemiBold : FontWeight.Normal;
    public IBrush NameBrush => IsDirectory ? Brushes.LightGray : Brushes.White;

    public bool Enabled
    {
        get => Model.Enabled;
        set => Model.Enabled = value;
    }

    public ScriptManagerRow(ScriptViewModel model) => Model = model;
}

public partial class ScriptManagerView : UserControl
{
    private readonly ObservableCollection<ScriptManagerRow> _rows = [];
    private ScriptManagerViewModel? _vm;

    public ScriptManagerView()
    {
        InitializeComponent();
        ScriptsGrid.ItemsSource = _rows;
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) => RebuildRows();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.Scripts.CollectionChanged -= OnScriptsCollectionChanged;
        }

        _vm = DataContext as ScriptManagerViewModel;
        if (_vm is not null)
        {
            _vm.Scripts.CollectionChanged += OnScriptsCollectionChanged;
        }

        RebuildRows();
    }

    private void OnScriptsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildRows();

    private void OnScriptTypeTabChanged(object? sender, SelectionChangedEventArgs e) => RebuildRows();

    private ScriptType GetSelectedTabType() =>
        ScriptTypeTabControl.SelectedIndex switch
        {
            1 => ScriptType.Hook,
            2 => ScriptType.Lib,
            3 => ScriptType.Ui,
            _ => ScriptType.General,
        };

    private void RebuildRows()
    {
        _rows.Clear();
        if (_vm is null)
        {
            return;
        }

        var selectedType = GetSelectedTabType();
        foreach (var entry in _vm.Scripts)
        {
            if (entry is ScriptDirectoryViewModel dir && dir.Type == selectedType)
            {
                _rows.Add(new ScriptManagerRow(dir));
                foreach (var file in dir.Files)
                {
                    if (file.Type == selectedType)
                    {
                        _rows.Add(new ScriptManagerRow(file));
                    }
                }
            }
            else if (entry is ScriptFileViewModel file && file.Type == selectedType)
            {
                _rows.Add(new ScriptManagerRow(file));
            }
        }
    }

    private void OnScriptSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ScriptsGrid.SelectedItem is ScriptManagerRow { FileModel: { } scriptFile })
        {
            VersionText.Text = scriptFile.Version ?? string.Empty;
            AuthorText.Text = scriptFile.Author ?? string.Empty;
            DescriptionText.Text = scriptFile.Description ?? string.Empty;
            UsageText.Text = scriptFile.Usage ?? string.Empty;
        }
        else
        {
            VersionText.Text = string.Empty;
            AuthorText.Text = string.Empty;
            DescriptionText.Text = string.Empty;
            UsageText.Text = string.Empty;
        }
    }

    private async void OnScriptDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm is null || ScriptsGrid.SelectedItem is not ScriptManagerRow { FileModel: { } scriptFile })
        {
            return;
        }

        await _vm.OpenFile(scriptFile);
    }

    private async void OnRunClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not Button { DataContext: ScriptManagerRow { FileModel: { } scriptFile } })
        {
            return;
        }

        await _vm.RunFile(scriptFile);
    }

    private async void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not Button { DataContext: ScriptManagerRow { FileModel: { } scriptFile } })
        {
            return;
        }

        await _vm.DeleteFile(scriptFile);
    }

    private void OnAddClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        _vm.AddScript(FileNameTextBox.Text ?? string.Empty, GetSelectedTabType());
        FileNameTextBox.Text = string.Empty;
    }
}
