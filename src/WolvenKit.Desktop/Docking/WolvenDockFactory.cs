using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Mvvm.Controls;
using Dock.Settings;
using Splat;
using WolvenKit.App.Models.Docking;
using WolvenKit.App.ViewModels;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Exporters;
using WolvenKit.App.ViewModels.Importers;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Core.Interfaces;

namespace WolvenKit.Desktop.Docking;

/// <summary>
/// 1:1 Avalonia port of upstream WolvenKit's Syncfusion <c>DockingManager</c> + <c>DockingAdapter.xaml.cs</c>
/// window management: native floating windows, AutoHide pinned edge strips, active window/properties sync,
/// dirty-document close guard, split document tab groups, <see cref="FloatingPaneViewModel"/> lifecycle,
/// and full layout persistence.
/// </summary>
public sealed class WolvenDockFactory : Factory
{
    public const string LeftTopDockId = "LeftTopToolDock";
    public const string LeftBottomDockId = "LeftBottomToolDock";
    public const string CenterTopDockId = "CenterTopToolDock";
    public const string CenterBottomDockId = "CenterBottomToolDock";
    public const string RightTopDockId = "RightTopToolDock";
    public const string RightBottomDockId = "RightBottomToolDock";
    public const string DocumentDockId = "Documents";

    private readonly AppViewModel _appViewModel;
    private readonly ILoggerService? _logger;
    private readonly Dictionary<string, WolvenToolDockable> _toolsById = new(StringComparer.Ordinal);
    private readonly Dictionary<IDocumentViewModel, WolvenDocumentDockable> _docsByModel = [];
    private readonly Dictionary<string, ToolDock> _toolDocksById = new(StringComparer.Ordinal);

    private ProportionalDock? _mainLayout;
    private ProportionalDock? _leftColumn;
    private ProportionalDock? _centerColumn;
    private ProportionalDock? _rightColumn;
    private DocumentDock? _documentDock;
    private IDockElement? _lastActiveElement;
    private bool _syncing;

    static WolvenDockFactory()
    {
        ConfigureGlobalDockSettings();
    }

    public WolvenDockFactory(AppViewModel appViewModel, ILoggerService? logger = null)
    {
        _appViewModel = appViewModel;
        _logger = logger ?? Locator.Current.GetService<ILoggerService>();

        ConfigureGlobalDockSettings();

        // Mirror upstream Syncfusion UseNativeFloatWindow="True" + ShowFloatWindowInTaskbar="True"
        DefaultHostWindowLocator = () => new WolvenHostWindow(_appViewModel, _logger);
        HostWindowLocator = new Dictionary<string, Func<IHostWindow?>>
        {
            [nameof(IDockWindow)] = () => new WolvenHostWindow(_appViewModel, _logger),
        };
    }

    public static void ConfigureGlobalDockSettings()
    {
        DockSettings.FloatingWindowHostMode = DockFloatingWindowHostMode.Native;
        DockSettings.UseManagedWindows = false;
        DockSettings.UseOwnerForFloatingWindows = false; // Mirrors upstream OnMainWindowDeactivated detaching Owner
        DockSettings.CloseFloatingWindowsOnMainWindowClose = true; // Mirrors upstream OnMainWindowClosing
        DockSettings.UsePinnedDockWindow = false; // Inline overlay flyout inside main window
        DockSettings.UseFloatingDockAdorner = true;
        DockSettings.ShowDockablePreviewOnDrag = true;
        DockSettings.DragPreviewOpacity = 0.72;
        DockSettings.EnableWindowMagnetism = true;
        DockSettings.WindowMagnetDistance = 12;
        DockSettings.BringWindowsToFrontOnDrag = true;
    }

    public IRootDock? RootDock { get; private set; }
    public IDocumentDock? DocumentsDock => _documentDock;
    public IReadOnlyDictionary<string, WolvenToolDockable> ToolDockables => _toolsById;

