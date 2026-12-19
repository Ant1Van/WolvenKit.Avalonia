using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Splat;
using WolvenKit.App.Helpers;
using WolvenKit.App.Interaction;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.Core.Services;
using WolvenKit.Desktop.Controls;
using WolvenKit.Desktop.Views.Templates;
using WolvenKit.RED4.Types;

namespace WolvenKit.Desktop.Views.Tools;

public partial class RedTreeView : UserControl
{
    public static readonly StyledProperty<IEnumerable<ChunkViewModel>?> ItemsSourceProperty =
        AvaloniaProperty.Register<RedTreeView, IEnumerable<ChunkViewModel>?>(nameof(ItemsSource));

    public static readonly StyledProperty<ChunkViewModel?> SelectedItemProperty =
        AvaloniaProperty.Register<RedTreeView, ChunkViewModel?>(
            nameof(SelectedItem),
            defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<ObservableCollection<object>?> SelectedItemsProperty =
        AvaloniaProperty.Register<RedTreeView, ObservableCollection<object>?>(
            nameof(SelectedItems),
            defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    private static readonly IBrush BrushDefault = Brush.Parse("#EBEBEB");
    private static readonly IBrush BrushGrey1 = Brush.Parse("#ABABAB");
    private static readonly IBrush BrushGreyDark = Brush.Parse("#969696");
    private static readonly IBrush BrushTan = Brush.Parse("#D0A467");
    private static readonly IBrush BrushTan50 = Brush.Parse("#7FD0A467");
    private static readonly IBrush BrushCyan = Brush.Parse("#52F1FF");
    private static readonly IBrush BrushYellow = Brush.Parse("#FFEA0A");
    private static readonly IBrush BrushRed = Brush.Parse("#DF2935");

    private readonly ObservableCollection<FlatTreeRow> _rows = [];
    private readonly Dictionary<ChunkViewModel, FlatTreeRow> _rowLookup = [];
    private readonly HashSet<ChunkViewModel> _observedChunks = [];
    private readonly IModifierViewStateService? _modifierStateService;
    private readonly ILoggerService? _loggerService;
    private readonly ISettingsManager? _settingsManager;

    private bool _syncingSelection;
    private bool _rebuildQueued;
    private List<ChunkViewModel> _rootChunks = [];

    // Drag & Drop state
    private static readonly DataFormat<string> RedTreeNodesFormat =
        DataFormat.CreateStringApplicationFormat("wolvenkit.redtree.chunks");
    private const double DragStartThreshold = 6.0;

    private Avalonia.Point _dragStartPoint;
    private PointerPressedEventArgs? _dragStartEventArgs;
    private ChunkViewModel? _dragCandidateChunk;
    private bool _isDragging;
    private IReadOnlyList<ChunkViewModel>? _activeDraggedChunks;
    private ListBoxItem? _dropIndicatorItem;
    private IBrush? _dropIndicatorSavedBorderBrush;
    private Thickness _dropIndicatorSavedBorderThickness;

    static RedTreeView()
    {
        ItemsSourceProperty.Changed.AddClassHandler<RedTreeView>((x, e) =>
            x.OnItemsSourceChanged(e.NewValue as IEnumerable<ChunkViewModel>));
        SelectedItemProperty.Changed.AddClassHandler<RedTreeView>((x, e) =>
            x.OnSelectedItemChanged(e.OldValue as ChunkViewModel, e.NewValue as ChunkViewModel));
    }

    public RedTreeView()
    {
        InitializeComponent();

        _modifierStateService = Locator.Current.GetService<IModifierViewStateService>();
        _loggerService = Locator.Current.GetService<ILoggerService>();
        _settingsManager = Locator.Current.GetService<ISettingsManager>();

        VirtualTree.Rows = _rows;
        VirtualTree.RowTemplate = new FuncDataTemplate<FlatTreeRow>(BuildRowVisual, supportsRecycling: false);
        VirtualTree.RowToggleRequested += OnRowToggleRequested;
        VirtualTree.RowActivated += OnRowActivated;
        VirtualTree.RowsSelectionChanged += OnRowsSelectionChanged;
        VirtualTree.InnerListBox.ContextRequested += OnTreeContextRequested;

        ConfigureDragAndDrop();

        AddHandler(KeyDownEvent, OnTreeKeyDown, RoutingStrategies.Tunnel);
        AttachedToVisualTree += OnAttached;
        DetachedFromVisualTree += OnDetached;
    }

    public IEnumerable<ChunkViewModel>? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public ChunkViewModel? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public ObservableCollection<object>? SelectedItems
    {
        get => GetValue(SelectedItemsProperty);
        set => SetValue(SelectedItemsProperty, value);
    }

    public event EventHandler<ChunkViewModel>? CurveEditorRequested;

    private void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        RDTDataViewModel.OnSearchStringChanged += OnSearchResultsChanged;
        if (_settingsManager is not null && _rootChunks.Count > 0)
        {
            _rootChunks[0].SetEditorLevel(_settingsManager.DefaultEditorDifficultyLevel);
        }

        RebuildRows();
    }

    private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        RDTDataViewModel.OnSearchStringChanged -= OnSearchResultsChanged;
        ClearChunkSubscriptions();
    }

