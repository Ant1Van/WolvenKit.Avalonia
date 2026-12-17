using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WolvenKit.Desktop.Views.Templates;

namespace WolvenKit.Desktop.Views.GraphEditor;

public sealed class GraphActionPaletteItem
{
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string SearchText { get; init; } = string.Empty;
    public string Glyph { get; init; } = string.Empty;
    public string IconKind { get; init; } = string.Empty;
    public bool HasMaterialIcon => !string.IsNullOrEmpty(IconKind);
    public bool IsSearchOnly { get; init; }
    public string ParentTitle { get; init; } = string.Empty;
    public bool IsVariant { get; init; }
    public IReadOnlyList<GraphActionPaletteItem> Variants { get; init; } = [];
    public bool HasVariants => Variants.Count > 0;
    public Action? Execute { get; init; }
}

/// <summary>
/// 1:1 Avalonia port of upstream WolvenKit/Views/GraphEditor/GraphActionPalette.xaml(.cs).
/// Floating searchable node & graph action palette with optional template-variants side panel.
/// </summary>
public partial class GraphActionPalette : UserControl
{
    public const double MainPanelWidth = 380;
    public const double VariantPanelTotalWidth = 234;

    private IReadOnlyList<GraphActionPaletteItem> _allItems = [];
    private readonly List<(GraphActionPaletteItem Item, Button RowButton)> _visibleRows = [];
    private int _selectedIndex = -1;

    public event EventHandler? DismissRequested;
    public event EventHandler? ActionExecuted;