    public IRootDock BuildWorkspaceLayout(WolvenDockLayoutSnapshot? snapshot = null)
    {
        CloseAllFloatingWindows();
        DetachSync();

        foreach (var existing in _toolsById.Values)
        {
            existing.Element.PropertyChanged -= OnToolElementPropertyChanged;
        }

        _toolsById.Clear();
        _docsByModel.Clear();
        _toolDocksById.Clear();

        var isDefaultLayout = snapshot is null;
        snapshot ??= CreateUpstreamDefaultSnapshot();

        // Default upstream 8 panes from DockStatesDefault.xml:
        // Left: ProjectExplorer (top) + Properties (bottom)
        // Center: AssetBrowser (top) + Documents (middle) + Log (bottom)
        // Right: Export (top) + Import (bottom)
        // Right AutoHidden (pinned): TweakBrowser + LocKeyBrowser
        var definitions = new (IDockElement Element, string DefaultSlot, DockState DefaultState, string DefaultPinnedEdge)[]
        {
            (EnsureTool<ProjectExplorerViewModel>(), LeftTopDockId, DockState.Dock, "Left"),
            (EnsureTool<PropertiesViewModel>(), LeftBottomDockId, DockState.Dock, "Left"),
            (EnsureTool<AssetBrowserViewModel>(), CenterTopDockId, DockState.Dock, "Top"),
            (EnsureTool<LogViewModel>(), CenterBottomDockId, DockState.Dock, "Bottom"),
            (EnsureTool<ExportViewModel>(), RightTopDockId, DockState.Dock, "Right"),
            (EnsureTool<ImportViewModel>(), RightBottomDockId, DockState.Dock, "Right"),
            (EnsureTool<TweakBrowserViewModel>(), RightTopDockId, DockState.AutoHidden, "Right"),
            (EnsureTool<LocKeyBrowserViewModel>(), RightBottomDockId, DockState.AutoHidden, "Right"),
        };

        var slotBuckets = new Dictionary<string, List<(WolvenToolDockable Tool, int Order, bool IsActive)>>(StringComparer.Ordinal)
        {
            [LeftTopDockId] = [],
            [LeftBottomDockId] = [],
            [CenterTopDockId] = [],
            [CenterBottomDockId] = [],
            [RightTopDockId] = [],
            [RightBottomDockId] = [],
        };

        var leftPinned = new List<IDockable>();
        var rightPinned = new List<IDockable>();
        var topPinned = new List<IDockable>();
        var bottomPinned = new List<IDockable>();
        var toFloat = new List<(WolvenToolDockable Tool, WolvenPaneLayoutEntry Entry)>();

        foreach (var (element, defaultSlot, defaultState, defaultPinnedEdge) in definitions)
        {
            var id = element.GetType().Name;
            var entry = ResolveEntry(snapshot, id, defaultSlot, defaultState, defaultPinnedEdge, isDefaultLayout);

            var tool = new WolvenToolDockable(element)
            {
                HomeDockId = string.IsNullOrWhiteSpace(entry.SlotId) ? defaultSlot : entry.SlotId,
            };
            _toolsById[id] = tool;

            var parsedState = ParseDockState(entry.State, defaultState);
            element.State = parsedState;
            element.IsVisible = parsedState != DockState.Hidden;
            element.PropertyChanged += OnToolElementPropertyChanged;

            switch (parsedState)
            {
                case DockState.Dock:
                {
                    var slot = slotBuckets.ContainsKey(tool.HomeDockId) ? tool.HomeDockId : defaultSlot;
                    slotBuckets[slot].Add((tool, entry.Order, entry.IsActiveTab));
                    break;
                }
                case DockState.AutoHidden:
                {
                    switch (entry.PinnedEdge)
                    {
                        case "Left": leftPinned.Add(tool); break;
                        case "Top": topPinned.Add(tool); break;
                        case "Bottom": bottomPinned.Add(tool); break;
                        default: rightPinned.Add(tool); break;
                    }

                    break;
                }
                case DockState.Float:
                {
                    toFloat.Add((tool, entry));
                    break;
                }
            }
        }

        var leftTop = CreateToolDock(LeftTopDockId, Alignment.Left, snapshot.LeftTopProportion, slotBuckets[LeftTopDockId]);
        var leftBottom = CreateToolDock(LeftBottomDockId, Alignment.Left, snapshot.LeftBottomProportion, slotBuckets[LeftBottomDockId]);
        _leftColumn = new ProportionalDock
        {
            Id = "LeftColumn",
            Orientation = Orientation.Vertical,
            Proportion = snapshot.LeftProportion,
            IsCollapsable = true,
            VisibleDockables = BuildVerticalColumnDockables(leftTop, leftBottom),
        };

        var centerTop = CreateToolDock(CenterTopDockId, Alignment.Top, snapshot.CenterTopProportion, slotBuckets[CenterTopDockId]);
        _documentDock = new DocumentDock
        {
            Id = DocumentDockId,
            Title = "Documents",
            EmptyContent = " ",
            Proportion = snapshot.CenterMidProportion,
            IsCollapsable = false,
            CanCreateDocument = false,
            EnableWindowDrag = true,
            VisibleDockables = CreateList<IDockable>(),
        };

        foreach (var existingDoc in _appViewModel.DockedViews.OfType<IDocumentViewModel>())
        {
            var docDockable = new WolvenDocumentDockable(existingDoc);
            _docsByModel[existingDoc] = docDockable;
            _documentDock.VisibleDockables!.Add(docDockable);
            if (ReferenceEquals(existingDoc, _appViewModel.ActiveDocument))
            {
                _documentDock.ActiveDockable = docDockable;
            }
        }

        var centerBottom = CreateToolDock(CenterBottomDockId, Alignment.Bottom, snapshot.CenterBottomProportion, slotBuckets[CenterBottomDockId]);
        _centerColumn = new ProportionalDock
        {
            Id = "CenterColumn",
            Orientation = Orientation.Vertical,
            Proportion = snapshot.CenterProportion,
            IsCollapsable = false,
            VisibleDockables = BuildCenterColumnDockables(centerTop, _documentDock, centerBottom),
        };

        var rightTop = CreateToolDock(RightTopDockId, Alignment.Right, snapshot.RightTopProportion, slotBuckets[RightTopDockId]);
        var rightBottom = CreateToolDock(RightBottomDockId, Alignment.Right, snapshot.RightBottomProportion, slotBuckets[RightBottomDockId]);
        _rightColumn = new ProportionalDock
        {
            Id = "RightColumn",
            Orientation = Orientation.Vertical,
            Proportion = snapshot.RightProportion,
            IsCollapsable = true,
            VisibleDockables = BuildVerticalColumnDockables(rightTop, rightBottom),
        };

        var mainChildren = new List<IDockable>();
        if (_leftColumn.VisibleDockables!.Count > 0)
        {
            mainChildren.Add(_leftColumn);
            mainChildren.Add(new ProportionalDockSplitter());
        }

        mainChildren.Add(_centerColumn);

        if (_rightColumn.VisibleDockables!.Count > 0)
        {
            mainChildren.Add(new ProportionalDockSplitter());
            mainChildren.Add(_rightColumn);
        }

        _mainLayout = new ProportionalDock
        {
            Id = "MainLayout",
            Orientation = Orientation.Horizontal,
            IsCollapsable = false,
            VisibleDockables = CreateList(mainChildren.ToArray()),
        };

        var root = CreateRootDock();
        root.Id = "Root";
        root.IsCollapsable = false;
        root.DefaultDockable = _mainLayout;
        root.ActiveDockable = _mainLayout;
        root.VisibleDockables = CreateList<IDockable>(_mainLayout);
        root.PinnedDockDisplayMode = PinnedDockDisplayMode.Overlay;
        root.FloatingWindowHostMode = DockFloatingWindowHostMode.Native;
        root.LeftPinnedDockables = CreateList(leftPinned.ToArray());
        root.RightPinnedDockables = CreateList(rightPinned.ToArray());
        root.TopPinnedDockables = CreateList(topPinned.ToArray());
        root.BottomPinnedDockables = CreateList(bottomPinned.ToArray());

        RootDock = root;
        InitLayout(root);

        // Re-create any saved floating tool windows
        foreach (var (tool, entry) in toFloat)
        {
            FloatToolWithBounds(tool, entry.FloatX, entry.FloatY, entry.FloatWidth, entry.FloatHeight);
        }

        AttachSync();
        return root;
    }

