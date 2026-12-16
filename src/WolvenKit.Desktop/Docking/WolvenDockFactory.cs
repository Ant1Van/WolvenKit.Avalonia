using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Mvvm.Controls;
using WolvenKit.App.Models.Docking;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Exporters;
using WolvenKit.App.ViewModels.Importers;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;

namespace WolvenKit.Desktop.Docking;

/// <summary>
/// Translates <see cref="AppViewModel.DockedViews"/> (<see cref="IDockElement"/>) into a
/// Dock.Avalonia 12 layout mirroring WolvenKit's upstream 8-pane workspace.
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
    private readonly Dictionary<string, WolvenToolDockable> _toolsById = new(StringComparer.Ordinal);
    private readonly Dictionary<IDocumentViewModel, WolvenDocumentDockable> _docsByModel = [];
    private readonly Dictionary<string, ToolDock> _toolDocksById = new(StringComparer.Ordinal);

    private ProportionalDock? _leftColumn;
    private ProportionalDock? _centerColumn;
    private ProportionalDock? _rightColumn;
    private DocumentDock? _documentDock;
    private bool _syncing;

    public WolvenDockFactory(AppViewModel appViewModel)
    {
        _appViewModel = appViewModel;
    }

    public IRootDock? RootDock { get; private set; }
    public IDocumentDock? DocumentsDock => _documentDock;
    public IReadOnlyDictionary<string, WolvenToolDockable> ToolDockables => _toolsById;

    public IRootDock BuildWorkspaceLayout(WolvenDockLayoutSnapshot? snapshot = null)
    {
        DetachSync();

        _toolsById.Clear();
        _docsByModel.Clear();
        _toolDocksById.Clear();

        snapshot ??= new WolvenDockLayoutSnapshot();

        // Ensure all 8 default tool panes exist in AppViewModel.DockedViews
        var projectExplorer = CreateTool(EnsureTool<ProjectExplorerViewModel>(), LeftTopDockId, defaultVisible: true, snapshot);
        var properties = CreateTool(EnsureTool<PropertiesViewModel>(), LeftBottomDockId, defaultVisible: true, snapshot);
        var assetBrowser = CreateTool(EnsureTool<AssetBrowserViewModel>(), CenterTopDockId, defaultVisible: true, snapshot);
        var log = CreateTool(EnsureTool<LogViewModel>(), CenterBottomDockId, defaultVisible: true, snapshot);
        var export = CreateTool(EnsureTool<ExportViewModel>(), RightTopDockId, defaultVisible: true, snapshot);
        var tweakBrowser = CreateTool(EnsureTool<TweakBrowserViewModel>(), RightTopDockId, defaultVisible: true, snapshot);
        var import = CreateTool(EnsureTool<ImportViewModel>(), RightBottomDockId, defaultVisible: true, snapshot);
        var locKeyBrowser = CreateTool(EnsureTool<LocKeyBrowserViewModel>(), RightBottomDockId, defaultVisible: true, snapshot);

        var leftTop = CreateToolDock(LeftTopDockId, Alignment.Left, snapshot.LeftTopProportion, projectExplorer);
        var leftBottom = CreateToolDock(LeftBottomDockId, Alignment.Left, snapshot.LeftBottomProportion, properties);
        _leftColumn = new ProportionalDock
        {
            Id = "LeftColumn",
            Orientation = Orientation.Vertical,
            Proportion = snapshot.LeftProportion,
            VisibleDockables = CreateList<IDockable>(leftTop, new ProportionalDockSplitter(), leftBottom),
        };

        var centerTop = CreateToolDock(CenterTopDockId, Alignment.Top, snapshot.CenterTopProportion, assetBrowser);
        _documentDock = new DocumentDock
        {
            Id = DocumentDockId,
            Title = "Documents",
            EmptyContent = " ",
            Proportion = snapshot.CenterMidProportion,
            IsCollapsable = false,
            CanCreateDocument = false,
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

        var centerBottom = CreateToolDock(CenterBottomDockId, Alignment.Bottom, snapshot.CenterBottomProportion, log);
        _centerColumn = new ProportionalDock
        {
            Id = "CenterColumn",
            Orientation = Orientation.Vertical,
            Proportion = snapshot.CenterProportion,
            IsCollapsable = false,
            VisibleDockables = CreateList<IDockable>(
                centerTop,
                new ProportionalDockSplitter(),
                _documentDock,
                new ProportionalDockSplitter(),
                centerBottom),
        };

        var rightTop = CreateToolDock(RightTopDockId, Alignment.Right, snapshot.RightTopProportion, export, tweakBrowser);
        var rightBottom = CreateToolDock(RightBottomDockId, Alignment.Right, snapshot.RightBottomProportion, import, locKeyBrowser);
        _rightColumn = new ProportionalDock
        {
            Id = "RightColumn",
            Orientation = Orientation.Vertical,
            Proportion = snapshot.RightProportion,
            VisibleDockables = CreateList<IDockable>(rightTop, new ProportionalDockSplitter(), rightBottom),
        };

        var mainLayout = new ProportionalDock
        {
            Id = "MainLayout",
            Orientation = Orientation.Horizontal,
            IsCollapsable = false,
            VisibleDockables = CreateList<IDockable>(
                _leftColumn,
                new ProportionalDockSplitter(),
                _centerColumn,
                new ProportionalDockSplitter(),
                _rightColumn),
        };

        var root = CreateRootDock();
        root.Id = "Root";
        root.IsCollapsable = false;
        root.DefaultDockable = mainLayout;
        root.ActiveDockable = mainLayout;
        root.VisibleDockables = CreateList<IDockable>(mainLayout);

        RootDock = root;
        InitLayout(root);

        // Ensure upstream DockStatesDefault.xml default active tabs on right side (Export top, Import bottom)
        if (export.Element.IsVisible)
        {
            rightTop.ActiveDockable = export;
        }
        if (import.Element.IsVisible)
        {
            rightBottom.ActiveDockable = import;
        }

        AttachSync();

        return root;
    }

    public WolvenDockLayoutSnapshot CaptureSnapshot()
    {
        var snap = new WolvenDockLayoutSnapshot
        {
            LeftProportion = SafeProportion(_leftColumn?.Proportion, 0.22),
            CenterProportion = SafeProportion(_centerColumn?.Proportion, 0.56),
            RightProportion = SafeProportion(_rightColumn?.Proportion, 0.22),
            LeftTopProportion = SafeProportion(_toolDocksById.GetValueOrDefault(LeftTopDockId)?.Proportion, 0.67),
            LeftBottomProportion = SafeProportion(_toolDocksById.GetValueOrDefault(LeftBottomDockId)?.Proportion, 0.33),
            CenterTopProportion = SafeProportion(_toolDocksById.GetValueOrDefault(CenterTopDockId)?.Proportion, 0.33),
            CenterMidProportion = SafeProportion(_documentDock?.Proportion, 0.45),
            CenterBottomProportion = SafeProportion(_toolDocksById.GetValueOrDefault(CenterBottomDockId)?.Proportion, 0.22),
            RightTopProportion = SafeProportion(_toolDocksById.GetValueOrDefault(RightTopDockId)?.Proportion, 0.50),
            RightBottomProportion = SafeProportion(_toolDocksById.GetValueOrDefault(RightBottomDockId)?.Proportion, 0.50),
        };

        foreach (var (id, tool) in _toolsById)
        {
            snap.ToolVisibility[id] = tool.Element.IsVisible;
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
                base.CloseDockable(dockable);
                toolDockable.Element.IsVisible = false;
            }
            finally
            {
                _syncing = false;
            }
            return;
        }

        if (dockable is WolvenDocumentDockable docDockable)
        {
            _syncing = true;
            try
            {
                base.CloseDockable(dockable);
                _docsByModel.Remove(docDockable.DocumentModel);
                _appViewModel.DockedViews.Remove(docDockable.DocumentModel);
                SyncActiveDocumentFromDock();
            }
            finally
            {
                _syncing = false;
            }
            return;
        }

        base.CloseDockable(dockable);
    }

    public void CloseActiveDocument()
    {
        if (_documentDock?.ActiveDockable is WolvenDocumentDockable active)
        {
            CloseDockable(active);
        }
    }

    public void SetToolVisible(IDockElement element, bool visible)
    {
        var id = element.GetType().Name;
        if (!_toolsById.TryGetValue(id, out var toolDockable))
        {
            toolDockable = new WolvenToolDockable(element) { HomeDockId = RightTopDockId };
            _toolsById[id] = toolDockable;
        }

        if (!_toolDocksById.TryGetValue(toolDockable.HomeDockId, out var targetDock))
        {
            return;
        }

        targetDock.VisibleDockables ??= CreateList<IDockable>();
        var present = targetDock.VisibleDockables.Contains(toolDockable);

        if (visible && !present)
        {
            AddDockable(targetDock, toolDockable);
            SetActiveDockable(toolDockable);
        }
        else if (!visible && present)
        {
            RemoveDockable(toolDockable, collapse: false);
        }
    }

    private T EnsureTool<T>() where T : IDockElement =>
        _appViewModel.GetToolViewModel<T>();

    private WolvenToolDockable CreateTool(IDockElement element, string homeDockId, bool defaultVisible, WolvenDockLayoutSnapshot snapshot)
    {
        var id = element.GetType().Name;
        var isVisible = snapshot.ToolVisibility.TryGetValue(id, out var saved) ? saved : defaultVisible;
        element.IsVisible = isVisible;

        var dockable = new WolvenToolDockable(element) { HomeDockId = homeDockId };
        _toolsById[id] = dockable;
        return dockable;
    }

    private ToolDock CreateToolDock(string id, Alignment alignment, double proportion, params WolvenToolDockable[] tools)
    {
        var visible = tools.Where(static t => t.Element.IsVisible).Cast<IDockable>().ToArray();
        var dock = new ToolDock
        {
            Id = id,
            Alignment = alignment,
            Proportion = proportion,
            IsCollapsable = false,
            VisibleDockables = CreateList(visible),
            ActiveDockable = visible.FirstOrDefault(),
        };

        _toolDocksById[id] = dock;
        return dock;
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
                    RemoveDockable(dockable, collapse: false);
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

        SyncActiveDocumentFromDock();
    }

    private void SyncActiveDocumentFromDock()
    {
        _syncing = true;
        try
        {
            _appViewModel.ActiveDocument = (_documentDock?.ActiveDockable as WolvenDocumentDockable)?.DocumentModel;
        }
        finally
        {
            _syncing = false;
        }
    }

    private static double SafeProportion(double? value, double fallback) =>
        value is > 0.05 and < 0.95 ? value.Value : fallback;
}