    public GraphActionPalette()
    {
        InitializeComponent();
        SearchBox.TextChanged += (_, _) => RebuildList();
        AddHandler(KeyDownEvent, OnPaletteKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    public void Open(string heading, IReadOnlyList<GraphActionPaletteItem> items)
    {
        HeadingText.Text = heading;
        _allItems = items;
        VariantPanel.IsVisible = false;
        SearchBox.Text = string.Empty;
        RebuildList();
        Dispatcher.UIThread.Post(() =>
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    public void RefreshItems(IReadOnlyList<GraphActionPaletteItem> items)
    {
        _allItems = items;
        RebuildList();
    }

    public void Close()
    {
        VariantPanel.IsVisible = false;
        _selectedIndex = -1;
    }

    private void RebuildList()
    {
        GraphActionPanel.Children.Clear();
        CategoriesPanel.Children.Clear();
        VariantPanel.IsVisible = false;
        _visibleRows.Clear();
        _selectedIndex = -1;

        var query = (SearchBox.Text ?? string.Empty).Trim();
        var hasQuery = query.Length > 0;

        bool Matches(GraphActionPaletteItem item)
        {
            if (!hasQuery)
                return !item.IsSearchOnly;
            return item.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.SearchText.Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        var graphItems = _allItems.Where(i => i.Category == "Graph" && Matches(i)).ToList();
        GraphSectionBorder.IsVisible = graphItems.Count > 0;
        foreach (var item in graphItems)
        {
            var row = BuildRowButton(item);
            GraphActionPanel.Children.Add(row);
            _visibleRows.Add((item, row));
        }

        var otherItems = _allItems.Where(i => i.Category != "Graph" && Matches(i)).ToList();
        foreach (var group in otherItems.GroupBy(i => i.Category))
        {
            CategoriesPanel.Children.Add(new TextBlock
            {
                Text = group.Key,
                Margin = new Thickness(8, 8, 8, 4),
                Foreground = Brush.Parse("#808080"),
                FontSize = 12,
                FontWeight = FontWeight.SemiBold
            });

            foreach (var item in group)
            {
                var row = BuildRowButton(item);
                CategoriesPanel.Children.Add(row);
                _visibleRows.Add((item, row));
            }
        }

        if (_visibleRows.Count > 0)
            SetSelectedIndex(0);
    }

    private Button BuildRowButton(GraphActionPaletteItem item)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("34,*,28") };

        if (item.HasMaterialIcon)
        {
            var icon = new IconBox
            {
                IconPack = IconPackType.Material,
                Kind = item.IconKind,
                Size = 22,
                Foreground = Brush.Parse("#FFEA0A"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(icon, 0);
            grid.Children.Add(icon);
        }
        else
        {
            var glyph = new TextBlock
            {
                Text = item.Glyph,
                FontSize = 22,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(glyph, 0);
            grid.Children.Add(glyph);
        }

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(new TextBlock
        {
            Text = item.Title,
            FontSize = 12,
            Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (!string.IsNullOrEmpty(item.Subtitle))
        {
            textStack.Children.Add(new TextBlock
            {
                Text = item.Subtitle,
                FontSize = 10,
                Foreground = Brush.Parse("#909090"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }
        Grid.SetColumn(textStack, 1);
        grid.Children.Add(textStack);

        if (item.HasVariants)
        {
            var varBtn = new Button
            {
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Content = new IconBox
                {
                    IconPack = IconPackType.Material,
                    Kind = "ChevronRight",
                    Size = 14,
                    Foreground = Brush.Parse("#909090")
                }
            };
            ToolTip.SetTip(varBtn, "Choose template");
            varBtn.PointerEntered += (_, _) => ShowVariants(item);
            varBtn.Click += (_, e) =>
            {
                ShowVariants(item);
                e.Handled = true;
            };
            Grid.SetColumn(varBtn, 2);
            grid.Children.Add(varBtn);
        }

        var btn = new Button
        {
            Content = grid
        };
        btn.Classes.Add("palette-row-btn");
        btn.PointerEntered += (_, _) =>
        {
            var idx = _visibleRows.FindIndex(r => ReferenceEquals(r.RowButton, btn));
            if (idx >= 0) SetSelectedIndex(idx);
            if (!item.HasVariants)
                VariantPanel.IsVisible = false;
        };
        btn.Click += (_, _) => ExecuteItem(item);
        return btn;
    }

    private void ShowVariants(GraphActionPaletteItem parentItem)
    {
        if (!parentItem.HasVariants)
        {
            VariantPanel.IsVisible = false;
            return;
        }

        VariantHeadingText.Text = parentItem.Title;
        VariantItemsPanel.Children.Clear();
        foreach (var variant in parentItem.Variants)
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = variant.Title,
                FontSize = 12,
                Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            stack.Children.Add(new TextBlock
            {
                Text = variant.Subtitle,
                FontSize = 10,
                Foreground = Brush.Parse("#909090"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var btn = new Button { Content = stack };
            btn.Classes.Add("palette-row-btn");
            btn.Click += (_, _) => ExecuteItem(variant);
            VariantItemsPanel.Children.Add(btn);
        }

        VariantPanel.IsVisible = true;
    }

    private void SetSelectedIndex(int idx)
    {
        if (_selectedIndex >= 0 && _selectedIndex < _visibleRows.Count)
            _visibleRows[_selectedIndex].RowButton.Classes.Remove("selected");

        _selectedIndex = idx;
        if (_selectedIndex >= 0 && _selectedIndex < _visibleRows.Count)
        {
            _visibleRows[_selectedIndex].RowButton.Classes.Add("selected");
            _visibleRows[_selectedIndex].RowButton.BringIntoView();
        }
    }

    private void ExecuteItem(GraphActionPaletteItem item)
    {
        VariantPanel.IsVisible = false;
        item.Execute?.Invoke();
        ActionExecuted?.Invoke(this, EventArgs.Empty);
    }

    private void OnPaletteKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DismissRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Down && _visibleRows.Count > 0)
        {
            SetSelectedIndex((_selectedIndex + 1) % _visibleRows.Count);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && _visibleRows.Count > 0)
        {
            SetSelectedIndex(_selectedIndex <= 0 ? _visibleRows.Count - 1 : _selectedIndex - 1);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _selectedIndex >= 0 && _selectedIndex < _visibleRows.Count)
        {
            ExecuteItem(_visibleRows[_selectedIndex].Item);
            e.Handled = true;
        }
    }
}