    public static WolvenDockLayoutSnapshot CreateUpstreamDefaultSnapshot() => new()
    {
        Version = 2,
        LeftProportion = 0.22,
        CenterProportion = 0.56,
        RightProportion = 0.22,
        LeftTopProportion = 0.67,
        LeftBottomProportion = 0.33,
        CenterTopProportion = 0.30,
        CenterMidProportion = 0.48,
        CenterBottomProportion = 0.22,
        RightTopProportion = 0.50,
        RightBottomProportion = 0.50,
        Panes = new Dictionary<string, WolvenPaneLayoutEntry>(StringComparer.Ordinal)
        {
            [nameof(ProjectExplorerViewModel)] = new() { State = "Dock", SlotId = LeftTopDockId, Order = 0, IsActiveTab = true },
            [nameof(PropertiesViewModel)] = new() { State = "Dock", SlotId = LeftBottomDockId, Order = 0, IsActiveTab = true },
            [nameof(AssetBrowserViewModel)] = new() { State = "Dock", SlotId = CenterTopDockId, Order = 0, IsActiveTab = true },
            [nameof(LogViewModel)] = new() { State = "Dock", SlotId = CenterBottomDockId, Order = 0, IsActiveTab = true },
            [nameof(ExportViewModel)] = new() { State = "Dock", SlotId = RightTopDockId, Order = 0, IsActiveTab = true },
            [nameof(ImportViewModel)] = new() { State = "Dock", SlotId = RightBottomDockId, Order = 0, IsActiveTab = true },
            [nameof(TweakBrowserViewModel)] = new() { State = "AutoHidden", SlotId = RightTopDockId, PinnedEdge = "Right", Order = 0 },
            [nameof(LocKeyBrowserViewModel)] = new() { State = "AutoHidden", SlotId = RightBottomDockId, PinnedEdge = "Right", Order = 1 },
        },
    };

