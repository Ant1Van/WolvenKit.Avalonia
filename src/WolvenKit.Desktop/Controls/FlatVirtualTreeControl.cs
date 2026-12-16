using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WolvenKit.Desktop.Controls;

/// <summary>
/// A flat-projected row for <see cref="FlatVirtualTreeControl"/> providing O(1) UI virtualization
/// without commercial TreeDataGrid dependencies.
/// </summary>
public partial class FlatTreeRow : ObservableObject
{
    public FlatTreeRow(object item, int depth, bool hasChildren, bool isExpanded)
    {
        Item = item;
        Depth = depth;
        _hasChildren = hasChildren;
        _isExpanded = isExpanded;
    }

    public object Item { get; }

    public int Depth { get; }

    [ObservableProperty] private bool _hasChildren;

    [ObservableProperty] private bool _isExpanded;

    public Thickness IndentMargin => new(Depth * 16.0, 0, 0, 0);
}

/// <summary>
/// Virtualized hierarchical list backed by a flat <see cref="ListBox"/> (<see cref="VirtualizingStackPanel"/>).
/// Supports multi-selection, keyboard Left/Right expand/collapse, and macOS/Windows/Linux
/// <see cref="Control.ContextRequested"/> selection preservation.
/// </summary>
public class FlatVirtualTreeControl : ContentControl
{
    public static readonly StyledProperty<ObservableCollection<FlatTreeRow>> RowsProperty =
        AvaloniaProperty.Register<FlatVirtualTreeControl, ObservableCollection<FlatTreeRow>>(
            nameof(Rows),
            defaultValue: []);

    public static readonly StyledProperty<IDataTemplate?> RowTemplateProperty =
        AvaloniaProperty.Register<FlatVirtualTreeControl, IDataTemplate?>(nameof(RowTemplate));

    public static readonly StyledProperty<SelectionMode> SelectionModeProperty =
        AvaloniaProperty.Register<FlatVirtualTreeControl, SelectionMode>(
            nameof(SelectionMode),
            SelectionMode.Multiple | SelectionMode.Toggle);

    public static readonly StyledProperty<FlatTreeRow?> SelectedRowProperty =
        AvaloniaProperty.Register<FlatVirtualTreeControl, FlatTreeRow?>(
            nameof(SelectedRow),
            defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    private readonly ListBox _listBox;

    static FlatVirtualTreeControl()
    {
        RowsProperty.Changed.AddClassHandler<FlatVirtualTreeControl>((x, e) =>
            x._listBox.ItemsSource = e.NewValue as ObservableCollection<FlatTreeRow>);
        RowTemplateProperty.Changed.AddClassHandler<FlatVirtualTreeControl>((x, e) =>
            x._listBox.ItemTemplate = e.NewValue as IDataTemplate);
        SelectionModeProperty.Changed.AddClassHandler<FlatVirtualTreeControl>((x, e) =>
            x._listBox.SelectionMode = (SelectionMode)(e.NewValue ?? SelectionMode.Single));
        SelectedRowProperty.Changed.AddClassHandler<FlatVirtualTreeControl>((x, e) =>
        {
            if (!ReferenceEquals(x._listBox.SelectedItem, e.NewValue))
            {
                x._listBox.SelectedItem = e.NewValue;
            }
        });
    }

    public FlatVirtualTreeControl()
    {
        _listBox = new ListBox
        {
            SelectionMode = SelectionMode.Multiple,
            ItemsSource = Rows,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        _listBox.Classes.Add("wk-tree");

        _listBox.SelectionChanged += OnListSelectionChanged;
        _listBox.DoubleTapped += OnListDoubleTapped;
        _listBox.KeyDown += OnListKeyDown;
        _listBox.AddHandler(PointerPressedEvent, OnListPointerPressed, RoutingStrategies.Tunnel);

        Content = _listBox;
    }

    public ObservableCollection<FlatTreeRow> Rows
    {
        get => GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    public IDataTemplate? RowTemplate
    {
        get => GetValue(RowTemplateProperty);
        set => SetValue(RowTemplateProperty, value);
    }

    public SelectionMode SelectionMode
    {
        get => GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    public FlatTreeRow? SelectedRow
    {
        get => GetValue(SelectedRowProperty);
        set => SetValue(SelectedRowProperty, value);
    }

    public IReadOnlyList<FlatTreeRow> SelectedRows =>
        _listBox.SelectedItems?.OfType<FlatTreeRow>().ToList() ?? [];

    public ListBox InnerListBox => _listBox;

    public event EventHandler<FlatTreeRow>? RowToggleRequested;
    public event EventHandler<FlatTreeRow>? RowActivated;
    public event EventHandler<IReadOnlyList<FlatTreeRow>>? RowsSelectionChanged;

    public void ScrollIntoView(FlatTreeRow row) => _listBox.ScrollIntoView(row);

    private void OnListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        SelectedRow = _listBox.SelectedItem as FlatTreeRow;
        RowsSelectionChanged?.Invoke(this, SelectedRows);
    }

    private void OnListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (FindRowFromSource(e.Source) is not { } row)
        {
            return;
        }

        if (row.HasChildren)
        {
            RowToggleRequested?.Invoke(this, row);
        }
        else
        {
            RowActivated?.Invoke(this, row);
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (SelectedRow is not { } row)
        {
            return;
        }

        if (e.Key == Key.Right && row.HasChildren && !row.IsExpanded)
        {
            RowToggleRequested?.Invoke(this, row);
            e.Handled = true;
        }
        else if (e.Key == Key.Left && row.HasChildren && row.IsExpanded)
        {
            RowToggleRequested?.Invoke(this, row);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            RowActivated?.Invoke(this, row);
            e.Handled = true;
        }
    }

    private void OnListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Preserve multi-selection when opening a context menu (right-click or macOS Ctrl+click),
        // but select the hovered row if it isn't already part of the selection.
        var point = e.GetCurrentPoint(_listBox);
        var isContextTrigger = point.Properties.IsRightButtonPressed ||
            (OperatingSystem.IsMacOS() && point.Properties.IsLeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Control));

        if (!isContextTrigger)
        {
            return;
        }

        if (FindRowFromSource(e.Source) is { } row &&
            (_listBox.SelectedItems is null || !_listBox.SelectedItems.Contains(row)))
        {
            _listBox.SelectedItem = row;
        }
    }

    private static FlatTreeRow? FindRowFromSource(object? source)
    {
        if (source is not Visual visual)
        {
            return null;
        }

        var container = visual.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        return container?.DataContext as FlatTreeRow;
    }
}