    private void OnSearchResultsChanged(object? sender, List<ChunkViewModel> filtered)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(QueueRebuild);
    }

    private void OnItemsSourceChanged(IEnumerable<ChunkViewModel>? items)
    {
        ClearChunkSubscriptions();
        _rootChunks = items?.ToList() ?? [];

        // Auto-expand root node like upstream SfTreeView AutoExpandMode="RootNodes"
        if (_rootChunks.Count > 0 && !_rootChunks[0].IsExpanded)
        {
            _rootChunks[0].CalculateProperties();
            _rootChunks[0].IsExpanded = true;
        }

        RebuildRows();
    }

    private void OnSelectedItemChanged(ChunkViewModel? oldCvm, ChunkViewModel? newCvm)
    {
        if (oldCvm is not null)
        {
            oldCvm.IsSelected = false;
        }

        if (newCvm is not null)
        {
            newCvm.IsSelected = true;
        }

        if (_syncingSelection)
        {
            return;
        }

        if (newCvm is null)
        {
            VirtualTree.SelectedRow = null;
            return;
        }

        // Expand ancestors if needed so the target row is visible
        var expandedAny = false;
        var parent = newCvm.Parent;
        while (parent is not null)
        {
            if (!parent.IsExpanded)
            {
                parent.CalculateProperties();
                parent.IsExpanded = true;
                expandedAny = true;
            }

            parent = parent.Parent;
        }

        if (expandedAny || !_rowLookup.ContainsKey(newCvm))
        {
            RebuildRows();
        }

        if (_rowLookup.TryGetValue(newCvm, out var row))
        {
            _syncingSelection = true;
            try
            {
                VirtualTree.SelectedRow = row;
                VirtualTree.ScrollIntoView(row);
            }
            finally
            {
                _syncingSelection = false;
            }
        }
    }

    private void ClearChunkSubscriptions()
    {
        foreach (var chunk in _observedChunks)
        {
            chunk.PropertyChanged -= OnObservedChunkPropertyChanged;
            chunk.TVProperties.CollectionChanged -= OnObservedChunkChildrenChanged;
        }

        _observedChunks.Clear();
    }

    private void ObserveChunk(ChunkViewModel chunk)
    {
        if (_observedChunks.Add(chunk))
        {
            chunk.PropertyChanged += OnObservedChunkPropertyChanged;
            chunk.TVProperties.CollectionChanged += OnObservedChunkChildrenChanged;
        }
    }

    private void OnObservedChunkPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChunkViewModel.IsExpanded)
            or nameof(ChunkViewModel.IsHiddenBySearch)
            or nameof(ChunkViewModel.IsHiddenByEditorDifficultyLevel)
            or nameof(ChunkViewModel.PropertyCount)
            or nameof(ChunkViewModel.Value)
            or nameof(ChunkViewModel.Descriptor)
            or nameof(ChunkViewModel.DisplayName))
        {
            QueueRebuild();
        }
    }

    private void OnObservedChunkChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        QueueRebuild();
    }

    private void QueueRebuild()
    {
        if (_rebuildQueued)
        {
            return;
        }

        _rebuildQueued = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _rebuildQueued = false;
            RebuildRows();
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    public void RebuildRows()
    {
        var previousSelected = SelectedItem;
        var newRows = new List<FlatTreeRow>();
        _rowLookup.Clear();

        foreach (var root in _rootChunks)
        {
            AppendChunkRows(root, 0, newRows);
        }

        _syncingSelection = true;
        try
        {
            _rows.Clear();
            foreach (var row in newRows)
            {
                _rows.Add(row);
            }

            if (previousSelected is not null && _rowLookup.TryGetValue(previousSelected, out var match))
            {
                VirtualTree.SelectedRow = match;
            }
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void AppendChunkRows(ChunkViewModel chunk, int depth, List<FlatTreeRow> target)
    {
        if (chunk.IsHiddenByEditorDifficultyLevel || chunk.IsHiddenBySearch)
        {
            return;
        }

        ObserveChunk(chunk);

        var hasChildren = chunk.PropertyCount > 0 || chunk.TVProperties.Count > 0;
        var row = new FlatTreeRow(chunk, depth, hasChildren, chunk.IsExpanded);
        target.Add(row);
        _rowLookup[chunk] = row;

        if (!chunk.IsExpanded || !hasChildren)
        {
            return;
        }

        if (chunk.TVProperties.Count == 0 && chunk.PropertyCount > 0)
        {
            chunk.CalculateProperties();
        }

        foreach (var child in chunk.TVProperties)
        {
            AppendChunkRows(child, depth + 1, target);
        }
    }

    private void OnRowToggleRequested(object? sender, FlatTreeRow row)
    {
        if (row.Item is not ChunkViewModel chunk)
        {
            return;
        }

        ToggleChunkExpansion(chunk);
    }

    private void ToggleChunkExpansion(ChunkViewModel chunk)
    {
        var nextExpanded = !chunk.IsExpanded;
        if (nextExpanded)
        {
            chunk.CalculateProperties();
        }

        chunk.IsExpanded = nextExpanded;

        var isShift = _modifierStateService?.IsShiftKeyPressed ?? false;
        var isCtrl = _modifierStateService?.IsCtrlKeyPressed ?? false;

        if (isShift)
        {
            chunk.SetChildExpansionStates(nextExpanded);
        }
        else if (isCtrl)
        {
            foreach (var child in chunk.TVProperties)
            {
                if (nextExpanded)
                {
                    child.CalculateProperties();
                }

                child.IsExpanded = nextExpanded;
            }
        }

        RebuildRows();
    }

    private void OnRowActivated(object? sender, FlatTreeRow row)
    {
        if (row.Item is not ChunkViewModel chunk)
        {
            return;
        }

        if (chunk.IsCurve)
        {
            CurveEditorRequested?.Invoke(this, chunk);
        }
        else if (chunk.OpenRefCommand.CanExecute(null))
        {
            chunk.OpenRefCommand.Execute(null);
        }
    }

    private void OnRowsSelectionChanged(object? sender, IReadOnlyList<FlatTreeRow> rows)
    {
        if (_syncingSelection)
        {
            return;
        }

        _syncingSelection = true;
        try
        {
            var chunks = rows.Select(r => r.Item).OfType<ChunkViewModel>().ToList();

            if (SelectedItems is not null)
            {
                SelectedItems.Clear();
                foreach (var c in chunks)
                {
                    SelectedItems.Add(c);
                }
            }

            SelectedItem = VirtualTree.SelectedRow?.Item as ChunkViewModel ?? chunks.FirstOrDefault();
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private Control BuildRowVisual(FlatTreeRow? row, INameScope _)
    {
        if (row?.Item is not ChunkViewModel chunk)
        {
            return new TextBlock { Text = row?.Item?.ToString() ?? string.Empty };
        }

        var grid = new Grid
        {
            Margin = new Thickness(row.Depth * 14.0, 0, 4, 0),
            ColumnDefinitions = new ColumnDefinitions("18,Auto,20,*,Auto"),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
        };
        ToolTip.SetTip(grid, $"{chunk.XPath}\n{chunk.Type}");

        // Col 0: Chevron expander
        if (row.HasChildren)
        {
            var chevronBtn = new Button
            {
                Padding = new Thickness(0),
                Width = 16,
                Height = 16,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Content = new IconBox
                {
                    IconPack = IconPackType.Codicons,
                    Kind = row.IsExpanded ? "ChevronDown" : "ChevronRight",
                    Size = 12,
                    Foreground = BrushGrey1,
                },
            };
            chevronBtn.Click += (_, e) =>
            {
                ToggleChunkExpansion(chunk);
                e.Handled = true;
            };
            Grid.SetColumn(chevronBtn, 0);
            grid.Children.Add(chevronBtn);
        }

        // Col 1: Property Name (upstream level-based alignment widths)
        var nameWidth = chunk.IsInArray
            ? Math.Max(42, chunk.ArrayIndexWidth)
            : Math.Max(92, 200 - (row.Depth * 16));

        var keyBrush = ResolveKeyBrush(chunk);
        var keyFontStyle = (chunk.IsDefault || chunk.IsReadOnly) ? FontStyle.Italic : FontStyle.Normal;

        var nameText = new TextBlock
        {
            Text = chunk.DisplayName ?? chunk.Name,
            Width = nameWidth,
            Foreground = keyBrush,
            FontStyle = keyFontStyle,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(2, 0, 6, 0),
        };
        Grid.SetColumn(nameText, 1);
        grid.Children.Add(nameText);

        // Col 2: Codicons Extension type icon
        var typeIcon = new IconBox
        {
            IconPack = IconPackType.Codicons,
            Kind = chunk.Extension,
            Size = 12,
            Foreground = chunk.IsDefault ? BrushGreyDark : BrushGrey1,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Grid.SetColumn(typeIcon, 2);
        grid.Children.Add(typeIcon);

        // Col 3: Type / ResolvedType + Descriptor + Value
        var valueStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 4, 0),
        };

        var showType = string.IsNullOrEmpty(chunk.Value) || chunk.IsValueExtrapolated;
        if (showType && !string.IsNullOrEmpty(chunk.Type))
        {
            valueStack.Children.Add(new TextBlock
            {
                Text = chunk.Type,
                Foreground = chunk.IsDefault ? BrushGreyDark : BrushTan,
                FontStyle = chunk.IsDefault ? FontStyle.Italic : FontStyle.Normal,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            });

            if (chunk.TypesDiffer && !string.IsNullOrEmpty(chunk.ResolvedType))
            {
                valueStack.Children.Add(new IconBox
                {
                    IconPack = IconPackType.Codicons,
                    Kind = "ArrowRight",
                    Size = 10,
                    Foreground = BrushGrey1,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                valueStack.Children.Add(new TextBlock
                {
                    Text = chunk.ResolvedType,
                    Foreground = BrushTan,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
        }

        if (!string.IsNullOrEmpty(chunk.Descriptor))
        {
            valueStack.Children.Add(new TextBlock
            {
                Text = chunk.Descriptor,
                Foreground = keyBrush,
                FontStyle = keyFontStyle,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        if (!string.IsNullOrEmpty(chunk.Value))
        {
            valueStack.Children.Add(new TextBlock
            {
                Text = chunk.Value,
                Foreground = ResolveValueBrush(chunk),
                FontStyle = (chunk.IsDefault || chunk.IsReadOnly) ? FontStyle.Italic : FontStyle.Normal,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        Grid.SetColumn(valueStack, 3);
        grid.Children.Add(valueStack);

        // Col 4: Inline quick buttons (IRedRef Open/Add to Mod, Curve editor)
        var actionsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (chunk.ResolvedData is IRedRef || chunk.DisplayAsResourcePath)
        {
            if (chunk.OpenRefCommand.CanExecute(null))
            {
                var openBtn = new Button
                {
                    Command = chunk.OpenRefCommand,
                    Content = new IconBox { IconPack = IconPackType.Material, Kind = "TabPlus", Size = 14, Foreground = BrushCyan },
                };
                openBtn.Classes.Add("tree-inline-btn");
                ToolTip.SetTip(openBtn, "Open in new tab");
                actionsPanel.Children.Add(openBtn);
            }

            if (chunk.AddRefCommand.CanExecute(null))
            {
                var addBtn = new Button
                {
                    Command = chunk.AddRefCommand,
                    Content = new IconBox { IconPack = IconPackType.Vaadin, Kind = "ArrowCircleLeft", Size = 14, Foreground = BrushYellow },
                };
                addBtn.Classes.Add("tree-inline-btn");
                ToolTip.SetTip(addBtn, "Add File to Mod");
                actionsPanel.Children.Add(addBtn);
            }
        }
        else if (chunk.IsCurve)
        {
            var curveBtn = new Button
            {
                Content = new IconBox { IconPack = IconPackType.Material, Kind = "ChartBellCurve", Size = 14, Foreground = BrushCyan },
            };
            curveBtn.Classes.Add("tree-inline-btn");
            ToolTip.SetTip(curveBtn, "Open Curve Editor");
            curveBtn.Click += (_, e) =>
            {
                CurveEditorRequested?.Invoke(this, chunk);
                e.Handled = true;
            };
            actionsPanel.Children.Add(curveBtn);
        }

        Grid.SetColumn(actionsPanel, 4);
        grid.Children.Add(actionsPanel);

        return grid;
    }

    private static IBrush ResolveKeyBrush(ChunkViewModel chunk)
    {
        if (chunk.IsReadOnly)
        {
            return BrushTan50;
        }

        if (chunk.IsDisplayAsReadOnly || string.Equals(chunk.Value, "null", StringComparison.Ordinal))
        {
            return BrushGrey1;
        }

        if (chunk.IsDefault || chunk.DisplayAsArrayItem || chunk.ShouldMuteDescriptor)
        {
            return BrushGreyDark;
        }

        return BrushDefault;
    }

    private static IBrush ResolveValueBrush(ChunkViewModel chunk)
    {
        if (chunk.IsReadOnly)
        {
            return BrushTan50;
        }

        if (chunk.IsDisplayAsReadOnly || string.Equals(chunk.Value, "null", StringComparison.Ordinal))
        {
            return BrushGrey1;
        }

        if (chunk.IsDefault || chunk.IsValueExtrapolated)
        {
            return BrushGreyDark;
        }

        return BrushDefault;
    }

    private List<ChunkViewModel> GetSelectedChunks()
    {
        var list = VirtualTree.SelectedRows.Select(r => r.Item).OfType<ChunkViewModel>().ToList();
        if (list.Count == 0 && SelectedItem is not null)
        {
            list.Add(SelectedItem);
        }

        return list;
    }

    private void OnTreeContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        var selected = GetSelectedChunks();
        var primary = SelectedItem ?? selected.FirstOrDefault();
        if (primary is null)
        {
            return;
        }

        _modifierStateService?.RefreshModifierStates();
        var isShift = _modifierStateService?.IsShiftKeyPressed ?? false;
        var isCtrl = _modifierStateService?.IsCtrlKeyPressed ?? false;

        var menu = BuildChunkContextMenu(primary, selected, isShift, isCtrl);
        if (menu.Items.Count == 0)
        {
            return;
        }

        VirtualTree.InnerListBox.ContextMenu = menu;
        menu.Open(VirtualTree.InnerListBox);
        e.Handled = true;
    }

    private ContextMenu BuildChunkContextMenu(
        ChunkViewModel cvm,
        List<ChunkViewModel> selection,
        bool isShift,
        bool isCtrl)
    {
        var menu = new ContextMenu();
        var isArrayItem = selection.Count > 0 && selection.All(s => s.IsInArray && s.Parent is not null);
        var isArray = cvm.IsArray;
        var hasCopied = RedDocumentTabViewModel.CopiedChunk is not null || RedDocumentTabViewModel.GetCopiedChunks(true).Count > 0;

        // TweakXL submenu
        if (cvm.ShouldShowTweakXLMenu)
        {
            var txlMenu = new MenuItem
            {
                Header = "TweakXL",
                Icon = new IconBox { IconPack = IconPackType.Material, Kind = "DatabaseExportOutline", Size = 14, Foreground = Brushes.White },
            };
            txlMenu.Items.Add(MakeItem("Override Value", cvm.CreateTXLOverrideCommand));
            txlMenu.Items.Add(isShift
                ? MakeItem("Copy Name to Clipboard", cvm.CopyTXLOverrideNameCommand, "ContentCopy")
                : MakeItem("Copy to Clipboard", cvm.CopyTXLOverrideCommand, "ContentCopy"));
            menu.Items.Add(txlMenu);
        }

        // Buffer & Chunk actions
        AddIfEnabled(menu, "Create Item In Buffer", cvm.AddItemToCompiledDataCommand, "PlusBoxOutline");
        AddIfEnabled(menu, "Add Item to Array", cvm.AddItemToArrayCommand, "PlusCircle", BrushYellow);
        AddIfEnabled(menu, "Add Handle", cvm.AddHandleCommand, "PlusCircle", BrushYellow);
        AddIfEnabled(menu, "Create Dynamic Property", cvm.CreateDynamicPropertyCommand, "PlusCircle", BrushYellow);
        AddIfEnabled(menu, "Save Buffer To Disk", cvm.SaveBufferToDiskCommand, "Save", BrushCyan, IconPackType.Codicons);
        AddIfEnabled(menu, "Load Buffer From Disk", cvm.LoadBufferFromDiskCommand, "FolderOpen");
        AddIfEnabled(menu, "Open in New Tab", cvm.OpenChunkCommand, "TabPlus", BrushCyan);

        if (cvm.IsCurve)
        {
            var openCurve = new MenuItem
            {
                Header = "Open Curve Editor",
                Icon = new IconBox { IconPack = IconPackType.Material, Kind = "ChartBellCurve", Size = 14, Foreground = BrushCyan },
            };
            openCurve.Click += (_, _) => CurveEditorRequested?.Invoke(this, cvm);
            menu.Items.Add(openCurve);
        }

        menu.Items.Add(new Separator());

        // Duplicate & Utility
        if (isArrayItem)
        {
            var dupHeader = cvm.DuplicatesAsNew
                ? "Duplicate as new Item(s)"
                : isShift
                    ? "Duplicate in Array/Buffer (preserve index)"
                    : "Duplicate in Array/Buffer";
            var dupItem = new MenuItem
            {
                Header = dupHeader,
                Icon = new IconBox { IconPack = IconPackType.Material, Kind = "ContentDuplicate", Size = 14, Foreground = Brushes.White },
            };
            dupItem.Click += (_, _) => DuplicateSelectedChunks(selection, preserveIndex: isShift);
            menu.Items.Add(dupItem);
        }

        if (cvm.ShouldShowDynamicClassOperations)
        {
            AddIfEnabled(menu, "Rename Class", cvm.RenameDynamicClassCommand, "Pencil");
        }

        if (cvm.ShouldShowDynamicPropertyOperations)
        {
            AddIfEnabled(menu, "Rename Property", cvm.RenamePropertyCommand, "Pencil");
        }

        if (isArray)
        {
            AddIfEnabled(menu, "Jump to array index...", cvm.JumpToArrayIndexCommand, "SelectColor");
        }

        var srItem = new MenuItem
        {
            Header = "Search and Replace in Selection",
            Icon = new IconBox { IconPack = IconPackType.Material, Kind = "FindReplace", Size = 14, Foreground = Brushes.White },
        };
        srItem.Click += (_, _) => OpenSearchAndReplace();
        menu.Items.Add(srItem);

        // Material & Mesh operations
        if (cvm.IsMaterial || cvm.IsMaterialArray || cvm.ScrollToMaterialCommand.CanExecute(null))
        {
            menu.Items.Add(new Separator());
            if (cvm.IsMaterial)
            {
                AddIfEnabled(menu, "Rename Material", cvm.RenameMaterialCommand, "Pencil");
                AddIfEnabled(menu, "Move to index", cvm.ChangeMaterialIndexCommand, "_123");
            }

            if (cvm.IsMaterialArray)
            {
                AddIfEnabled(menu, "Add material and definition", cvm.AddMaterialAndDefinitionCommand, "Plus");
            }

            AddIfEnabled(menu, "Toggle 'EnableMask'", cvm.ToggleEnableMaskedCommand, "ToggleSwitchOutline");
            AddIfEnabled(menu, "Toggle 'IsExternal'", cvm.ToggleMaterialDefinitionIsExternalCommand, "ToggleSwitchOutline");
            AddIfEnabled(menu, "Scroll to material", cvm.ScrollToMaterialCommand, "EyeOutline");
            AddIfEnabled(menu, "Recalculate child index properties", cvm.ReindexChildDataIndexPropertiesCommand, "Calculator");
        }

        // CRUIDs
        AddIfEnabled(menu, "Generate new CRUID", cvm.GenerateCRUIDCommand, "Dice3Outline");
        if (isCtrl)
        {
            AddIfEnabled(menu, "Generate CRUIDs for all children", cvm.GenerateChildCruidsCommand, "Dice3Outline");
        }

        menu.Items.Add(new Separator());

        // Copy / Paste
        if (cvm.HasValue)
        {
            var copyValItem = new MenuItem
            {
                Header = "Copy Value to Clipboard",
                Icon = new IconBox { IconPack = IconPackType.Material, Kind = "ContentCopy", Size = 14, Foreground = Brushes.White },
            };
            copyValItem.Click += async (_, _) => await CopyValueToClipboardAsync(cvm);
            menu.Items.Add(copyValItem);
        }

        if (isArrayItem)
        {
            var copySelItem = new MenuItem
            {
                Header = selection.Count > 1 ? "Copy Selection from Array/Buffer" : "Copy From Array/Buffer",
                Icon = new IconBox { IconPack = IconPackType.Material, Kind = "ContentCopy", Size = 14, Foreground = Brushes.White },
            };
            copySelItem.Click += (_, _) => CopyChunksToInternalClipboard(selection);
            menu.Items.Add(copySelItem);
        }

        AddIfEnabled(menu, "Copy Handle", cvm.CopyHandleCommand, "ContentCopy");

        if (isArray)
        {
            if (isShift)
            {
                var copyNames = new MenuItem
                {
                    Header = isCtrl ? "Copy item names (as quoted list)" : "Copy item names",
                    Icon = new IconBox { IconPack = IconPackType.Material, Kind = "ContentCopy", Size = 14, Foreground = Brushes.White },
                };
                copyNames.Click += async (_, _) => await CopyChildNamesAsync(cvm, quoted: isCtrl);
                menu.Items.Add(copyNames);
            }
            else
            {
                AddIfEnabled(menu, "Copy Array Contents", cvm.CopyArrayContentsCommand, "ContentCopy");
            }
        }

        if (hasCopied && (isArray || isArrayItem || ChunkViewModel.IsHandle(cvm.Data)))
        {
            var pasteItem = new MenuItem
            {
                Header = isShift ? "Overwrite Selection with Paste" : "Paste Into Array/Buffer",
                Icon = new IconBox { IconPack = IconPackType.Material, Kind = "ContentPaste", Size = 14, Foreground = Brushes.White },
            };
            pasteItem.Click += (_, _) => PasteFromInternalClipboard(cvm, overwrite: isShift);
            menu.Items.Add(pasteItem);
        }

        // Delete & Reset & Export
        menu.Items.Add(new Separator());

        if (cvm.ShouldShowDynamicPropertyOperations)
        {
            AddIfEnabled(menu, "Delete Property", cvm.DeletePropertyCommand, "Delete", BrushRed);
        }

        if (isArrayItem)
        {
            var delItem = new MenuItem
            {
                Header = selection.Count > 1 ? "Delete Selection in Array/Buffer" : "Delete Item in Array/Buffer",
                Icon = new IconBox { IconPack = IconPackType.Material, Kind = "Delete", Size = 14, Foreground = BrushRed },
            };
            delItem.Click += (_, _) => DeleteSelectedChunks(selection);
            menu.Items.Add(delItem);

            AddIfEnabled(menu, "Delete All But Selection", cvm.DeleteAllButSelectionCommand, "DeleteSweep", BrushRed);
        }

        AddIfEnabled(menu, "Delete All Items", cvm.DeleteAllCommand, "DeleteSweep", BrushRed);
        AddIfEnabled(menu, "Reset Object", cvm.ResetObjectCommand, "Restore", BrushYellow);
        AddIfEnabled(menu, "Export Chunk", cvm.ExportChunkCommand, "Export", BrushCyan);
        AddIfEnabled(menu, "Export Node Data", cvm.ExportNodeDataCommand, "Export", BrushCyan);
        AddIfEnabled(menu, "Import World Node Data", cvm.ImportWorldNodeDataCommand, "Import", BrushCyan);

        return menu;
    }

    private static MenuItem MakeItem(string header, System.Windows.Input.ICommand command, string? iconKind = null, IBrush? iconBrush = null)
    {
        var item = new MenuItem
        {
            Header = header,
            Command = command,
        };
        if (!string.IsNullOrEmpty(iconKind))
        {
            item.Icon = new IconBox
            {
                IconPack = IconPackType.Material,
                Kind = iconKind,
                Size = 14,
                Foreground = iconBrush ?? Brushes.White,
            };
        }

        return item;
    }

    private static void AddIfEnabled(
        ContextMenu menu,
        string header,
        System.Windows.Input.ICommand command,
        string iconKind,
        IBrush? iconBrush = null,
        IconPackType pack = IconPackType.Material)
    {
        if (!command.CanExecute(null))
        {
            return;
        }

        menu.Items.Add(new MenuItem
        {
            Header = header,
            Command = command,
            Icon = new IconBox
            {
                IconPack = pack,
                Kind = iconKind,
                Size = 14,
                Foreground = iconBrush ?? Brushes.White,
            },
        });
    }

    private void DuplicateSelectedChunks(List<ChunkViewModel> selection, bool preserveIndex)
    {
        foreach (var chunk in selection.OrderByDescending(c => c.NodeIdxInParent))
        {
            if (chunk.Parent is null)
            {
                continue;
            }

            var targetIndex = preserveIndex ? chunk.NodeIdxInParent + 1 : -1;
            chunk.DuplicateChunk(targetIndex, chunk.DuplicatesAsNew);
        }

        RebuildRows();
    }

    private void DeleteSelectedChunks(List<ChunkViewModel> selection)
    {
        foreach (var chunk in selection.OrderByDescending(c => c.NodeIdxInParent))
        {
            if (chunk.DeleteItemCommand.CanExecute(null))
            {
                chunk.DeleteItemCommand.Execute(null);
            }
        }

        RebuildRows();
    }

    private static void CopyChunksToInternalClipboard(List<ChunkViewModel> selection)
    {
        if (selection.Count == 1)
        {
            RedDocumentTabViewModel.CopiedChunk = selection[0].Data;
            RedDocumentTabViewModel.SetCopiedChunks([selection[0].Data]);
        }
        else if (selection.Count > 1)
        {
            RedDocumentTabViewModel.SetCopiedChunks(selection.Select(s => s.Data).ToList());
        }
    }

    private void PasteFromInternalClipboard(ChunkViewModel target, bool overwrite)
    {
        var copied = RedDocumentTabViewModel.GetCopiedChunks(includeSingleCopy: true);
        if (copied.Count == 0 && RedDocumentTabViewModel.CopiedChunk is not null)
        {
            copied.Add(RedDocumentTabViewModel.CopiedChunk);
        }

        if (copied.Count == 0)
        {
            return;
        }

        var arrayTarget = target.IsArray ? target : target.Parent;
        if (arrayTarget is null)
        {
            return;
        }

        if (overwrite && target.IsInArray && target.DeleteItemCommand.CanExecute(null))
        {
            var idx = target.NodeIdxInParent;
            target.DeleteItemCommand.Execute(null);
            for (var i = 0; i < copied.Count; i++)
            {
                arrayTarget.InsertChild(idx + i, copied[i]);
            }
        }
        else
        {
            var insertIdx = target.IsInArray ? target.NodeIdxInParent + 1 : -1;
            for (var i = 0; i < copied.Count; i++)
            {
                arrayTarget.InsertChild(insertIdx >= 0 ? insertIdx + i : -1, copied[i]);
            }
        }

        arrayTarget.Tab?.Parent.SetIsDirty(true);
        RebuildRows();
    }

    private async Task CopyValueToClipboardAsync(ChunkViewModel cvm)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(cvm.Value ?? cvm.Descriptor ?? cvm.Name);
        }
    }

    private async Task CopyChildNamesAsync(ChunkViewModel arrayChunk, bool quoted)
    {
        arrayChunk.CalculateProperties();
        var names = arrayChunk.TVProperties
            .Select(c => !string.IsNullOrEmpty(c.Descriptor) ? c.Descriptor : c.Value ?? c.Name)
            .Where(s => !string.IsNullOrEmpty(s))
            .Select(s => quoted ? $"\"{s}\"" : s);
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(string.Join(Environment.NewLine, names));
        }
    }

    private void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        var isPrimary = OperatingSystem.IsMacOS()
            ? e.KeyModifiers.HasFlag(KeyModifiers.Meta)
            : e.KeyModifiers.HasFlag(KeyModifiers.Control);

        if (isPrimary && e.Key == Key.H)
        {
            OpenSearchAndReplace();
            e.Handled = true;
        }
        else if (isPrimary && e.Key == Key.C && SelectedItem is { } copyTarget)
        {
            var sel = GetSelectedChunks();
            if (sel.All(s => s.IsInArray && s.Parent is not null))
            {
                CopyChunksToInternalClipboard(sel);
            }
            else if (copyTarget.HasValue)
            {
                _ = CopyValueToClipboardAsync(copyTarget);
            }

            e.Handled = true;
        }
        else if (isPrimary && e.Key == Key.V && SelectedItem is { } pasteTarget)
        {
            PasteFromInternalClipboard(pasteTarget, overwrite: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
        }
        else if (isPrimary && e.Key == Key.D)
        {
            var sel = GetSelectedChunks();
            if (sel.Count > 0 && sel.All(s => s.IsInArray && s.Parent is not null))
            {
                DuplicateSelectedChunks(sel, preserveIndex: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Delete)
        {
            var sel = GetSelectedChunks();
            if (sel.Count > 0 && sel.All(s => s.IsInArray && s.Parent is not null))
            {
                DeleteSelectedChunks(sel);
                e.Handled = true;
            }
        }
    }

    public async void OpenSearchAndReplace()
    {
        if (Views.Dialogs.Windows.SearchAndReplaceDialogView.IsInstanceOpen)
        {
            return;
        }

        var owner = TopLevel.GetTopLevel(this) as Avalonia.Controls.Window;
        if (owner is null)
        {
            SearchReplacePanel.IsVisible = true;
            SrStatusText.Text = string.Empty;
            SrSearchBox.Focus();
            SrSearchBox.SelectAll();
            return;
        }

        var dialog = new Views.Dialogs.Windows.SearchAndReplaceDialogView();
        var confirmed = await dialog.ShowDialog<bool>(owner);
        if (!confirmed)
        {
            return;
        }

        var search = dialog.ViewModel.SearchText ?? string.Empty;
        if (string.IsNullOrEmpty(search))
        {
            return;
        }

        var replace = dialog.ViewModel.ReplaceText ?? string.Empty;
        var wholeWord = dialog.ViewModel.IsWholeWord;
        var isRegex = dialog.ViewModel.IsRegex;
        var targets = GetSelectedChunks();
        if (targets.Count == 0 && _rootChunks.Count > 0)
        {
            targets = _rootChunks;
        }

        ChunkViewModel.SearchAndReplace_ResetCaches();
        var totalReplaced = 0;
        foreach (var target in targets)
        {
            totalReplaced += await target.SearchAndReplaceAsync(search, replace, wholeWord, isRegex);
        }

        if (totalReplaced > 0)
        {
            targets.FirstOrDefault()?.Tab?.Parent.SetIsDirty(true);
            RebuildRows();
        }

        _loggerService?.Info($"Search & Replace: replaced {totalReplaced} occurrence(s) of '{search}'.");
    }

    private void OnCloseSearchReplaceClick(object? sender, RoutedEventArgs e)
    {
        SearchReplacePanel.IsVisible = false;
    }

    private async void OnExecuteSearchReplaceClick(object? sender, RoutedEventArgs e)
    {
        var search = SrSearchBox.Text ?? string.Empty;
        if (string.IsNullOrEmpty(search))
        {
            SrStatusText.Text = "Enter search text.";
            return;
        }

        var replace = SrReplaceBox.Text ?? string.Empty;
        var wholeWord = SrWholeWordCheck.IsChecked == true;
        var isRegex = SrRegexCheck.IsChecked == true;
        var targets = GetSelectedChunks();
        if (targets.Count == 0 && _rootChunks.Count > 0)
        {
            targets = _rootChunks;
        }

        ChunkViewModel.SearchAndReplace_ResetCaches();
        var totalReplaced = 0;
        foreach (var target in targets)
        {
            totalReplaced += await target.SearchAndReplaceAsync(search, replace, wholeWord, isRegex);
        }

        if (totalReplaced > 0)
        {
            targets.FirstOrDefault()?.Tab?.Parent.SetIsDirty(true);
            RebuildRows();
        }

        SrStatusText.Text = $"Replaced {totalReplaced} occurrence(s).";
        _loggerService?.Info($"Search & Replace: replaced {totalReplaced} occurrence(s) of '{search}'.");
    }

    #region Drag & Drop

    private void ConfigureDragAndDrop()
    {
        var listBox = VirtualTree.InnerListBox;
        DragDrop.SetAllowDrop(listBox, true);
        listBox.AddHandler(PointerPressedEvent, OnTreePointerPressed, RoutingStrategies.Tunnel);
        listBox.AddHandler(PointerMovedEvent, OnTreePointerMoved, RoutingStrategies.Tunnel);
        listBox.AddHandler(PointerReleasedEvent, OnTreePointerReleased, RoutingStrategies.Tunnel);
        listBox.AddHandler(DragDrop.DragOverEvent, OnTreeDragOver);
        listBox.AddHandler(DragDrop.DragLeaveEvent, OnTreeDragLeave);
        listBox.AddHandler(DragDrop.DropEvent, OnTreeDrop);
    }

    /// <summary>
    /// Determines whether <paramref name="source"/> can be dropped next to <paramref name="target"/>,
    /// mirroring upstream RedTreeView.IsAllowDrop.
    /// </summary>
    public static bool CanDrop(ChunkViewModel? source, ChunkViewModel? target, bool isDuplicate)
    {
        if (source is null || target is null || ReferenceEquals(source, target) ||
            target.Parent is null || target.Parent.IsReadOnly)
        {
            return false;
        }

        if (!isDuplicate)
        {
            return !target.IsInArray || target.Parent.Data is IRedArray or IRedBufferPointer;
        }

        if (target.Parent.Data is IRedBufferPointer)
        {
            return true;
        }

        if (target.Parent.Data is not IRedArray arr)
        {
            return false;
        }

        var dataType = target.Parent.Data.GetType();
        if (!dataType.IsGenericType)
        {
            return false;
        }

        var arrayType = dataType.GetGenericTypeDefinition();
        return arrayType == typeof(CArray<>) || (arrayType == typeof(CStatic<>) && arr.Count < arr.MaxSize);
    }

    /// <summary>
    /// Executes a move or Ctrl-duplicate drop of <paramref name="sources"/> relative to <paramref name="target"/>.
    /// Returns the number of applied chunk operations.
    /// </summary>
    public static int ExecuteDrop(
        IReadOnlyList<ChunkViewModel> sources,
        ChunkViewModel target,
        bool dropBelow,
        bool isDuplicate,
        Func<string, bool>? confirmDuplicate = null)
    {
        if (sources.Count == 0 || target.Parent is null || target.Parent.IsReadOnly)
        {
            return 0;
        }

        var parent = target.Parent;
        var baseIndex = parent.Properties.IndexOf(target);
        if (baseIndex < 0)
        {
            return 0;
        }

        var targetIndex = baseIndex + (dropBelow ? 1 : 0);
        var applied = 0;

        foreach (var source in sources)
        {
            if (!CanDrop(source, target, isDuplicate))
            {
                continue;
            }

            if (isDuplicate)
            {
                IRedType? cloned = source.Data switch
                {
                    IRedCloneable irc => (IRedType)irc.DeepCopy(),
                    IRedPrimitive primitive => primitive,
                    _ => null
                };
                if (cloned is null)
                {
                    continue;
                }

                var typeName = source.Data.GetType().Name;
                if (confirmDuplicate is null || confirmDuplicate(typeName))
                {
                    parent.InsertChild(targetIndex, cloned);
                    targetIndex++;
                    applied++;
                }
            }
            else
            {
                parent.MoveChild(targetIndex, source);
                applied++;
            }
        }

        return applied;
    }

    private void OnTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _dragCandidateChunk = null;
        _dragStartEventArgs = null;

        if (_isDragging)
        {
            return;
        }

        var listBox = VirtualTree.InnerListBox;
        if (!e.GetCurrentPoint(listBox).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is Visual sourceVisual)
        {
            if (sourceVisual.FindAncestorOfType<Avalonia.Controls.Primitives.ToggleButton>() is not null ||
                sourceVisual.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>() is not null ||
                sourceVisual.FindAncestorOfType<TextBox>() is not null)
            {
                return;
            }

            var item = sourceVisual.FindAncestorOfType<ListBoxItem>();
            if (item?.DataContext is FlatTreeRow { Item: ChunkViewModel chunk } &&
                chunk.Parent is not null && !chunk.Parent.IsReadOnly)
            {
                _dragStartPoint = e.GetPosition(listBox);
                _dragStartEventArgs = e;
                _dragCandidateChunk = chunk;
            }
        }
    }

    private void OnTreePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _dragCandidateChunk = null;
        _dragStartEventArgs = null;
    }

    private async void OnTreePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_isDragging || _dragCandidateChunk is null || _dragStartEventArgs is null)
        {
            return;
        }

        var listBox = VirtualTree.InnerListBox;
        if (!e.GetCurrentPoint(listBox).Properties.IsLeftButtonPressed)
        {
            _dragCandidateChunk = null;
            _dragStartEventArgs = null;
            return;
        }

        var delta = e.GetPosition(listBox) - _dragStartPoint;
        if (Math.Abs(delta.X) < DragStartThreshold && Math.Abs(delta.Y) < DragStartThreshold)
        {
            return;
        }

        var candidate = _dragCandidateChunk;
        var triggerEvent = _dragStartEventArgs;
        _dragCandidateChunk = null;
        _dragStartEventArgs = null;

        var selected = GetSelectedChunks();
        var draggedChunks = selected.Contains(candidate)
            ? selected.Where(static c => c.Parent is not null && !c.Parent.IsReadOnly).ToList()
            : new List<ChunkViewModel> { candidate };

        if (draggedChunks.Count == 0)
        {
            return;
        }

        _isDragging = true;
        _activeDraggedChunks = draggedChunks;
        try
        {
            var dataTransfer = new DataTransfer();
            dataTransfer.Add(DataTransferItem.Create(RedTreeNodesFormat, draggedChunks.Count.ToString()));
            await DragDrop.DoDragDropAsync(triggerEvent, dataTransfer, DragDropEffects.Move | DragDropEffects.Copy);
        }
        catch (Exception ex)
        {
            _loggerService?.Warning($"Tree drag & drop failed: {ex.Message}");
        }
        finally
        {
            ClearDropIndicator();
            _activeDraggedChunks = null;
            _isDragging = false;
        }
    }

    private void OnTreeDragOver(object? sender, DragEventArgs e)
    {
        if (_activeDraggedChunks is not { Count: > 0 })
        {
            e.DragEffects = DragDropEffects.None;
            ClearDropIndicator();
            e.Handled = true;
            return;
        }

        var item = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>();
        var target = (item?.DataContext as FlatTreeRow)?.Item as ChunkViewModel;
        var isDuplicate = IsDuplicateGesture(e.KeyModifiers);
        var primarySource = _activeDraggedChunks.FirstOrDefault(static c => c.IsSelected) ?? _activeDraggedChunks[0];

        if (item is not null && CanDrop(primarySource, target, isDuplicate))
        {
            var pos = e.GetPosition(item);
            var dropBelow = pos.Y >= item.Bounds.Height * 0.5;
            SetDropIndicator(item, dropBelow);
            e.DragEffects = isDuplicate ? DragDropEffects.Copy : DragDropEffects.Move;
        }
        else
        {
            ClearDropIndicator();
            e.DragEffects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void OnTreeDragLeave(object? sender, DragEventArgs e)
    {
        ClearDropIndicator();
    }

    private void OnTreeDrop(object? sender, DragEventArgs e)
    {
        ClearDropIndicator();

        if (_activeDraggedChunks is not { Count: > 0 })
        {
            e.DragEffects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var item = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>();
        var target = (item?.DataContext as FlatTreeRow)?.Item as ChunkViewModel;
        if (item is null || target is null)
        {
            e.DragEffects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var isDuplicate = IsDuplicateGesture(e.KeyModifiers);
        var dropBelow = e.GetPosition(item).Y >= item.Bounds.Height * 0.5;
        var sources = _activeDraggedChunks.ToList();

        var applied = ExecuteDrop(
            sources,
            target,
            dropBelow,
            isDuplicate,
            typeName => Interactions.ShowMessageBox(
                $"Duplicate {typeName} here?",
                "Duplicate Confirmation",
                WMessageBoxButtons.YesNo) == WMessageBoxResult.Yes);

        if (applied > 0)
        {
            target.Tab?.Parent.SetIsDirty(true);
            QueueRebuild();
            e.DragEffects = isDuplicate ? DragDropEffects.Copy : DragDropEffects.Move;
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private bool IsDuplicateGesture(KeyModifiers modifiers) =>
        modifiers.HasFlag(KeyModifiers.Control)
        || modifiers.HasFlag(KeyModifiers.Meta)
        || (_modifierStateService?.IsCtrlKeyPressed ?? false);

    private void SetDropIndicator(ListBoxItem item, bool dropBelow)
    {
        if (!ReferenceEquals(_dropIndicatorItem, item))
        {
            ClearDropIndicator();
            _dropIndicatorItem = item;
            _dropIndicatorSavedBorderBrush = item.BorderBrush;
            _dropIndicatorSavedBorderThickness = item.BorderThickness;
        }

        item.BorderBrush = BrushCyan;
        item.BorderThickness = dropBelow ? new Thickness(0, 0, 0, 2) : new Thickness(0, 2, 0, 0);
    }

    private void ClearDropIndicator()
    {
        if (_dropIndicatorItem is null)
        {
            return;
        }

        _dropIndicatorItem.BorderBrush = _dropIndicatorSavedBorderBrush;
        _dropIndicatorItem.BorderThickness = _dropIndicatorSavedBorderThickness;
        _dropIndicatorItem = null;
        _dropIndicatorSavedBorderBrush = null;
        _dropIndicatorSavedBorderThickness = default;
    }

    #endregion
}