    public WolvenDockLayoutSnapshot CaptureSnapshot()
    {
        var snap = new WolvenDockLayoutSnapshot
        {
            Version = 2,
            LeftProportion = SafeProportion(_leftColumn?.Proportion, 0.22),
            CenterProportion = SafeProportion(_centerColumn?.Proportion, 0.56),
            RightProportion = SafeProportion(_rightColumn?.Proportion, 0.22),
            LeftTopProportion = SafeProportion(_toolDocksById.GetValueOrDefault(LeftTopDockId)?.Proportion, 0.67),
            LeftBottomProportion = SafeProportion(_toolDocksById.GetValueOrDefault(LeftBottomDockId)?.Proportion, 0.33),
            CenterTopProportion = SafeProportion(_toolDocksById.GetValueOrDefault(CenterTopDockId)?.Proportion, 0.30),
            CenterMidProportion = SafeProportion(_documentDock?.Proportion, 0.48),
            CenterBottomProportion = SafeProportion(_toolDocksById.GetValueOrDefault(CenterBottomDockId)?.Proportion, 0.22),
            RightTopProportion = SafeProportion(_toolDocksById.GetValueOrDefault(RightTopDockId)?.Proportion, 0.50),
            RightBottomProportion = SafeProportion(_toolDocksById.GetValueOrDefault(RightBottomDockId)?.Proportion, 0.50),
        };

        foreach (var (id, tool) in _toolsById)
        {
            snap.ToolVisibility[id] = tool.Element.IsVisible;

            var entry = new WolvenPaneLayoutEntry
            {
                SlotId = tool.HomeDockId,
            };

            if (TryFindPinnedEdge(tool, out var edge, out var pinnedIdx))
            {
                entry.State = nameof(DockState.AutoHidden);
                entry.PinnedEdge = edge;
                entry.Order = pinnedIdx;
            }
            else if (TryFindFloatingWindow(tool, out var win))
            {
                entry.State = nameof(DockState.Float);
                entry.FloatX = win.X;
                entry.FloatY = win.Y;
                entry.FloatWidth = win.Width > 100 ? win.Width : 640;
                entry.FloatHeight = win.Height > 100 ? win.Height : 480;
            }
            else if (tool.Owner is IToolDock ownerDock && ownerDock.VisibleDockables?.Contains(tool) == true)
            {
                entry.State = nameof(DockState.Dock);
                entry.SlotId = !string.IsNullOrEmpty(ownerDock.Id) ? ownerDock.Id : tool.HomeDockId;
                entry.Order = ownerDock.VisibleDockables.IndexOf(tool);
                entry.IsActiveTab = ReferenceEquals(ownerDock.ActiveDockable, tool);
            }
            else
            {
                entry.State = nameof(DockState.Hidden);
            }

            snap.Panes[id] = entry;
        }

        return snap;
    }

    public override void CloseDockable(IDockable? dockable)
    {
        if (dockable is null)
        {
            return;
        }

        if (dockable is WolvenToolDockable toolDockable)
        {
            _syncing = true;
            try
            {
                if (toolDockable.Element is FloatingPaneViewModel floatingVm)
                {
                    base.CloseDockable(dockable);
                    _toolsById.Remove(toolDockable.Id);
                    toolDockable.Element.PropertyChanged -= OnToolElementPropertyChanged;
                    _appViewModel.DockedViews.Remove(floatingVm);
                }
                else
                {
                    base.CloseDockable(dockable);
                    toolDockable.Element.State = DockState.Hidden;
                    toolDockable.Element.IsVisible = false;
                }
            }
            finally
            {
                _syncing = false;
            }

            return;
        }

        if (dockable is WolvenDocumentDockable docDockable)
        {
            TryCloseDocumentDockable(docDockable);
            return;
        }

        base.CloseDockable(dockable);
    }

    public bool TryCloseDocumentDockable(WolvenDocumentDockable docDockable)
    {
        var doc = docDockable.DocumentModel;

        // Exact upstream DockingAdapter.TryCloseDocument: check dirty save prompt first!
        if (!AppViewModel.CanCloseDocument(doc))
        {
            return false;
        }

        _syncing = true;
        try
        {
            base.CloseDockable(docDockable);
            _docsByModel.Remove(doc);
            _appViewModel.DockedViews.Remove(doc);
            _appViewModel.CloseDocument(doc, skipSaveCheck: true);
            SyncActiveDocumentAfterRemoval();
            _appViewModel.UpdateTitle();
        }
        finally
        {
            _syncing = false;
        }

        return true;
    }

    public void CloseActiveDocument()
    {
        if (FindActiveDocumentDockable() is { } active)
        {
            TryCloseDocumentDockable(active);
        }
    }

    public void CloseOtherDocuments(WolvenDocumentDockable keep)
    {
        var others = _docsByModel.Values.Where(d => !ReferenceEquals(d, keep)).ToList();
        foreach (var other in others)
        {
            TryCloseDocumentDockable(other);
        }
    }

    public bool CloseAllDocuments()
    {
        var allClosed = true;
        foreach (var doc in _docsByModel.Values.ToList())
        {
            if (!TryCloseDocumentDockable(doc))
            {
                allClosed = false;
            }
        }

        return allClosed;
    }

    public void CloseAllFloatingWindows()
    {
        if (RootDock?.Windows is not { Count: > 0 } windows)
        {
            return;
        }

        foreach (var win in windows.ToList())
        {
            try
            {
                win.Host?.Exit();
            }
            catch
            {
                // Ignore host exit errors during shutdown/reset
            }
        }

        windows.Clear();
    }

