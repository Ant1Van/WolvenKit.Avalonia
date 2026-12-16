using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WolvenKit.App.Interaction;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Desktop.Controls;

namespace WolvenKit.Desktop.Views.Tools;

public partial class TweakBrowserView : UserControl
{
    private readonly ObservableCollection<FlatTreeRow> _recordRows = [];
    private readonly ObservableCollection<FlatTreeRow> _flatRows = [];
    private readonly ObservableCollection<FlatTreeRow> _queryRows = [];
    private readonly ObservableCollection<FlatTreeRow> _groupTagRows = [];

    private TweakBrowserViewModel? _vm;

    public TweakBrowserView()
    {
        InitializeComponent();

        ConfigureInspectorTree(RecordInspectorTree, _recordRows);
        ConfigureInspectorTree(FlatInspectorTree, _flatRows);
        ConfigureInspectorTree(QueryInspectorTree, _queryRows);
        ConfigureInspectorTree(GroupTagInspectorTree, _groupTagRows);

        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += OnAttachedToVisualTree;
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_vm is { IsLoading: true })
        {
            _ = _vm.LoadTweakDBAsync();
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _vm = DataContext as TweakBrowserViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnViewModelPropertyChanged;
            RebuildAllInspectors();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(TweakBrowserViewModel.SelectedRecord):
                Dispatcher.UIThread.Post(() => ProjectChunks(_vm.SelectedRecord, _recordRows));
                break;
            case nameof(TweakBrowserViewModel.SelectedFlat):
                Dispatcher.UIThread.Post(() => ProjectChunks(_vm.SelectedFlat, _flatRows));
                break;
            case nameof(TweakBrowserViewModel.SelectedQuery):
                Dispatcher.UIThread.Post(() => ProjectChunks(_vm.SelectedQuery, _queryRows));
                break;
            case nameof(TweakBrowserViewModel.SelectedGroupTag):
                Dispatcher.UIThread.Post(() =>
                {
                    var items = _vm.SelectedGroupTag is not null ? new[] { _vm.SelectedGroupTag } : Array.Empty<ChunkViewModel>();
                    ProjectChunks(items, _groupTagRows);
                });
                break;
        }
    }

    private void RebuildAllInspectors()
    {
        if (_vm is null)
        {
            return;
        }

        ProjectChunks(_vm.SelectedRecord, _recordRows);
        ProjectChunks(_vm.SelectedFlat, _flatRows);
        ProjectChunks(_vm.SelectedQuery, _queryRows);
        var tags = _vm.SelectedGroupTag is not null ? new[] { _vm.SelectedGroupTag } : Array.Empty<ChunkViewModel>();
        ProjectChunks(tags, _groupTagRows);
    }

    private void ConfigureInspectorTree(FlatVirtualTreeControl tree, ObservableCollection<FlatTreeRow> rows)
    {
        tree.Rows = rows;
        tree.RowTemplate = new FuncDataTemplate<FlatTreeRow>((row, _) => BuildChunkRow(row, tree, rows));
        tree.RowToggleRequested += (_, row) => ToggleChunkRow(row, rows);
    }

    private Control BuildChunkRow(FlatTreeRow? row, FlatVirtualTreeControl tree, ObservableCollection<FlatTreeRow> rows)
    {
        if (row?.Item is not ChunkViewModel cvm)
        {
            return new TextBlock();
        }

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,160,*"),
            Margin = new Thickness(0, 0, 4, 0),
        };

        var expander = new Button
        {
            Width = 16,
            Height = 18,
            Padding = new Thickness(0),
            Margin = row.IndentMargin,
            IsVisible = row.HasChildren,
            Content = new TextBlock
            {
                Text = row.IsExpanded ? "▾" : "▸",
                FontSize = 10,
                Foreground = Brush.Parse("#999999"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        expander.Classes.Add("wk-custom");
        expander.Click += (_, e) =>
        {
            ToggleChunkRow(row, rows);
            e.Handled = true;
        };

        var indentHost = new Panel();
        indentHost.Children.Add(expander);
        if (!row.HasChildren)
        {
            indentHost.Children.Add(new Border { Width = 16, Height = 18, Margin = row.IndentMargin });
        }

        Grid.SetColumn(indentHost, 0);
        grid.Children.Add(indentHost);

        var nameBlock = new TextBlock
        {
            Text = cvm.Name,
            FontSize = 12,
            Foreground = Brush.Parse("#EBEBEB"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(2, 0, 6, 0),
        };
        Grid.SetColumn(nameBlock, 1);
        grid.Children.Add(nameBlock);

        var valText = !string.IsNullOrEmpty(cvm.Descriptor)
            ? cvm.Descriptor
            : !string.IsNullOrEmpty(cvm.Value)
                ? cvm.Value
                : cvm.Type;
        var valBlock = new TextBlock
        {
            Text = valText,
            FontSize = 12,
            Foreground = Brush.Parse("#52F1FF"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTip.SetTip(valBlock, valText);
        Grid.SetColumn(valBlock, 2);
        grid.Children.Add(valBlock);

        return grid;
    }

    private void ToggleChunkRow(FlatTreeRow row, ObservableCollection<FlatTreeRow> rows)
    {
        if (row.Item is not ChunkViewModel cvm)
        {
            return;
        }

        cvm.IsExpanded = !cvm.IsExpanded;
        if (ReferenceEquals(rows, _recordRows) && _vm is not null)
        {
            ProjectChunks(_vm.SelectedRecord, _recordRows);
        }
        else if (ReferenceEquals(rows, _flatRows) && _vm is not null)
        {
            ProjectChunks(_vm.SelectedFlat, _flatRows);
        }
        else if (ReferenceEquals(rows, _queryRows) && _vm is not null)
        {
            ProjectChunks(_vm.SelectedQuery, _queryRows);
        }
        else if (ReferenceEquals(rows, _groupTagRows) && _vm is not null)
        {
            var tags = _vm.SelectedGroupTag is not null ? new[] { _vm.SelectedGroupTag } : Array.Empty<ChunkViewModel>();
            ProjectChunks(tags, _groupTagRows);
        }
    }

    private static void ProjectChunks(IEnumerable<ChunkViewModel> roots, ObservableCollection<FlatTreeRow> output)
    {
        output.Clear();
        foreach (var root in roots)
        {
            ProjectChunkRecursive(root, 0, output);
        }
    }

    private static void ProjectChunkRecursive(ChunkViewModel node, int depth, ObservableCollection<FlatTreeRow> output)
    {
        var hasChildren = node.Properties.Count > 0;
        var isExpanded = hasChildren && node.IsExpanded;
        output.Add(new FlatTreeRow(node, depth, hasChildren, isExpanded));

        if (isExpanded)
        {
            foreach (var child in node.Properties)
            {
                ProjectChunkRecursive(child, depth + 1, output);
            }
        }
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm is not null)
        {
            _vm.SearchText = SearchTextBox.Text ?? string.Empty;
        }
    }

    private void OnClearSearchClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.SearchText = string.Empty;
        }
    }

    private void OnCopyRecordNameClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.SelectedRecordEntry is { } entry)
        {
            Interactions.SetClipboardText(entry.DisplayName);
        }
    }
}