    public void SetToolVisible(IDockElement element, bool visible)
    {
        var id = element.GetType().Name;
        if (!_toolsById.TryGetValue(id, out var toolDockable))
        {
            toolDockable = new WolvenToolDockable(element) { HomeDockId = ResolveDefaultSlotForElement(element) };
            _toolsById[id] = toolDockable;
            element.PropertyChanged += OnToolElementPropertyChanged;
        }

        if (element is FloatingPaneViewModel floatingVm)
        {
            if (visible)
            {
                if (!TryFindFloatingWindow(toolDockable, out _))
                {
                    FloatToolWithBounds(toolDockable, 320, 200, floatingVm.Width, floatingVm.Height);
                }

                element.State = DockState.Float;
                element.IsVisible = true;
            }
            else
            {
                CloseDockable(toolDockable);
            }

            return;
        }

        if (visible)
        {
            // If currently pinned (AutoHidden), unpin or preview it
            if (RootDock is not null && IsDockablePinned(toolDockable, RootDock))
            {
                UnpinDockable(toolDockable);
                SetActiveDockable(toolDockable);
                element.State = DockState.Dock;
                return;
            }

            // If currently floating, activate it
            if (TryFindFloatingWindow(toolDockable, out _))
            {
                SetActiveDockable(toolDockable);
                return;
            }

            // If already docked somewhere in the tree, just focus it
            if (toolDockable.Owner is IToolDock existingDock && existingDock.VisibleDockables?.Contains(toolDockable) == true)
            {
                SetActiveDockable(toolDockable);
                element.State = DockState.Dock;
                return;
            }

            // Otherwise re-dock into its home dock (recreating home dock/column if collapsed!)
            var targetDock = EnsureHomeToolDock(toolDockable.HomeDockId);
            AddDockable(targetDock, toolDockable);
            SetActiveDockable(toolDockable);
            element.State = DockState.Dock;
        }
        else
        {
            if (RootDock is not null && IsDockablePinned(toolDockable, RootDock))
            {
                RemoveFromPinned(toolDockable);
            }
            else if (toolDockable.Owner is not null)
            {
                base.CloseDockable(toolDockable);
            }

            element.State = DockState.Hidden;
        }
    }

    public override void OnFocusedDockableChanged(IDockable? dockable)
    {
        base.OnFocusedDockableChanged(dockable);
        HandleActiveDockableChanged(dockable);
    }

    public override void OnActiveDockableChanged(IDockable? dockable)
    {
        base.OnActiveDockableChanged(dockable);
        if (dockable is WolvenDocumentDockable or WolvenToolDockable)
        {
            HandleActiveDockableChanged(dockable);
        }
    }

    public override void OnDockableActivated(IDockable? dockable)
    {
        base.OnDockableActivated(dockable);
        if (dockable is WolvenDocumentDockable or WolvenToolDockable)
        {
            HandleActiveDockableChanged(dockable);
        }
    }

    public override void OnDockablePinned(IDockable? dockable)
    {
        base.OnDockablePinned(dockable);
        if (dockable is WolvenToolDockable tool)
        {
            _syncing = true;
            try
            {
                tool.Element.State = DockState.AutoHidden;
                tool.Element.IsVisible = true;
            }
            finally
            {
                _syncing = false;
            }
        }
    }

    public override void OnDockableUnpinned(IDockable? dockable)
    {
        base.OnDockableUnpinned(dockable);
        if (dockable is WolvenToolDockable tool)
        {
            _syncing = true;
            try
            {
                tool.Element.State = DockState.Dock;
                tool.Element.IsVisible = true;
            }
            finally
            {
                _syncing = false;
            }
        }
    }

    public override void OnDockableDocked(IDockable? dockable, DockOperation operation)
    {
        base.OnDockableDocked(dockable, operation);
        if (dockable is WolvenToolDockable tool)
        {
            _syncing = true;
            try
            {
                tool.Element.State = DockState.Dock;
                tool.Element.IsVisible = true;
                if (tool.Owner is IToolDock td && !string.IsNullOrEmpty(td.Id))
                {
                    tool.HomeDockId = td.Id;
                }
            }
            finally
            {
                _syncing = false;
            }
        }
    }

    public override void OnDockableUndocked(IDockable? dockable, DockOperation operation)
    {
        base.OnDockableUndocked(dockable, operation);
        if (dockable is WolvenToolDockable tool && TryFindFloatingWindow(tool, out _))
        {
            _syncing = true;
            try
            {
                tool.Element.State = DockState.Float;
                tool.Element.IsVisible = true;
            }
            finally
            {
                _syncing = false;
            }
        }
    }

    /// <summary>
    /// Exact 1:1 port of upstream <c>DockingAdapter.PART_DockingManager_ActiveWindowChanged_1</c> (lines 444-515).
    /// </summary>
    private void HandleActiveDockableChanged(IDockable? dockable)
    {
        if (_syncing)
        {
            return;
        }

        IDockElement? newElement = dockable switch
        {
            WolvenToolDockable tool => tool.Element,
            WolvenDocumentDockable doc => doc.DocumentModel,
            _ => null,
        };

        if (newElement is null)
        {
            return;
        }

        if (!ReferenceEquals(_lastActiveElement, newElement))
        {
            if (_lastActiveElement is { IsActive: true })
            {
                _lastActiveElement.IsActive = false;
            }

            _lastActiveElement = newElement;
            if (!newElement.IsActive)
            {
                newElement.IsActive = true;
            }
        }

        // Sync PropertiesViewModel when user focuses ProjectExplorer or AssetBrowser (upstream lines 465-480)
        var propertiesVm = Locator.Current.GetService<PropertiesViewModel>()
            ?? _appViewModel.GetToolViewModel<PropertiesViewModel>();
        if (propertiesVm is not null)
        {
            switch (newElement)
            {
                case ProjectExplorerViewModel { SelectedItem: not null } pevm:
                    propertiesVm.PE_FileInfoVisible = true;
                    propertiesVm.AB_FileInfoVisible = false;
                    propertiesVm.ExecuteSelectFile(pevm.SelectedItem);
                    break;
                case AssetBrowserViewModel { RightSelectedItem: not null } abvm:
                    propertiesVm.AB_FileInfoVisible = true;
                    propertiesVm.PE_FileInfoVisible = false;
                    propertiesVm.ExecuteSelectFile(abvm.RightSelectedItem);
                    break;
            }
        }

        if (newElement is IDocumentViewModel document && !ReferenceEquals(_appViewModel.ActiveDocument, document))
        {
            _syncing = true;
            try
            {
                _appViewModel.ActiveDocument = document;
            }
            finally
            {
                _syncing = false;
            }
        }

        _appViewModel.UpdateTitle();
    }

    private void FloatToolWithBounds(WolvenToolDockable tool, double x, double y, double width, double height)
    {
        if (RootDock is null)
        {
            return;
        }

        var toolDock = new ToolDock
        {
            Id = $"Float_{tool.Id}",
            Alignment = Alignment.Unset,
            IsCollapsable = true,
            VisibleDockables = CreateList<IDockable>(tool),
            ActiveDockable = tool,
        };

        var window = CreateWindowFrom(toolDock);
        if (window is null)
        {
            return;
        }

        window.Title = tool.Title;
        window.X = x;
        window.Y = y;
        window.Width = width > 120 ? width : 640;
        window.Height = height > 120 ? height : 480;

        AddWindow(RootDock, window);
        window.Present(isDialog: false);
    }

    private ToolDock EnsureHomeToolDock(string dockId)
    {
        if (_toolDocksById.TryGetValue(dockId, out var existing) && IsInMainTree(existing))
        {
            return existing;
        }

        var alignment = dockId switch
        {
            LeftTopDockId or LeftBottomDockId => Alignment.Left,
            CenterTopDockId => Alignment.Top,
            CenterBottomDockId => Alignment.Bottom,
            _ => Alignment.Right,
        };

        var newDock = new ToolDock
        {
            Id = dockId,
            Alignment = alignment,
            Proportion = 0.5,
            IsCollapsable = true,
            VisibleDockables = CreateList<IDockable>(),
        };
        _toolDocksById[dockId] = newDock;

        if (_mainLayout is null || _centerColumn is null)
        {
            return newDock;
        }

        if (dockId is LeftTopDockId or LeftBottomDockId)
        {
            EnsureSideColumn(ref _leftColumn, "LeftColumn", 0.22, insertAtStart: true);
            InsertIntoColumn(_leftColumn!, newDock, insertAtStart: dockId == LeftTopDockId);
        }
        else if (dockId is RightTopDockId or RightBottomDockId)
        {
            EnsureSideColumn(ref _rightColumn, "RightColumn", 0.22, insertAtStart: false);
            InsertIntoColumn(_rightColumn!, newDock, insertAtStart: dockId == RightTopDockId);
        }
        else if (dockId == CenterTopDockId)
        {
            InsertIntoColumn(_centerColumn, newDock, insertAtStart: true);
        }
        else
        {
            InsertIntoColumn(_centerColumn, newDock, insertAtStart: false);
        }

        InitLayout(RootDock!);
        return newDock;
    }

    private void EnsureSideColumn(ref ProportionalDock? column, string id, double proportion, bool insertAtStart)
    {
        if (_mainLayout is null)
        {
            return;
        }

        if (column is not null && _mainLayout.VisibleDockables?.Contains(column) == true)
        {
            return;
        }

        column = new ProportionalDock
        {
            Id = id,
            Orientation = Orientation.Vertical,
            Proportion = proportion,
            IsCollapsable = true,
            VisibleDockables = CreateList<IDockable>(),
        };

        _mainLayout.VisibleDockables ??= CreateList<IDockable>();
        if (insertAtStart)
        {
            _mainLayout.VisibleDockables.Insert(0, new ProportionalDockSplitter());
            _mainLayout.VisibleDockables.Insert(0, column);
        }
        else
        {
            _mainLayout.VisibleDockables.Add(new ProportionalDockSplitter());
            _mainLayout.VisibleDockables.Add(column);
        }
    }

    private void InsertIntoColumn(ProportionalDock column, IDockable dock, bool insertAtStart)
    {
        column.VisibleDockables ??= CreateList<IDockable>();
        if (column.VisibleDockables.Count == 0)
        {
            column.VisibleDockables.Add(dock);
            return;
        }

        if (insertAtStart)
        {
            column.VisibleDockables.Insert(0, new ProportionalDockSplitter());
            column.VisibleDockables.Insert(0, dock);
        }
        else
        {
            column.VisibleDockables.Add(new ProportionalDockSplitter());
            column.VisibleDockables.Add(dock);
        }
    }

    private bool IsInMainTree(IDockable target)
    {
        if (_mainLayout is null)
        {
            return false;
        }

        return ContainsDockable(_mainLayout, target);
    }

    private static bool ContainsDockable(IDock parent, IDockable target)
    {
        if (ReferenceEquals(parent, target))
        {
            return true;
        }

        if (parent.VisibleDockables is null)
        {
            return false;
        }

        foreach (var child in parent.VisibleDockables)
        {
            if (ReferenceEquals(child, target))
            {
                return true;
            }

            if (child is IDock subDock && ContainsDockable(subDock, target))
            {
                return true;
            }
        }

        return false;
    }

    private T EnsureTool<T>() where T : IDockElement => _appViewModel.GetToolViewModel<T>();

    private static WolvenPaneLayoutEntry ResolveEntry(
        WolvenDockLayoutSnapshot snapshot,
        string id,
        string defaultSlot,
        DockState defaultState,
        string defaultPinnedEdge,
        bool isDefaultLayout)
    {
        if (snapshot.Panes.TryGetValue(id, out var v2Entry))
        {
            return v2Entry;
        }

        // Backwards compatibility with v1 snapshots
        if (!isDefaultLayout && snapshot.ToolVisibility.TryGetValue(id, out var visible))
        {
            return new WolvenPaneLayoutEntry
            {
                State = visible ? nameof(DockState.Dock) : nameof(DockState.Hidden),
                SlotId = defaultSlot,
                PinnedEdge = defaultPinnedEdge,
            };
        }

        return new WolvenPaneLayoutEntry
        {
            State = defaultState.ToString(),
            SlotId = defaultSlot,
            PinnedEdge = defaultPinnedEdge,
        };
    }

    private static DockState ParseDockState(string? raw, DockState fallback) =>
        Enum.TryParse<DockState>(raw, ignoreCase: true, out var parsed) ? parsed : fallback;

    private static string ResolveDefaultSlotForElement(IDockElement element) => element switch
    {
        ProjectExplorerViewModel => LeftTopDockId,
        PropertiesViewModel => LeftBottomDockId,
        AssetBrowserViewModel => CenterTopDockId,
        LogViewModel => CenterBottomDockId,
        ImportViewModel or LocKeyBrowserViewModel => RightBottomDockId,
        _ => RightTopDockId,
    };

    private ToolDock CreateToolDock(
        string id,
        Alignment alignment,
        double proportion,
        List<(WolvenToolDockable Tool, int Order, bool IsActive)> items)
    {
        var ordered = items.OrderBy(x => x.Order).ToList();
        var visible = ordered.Select(x => (IDockable)x.Tool).ToArray();
        var active = ordered.FirstOrDefault(x => x.IsActive).Tool ?? (visible.FirstOrDefault() as WolvenToolDockable);

        var dock = new ToolDock
        {
            Id = id,
            Alignment = alignment,
            Proportion = proportion,
            IsCollapsable = true,
            VisibleDockables = CreateList(visible),
            ActiveDockable = active,
        };

        _toolDocksById[id] = dock;
        return dock;
    }

    private IList<IDockable> BuildVerticalColumnDockables(ToolDock top, ToolDock bottom)
    {
        var list = new List<IDockable>();
        var hasTop = top.VisibleDockables is { Count: > 0 };
        var hasBottom = bottom.VisibleDockables is { Count: > 0 };
        if (hasTop)
        {
            list.Add(top);
        }

        if (hasTop && hasBottom)
        {
            list.Add(new ProportionalDockSplitter());
        }

        if (hasBottom)
        {
            list.Add(bottom);
        }

        return CreateList(list.ToArray());
    }

    private IList<IDockable> BuildCenterColumnDockables(ToolDock top, DocumentDock center, ToolDock bottom)
    {
        var list = new List<IDockable>();
        if (top.VisibleDockables is { Count: > 0 })
        {
            list.Add(top);
            list.Add(new ProportionalDockSplitter());
        }

        list.Add(center);

        if (bottom.VisibleDockables is { Count: > 0 })
        {
            list.Add(new ProportionalDockSplitter());
            list.Add(bottom);
        }

        return CreateList(list.ToArray());
    }

    private bool TryFindPinnedEdge(IDockable dockable, out string edge, out int index)
    {
        if (RootDock is not null)
        {
            if (RootDock.LeftPinnedDockables?.IndexOf(dockable) is >= 0 and var li)
            {
                edge = "Left"; index = li; return true;
            }

            if (RootDock.RightPinnedDockables?.IndexOf(dockable) is >= 0 and var ri)
            {
                edge = "Right"; index = ri; return true;
            }

            if (RootDock.TopPinnedDockables?.IndexOf(dockable) is >= 0 and var ti)
            {
                edge = "Top"; index = ti; return true;
            }

            if (RootDock.BottomPinnedDockables?.IndexOf(dockable) is >= 0 and var bi)
            {
                edge = "Bottom"; index = bi; return true;
            }
        }

        edge = "Right";
        index = 0;
        return false;
    }

    private void RemoveFromPinned(IDockable dockable)
    {
        RootDock?.LeftPinnedDockables?.Remove(dockable);
        RootDock?.RightPinnedDockables?.Remove(dockable);
        RootDock?.TopPinnedDockables?.Remove(dockable);
        RootDock?.BottomPinnedDockables?.Remove(dockable);
    }

    private bool TryFindFloatingWindow(IDockable dockable, out IDockWindow window)
    {
        if (RootDock?.Windows is not null)
        {
            foreach (var w in RootDock.Windows)
            {
                if (w.Layout is not null && ContainsDockable(w.Layout, dockable))
                {
                    window = w;
                    return true;
                }
            }
        }

        window = null!;
        return false;
    }

    private WolvenDocumentDockable? FindActiveDocumentDockable()
    {
        if (_appViewModel.ActiveDocument is { } activeDoc && _docsByModel.TryGetValue(activeDoc, out var activeDockable))
        {
            return activeDockable;
        }

        return _documentDock?.ActiveDockable as WolvenDocumentDockable
            ?? _docsByModel.Values.FirstOrDefault();
    }

    private void AttachSync()
    {
        _appViewModel.DockedViews.CollectionChanged += OnDockedViewsCollectionChanged;
        _appViewModel.DockedViewVisibleChanged += OnDockedViewVisibleChanged;
        _appViewModel.PropertyChanged += OnAppViewModelPropertyChanged;

        if (_documentDock is not null)
        {
            _documentDock.PropertyChanged += OnDocumentDockPropertyChanged;
        }
    }

    public void DetachSync()
    {
        _appViewModel.DockedViews.CollectionChanged -= OnDockedViewsCollectionChanged;
        _appViewModel.DockedViewVisibleChanged -= OnDockedViewVisibleChanged;
        _appViewModel.PropertyChanged -= OnAppViewModelPropertyChanged;

        if (_documentDock is not null)
        {
            _documentDock.PropertyChanged -= OnDocumentDockPropertyChanged;
        }
    }

    private void OnToolElementPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncing || sender is not IDockElement element || e.PropertyName != nameof(IDockElement.State))
        {
            return;
        }

        var id = element.GetType().Name;
        if (!_toolsById.TryGetValue(id, out var dockable))
        {
            return;
        }

        _syncing = true;
        try
        {
            switch (element.State)
            {
                case DockState.Hidden:
                    SetToolVisible(element, false);
                    break;
                case DockState.Dock:
                    SetToolVisible(element, true);
                    break;
                case DockState.AutoHidden:
                    if (RootDock is not null && !IsDockablePinned(dockable, RootDock))
                    {
                        PinDockable(dockable);
                    }

                    break;
                case DockState.Float:
                    if (!TryFindFloatingWindow(dockable, out _))
                    {
                        FloatDockable(dockable);
                    }

                    break;
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnDockedViewsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_syncing || _documentDock is null)
        {
            return;
        }

        if (e.NewItems is not null)
        {
            foreach (var item in e.NewItems)
            {
                if (item is IDocumentViewModel doc && !_docsByModel.ContainsKey(doc))
                {
                    var dockable = new WolvenDocumentDockable(doc);
                    _docsByModel[doc] = dockable;
                    AddDockable(_documentDock, dockable);
                    SetActiveDockable(dockable);
                    _appViewModel.UpdateTitle();
                }
                else if (item is FloatingPaneViewModel floatingPane && !_toolsById.ContainsKey(floatingPane.GetType().Name))
                {
                    SetToolVisible(floatingPane, true);
                }
                else if (item is ToolViewModel tool && !_toolsById.ContainsKey(tool.GetType().Name))
                {
                    SetToolVisible(tool, tool.IsVisible);
                }
            }
        }

        if (e.OldItems is not null)
        {
            foreach (var item in e.OldItems)
            {
                if (item is IDocumentViewModel doc && _docsByModel.Remove(doc, out var dockable))
                {
                    base.CloseDockable(dockable);
                    if (ReferenceEquals(_appViewModel.ActiveDocument, doc))
                    {
                        SyncActiveDocumentAfterRemoval();
                    }
                }
                else if (item is IDockElement toolEl && _toolsById.TryGetValue(toolEl.GetType().Name, out var toolDock))
                {
                    base.CloseDockable(toolDock);
                }
            }
        }
    }

    private void OnDockedViewVisibleChanged(object? sender, AppViewModel.DockedViewVisibleChangedEventArgs e)
    {
        if (_syncing || e.Element is IDocumentViewModel)
        {
            return;
        }

        SetToolVisible(e.Element, e.Element.IsVisible);
    }

    private void OnAppViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncing || e.PropertyName != nameof(AppViewModel.ActiveDocument))
        {
            return;
        }

        if (_appViewModel.ActiveDocument is { } active && _docsByModel.TryGetValue(active, out var dockable))
        {
            _syncing = true;
            try
            {
                SetActiveDockable(dockable);
                _appViewModel.UpdateTitle();
            }
            finally
            {
                _syncing = false;
            }
        }
    }

    private void OnDocumentDockPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncing || e.PropertyName != nameof(IDocumentDock.ActiveDockable))
        {
            return;
        }

        HandleActiveDockableChanged(_documentDock?.ActiveDockable);
    }

    private void SyncActiveDocumentAfterRemoval()
    {
        if (_documentDock?.ActiveDockable is WolvenDocumentDockable docDockable)
        {
            _appViewModel.ActiveDocument = docDockable.DocumentModel;
        }
        else if (_docsByModel.Keys.LastOrDefault() is { } remaining)
        {
            _appViewModel.ActiveDocument = remaining;
        }
        else
        {
            _appViewModel.ActiveDocument = null;
        }
    }

    private static double SafeProportion(double? value, double fallback) =>
        value is { } d && !double.IsNaN(d) && !double.IsInfinity(d) && d > 0.05 && d < 0.95
            ? d
            : fallback;
}
