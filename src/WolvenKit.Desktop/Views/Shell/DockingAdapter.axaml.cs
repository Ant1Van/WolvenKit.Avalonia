using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Model.Core;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Core.Interfaces;
using WolvenKit.Desktop.Docking;
using WolvenKit.Desktop.Views.Templates;

namespace WolvenKit.Desktop.Views.Shell;

public partial class DockingAdapter : UserControl
{
    private WolvenDockFactory? _factory;
    private DockPaneViewLocator? _viewLocator;
    private AppViewModel? _appViewModel;
    private ILoggerService? _logger;
    private string? _loadedProjectDir;

    public DockingAdapter()
    {
        InitializeComponent();

        // Mirror upstream Syncfusion CloseTabOnMiddleClick="True" and right-click document/tool chrome menus
        PART_DockControl.AddHandler(PointerPressedEvent, OnDockPointerPressed, RoutingStrategies.Tunnel);
        PART_DockControl.AddHandler(ContextRequestedEvent, OnDockContextRequested, RoutingStrategies.Tunnel);
    }

    public WolvenDockFactory? DockFactory => _factory;

    public void Initialize(AppViewModel appViewModel, ILoggerService logger)
    {
        if (_appViewModel is not null)
        {
            _appViewModel.OnAppLoaded -= OnAppLoaded;
            _appViewModel.PropertyChanged -= OnAppViewModelPropertyChanged;
        }

        _appViewModel = appViewModel;
        _logger = logger;
        _factory = new WolvenDockFactory(appViewModel, logger);

        _viewLocator = new DockPaneViewLocator(appViewModel, logger);
        DataTemplates.Clear();
        DataTemplates.Add(_viewLocator);

        var snapshot = LoadBestLayoutSnapshot();
        var layout = _factory.BuildWorkspaceLayout(snapshot);
        PART_DockControl.Factory = _factory;
        PART_DockControl.Layout = layout;

        _appViewModel.OnAppLoaded += OnAppLoaded;
        _appViewModel.PropertyChanged += OnAppViewModelPropertyChanged;
    }

    private void OnAppLoaded(object? sender, EventArgs e)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(LoadLayoutFromProject);
    }

    private void OnAppViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppViewModel.ActiveProject))
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(LoadLayoutFromProject);
        }
    }

    public void LoadLayoutFromProject()
    {
        if (_appViewModel?.ActiveProject is not { } project)
        {
            return;
        }

        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (string.Equals(_loadedProjectDir, project.ProjectDirectory, comparison))
        {
            return;
        }

        _loadedProjectDir = project.ProjectDirectory;
        var projectLayoutPath = WolvenDockLayoutStore.GetProjectLayoutPath(project.ProjectDirectory);
        var snapshot = WolvenDockLayoutStore.TryLoad(projectLayoutPath);
        if (snapshot is not null)
        {
            _logger?.Info($"Loaded project layout from {projectLayoutPath}");
            RebuildLayout(snapshot);
        }
    }

    public void SaveDefaultLayout()
    {
        if (_factory is null)
        {
            return;
        }

        var path = WolvenDockLayoutStore.GetDefaultLayoutPath();
        WolvenDockLayoutStore.Save(path, _factory.CaptureSnapshot());
        _logger?.Info($"Saved default layout to {path}");
    }

    public void ResetDefaultLayout()
    {
        WolvenDockLayoutStore.DeleteIfExists(WolvenDockLayoutStore.GetDefaultLayoutPath());
        RebuildLayout(snapshot: null);
        _logger?.Success("Default layout was reset to WolvenKit defaults.");
    }

    public void SaveProjectLayout()
    {
        if (_factory is null || _appViewModel?.ActiveProject is not { } project)
        {
            return;
        }

        var path = WolvenDockLayoutStore.GetProjectLayoutPath(project.ProjectDirectory);
        WolvenDockLayoutStore.Save(path, _factory.CaptureSnapshot());
        _logger?.Info($"Saved project layout to {path}");
    }

    public void ResetProjectLayout()
    {
        if (_appViewModel?.ActiveProject is { } project)
        {
            WolvenDockLayoutStore.DeleteIfExists(WolvenDockLayoutStore.GetProjectLayoutPath(project.ProjectDirectory));
        }

        RebuildLayout(WolvenDockLayoutStore.TryLoad(WolvenDockLayoutStore.GetDefaultLayoutPath()));
        _logger?.Success("Project layout was reset.");
    }

    public void CloseActiveDocument() => _factory?.CloseActiveDocument();

    /// <summary>Mirrors upstream <c>DockingAdapter.CloseAll()</c>: checks dirty save prompts on all open documents.</summary>
    public bool CloseAll() => _factory?.CloseAllDocuments() ?? true;

    public void CloseAllFloatingWindows() => _factory?.CloseAllFloatingWindows();

    private void RebuildLayout(WolvenDockLayoutSnapshot? snapshot)
    {
        if (_factory is null)
        {
            return;
        }

        // Detach the old visual tree and clear cached pane controls before binding a new layout
        PART_DockControl.Layout = null;
        _viewLocator?.ClearCache();

        var layout = _factory.BuildWorkspaceLayout(snapshot);
        PART_DockControl.Layout = layout;
    }

    private WolvenDockLayoutSnapshot? LoadBestLayoutSnapshot()
    {
        if (_appViewModel?.ActiveProject is { } project)
        {
            _loadedProjectDir = project.ProjectDirectory;
            var projSnap = WolvenDockLayoutStore.TryLoad(WolvenDockLayoutStore.GetProjectLayoutPath(project.ProjectDirectory));
            if (projSnap is not null)
            {
                return projSnap;
            }
        }

        var defSnap = WolvenDockLayoutStore.TryLoad(WolvenDockLayoutStore.GetDefaultLayoutPath());
        // Ignore stale v1 snapshots so first run gets the authentic upstream AutoHidden right-edge layout
        if (defSnap is { Version: >= 2 })
        {
            return defSnap;
        }

        return null;
    }

    private void OnDockPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_factory is null || e.Source is not Visual visual)
        {
            return;
        }

        var props = e.GetCurrentPoint(PART_DockControl).Properties;
        if (!props.IsMiddleButtonPressed)
        {
            return;
        }

        // Exact upstream CloseTabOnMiddleClick="True" on document tabs
        var tabItem = visual.FindAncestorOfType<DocumentTabStripItem>(includeSelf: true);
        if (tabItem?.DataContext is WolvenDocumentDockable docDockable)
        {
            _factory.TryCloseDocumentDockable(docDockable);
            e.Handled = true;
        }
    }

    private void OnDockContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_factory is null || e.Source is not Visual visual)
        {
            return;
        }

        // 1. Document Tab context menu (Close, Close Other Tabs, Close All Tabs, Float, Split H/V)
        var docTabItem = visual.FindAncestorOfType<DocumentTabStripItem>(includeSelf: true);
        if (docTabItem?.DataContext is WolvenDocumentDockable docDockable)
        {
            var menu = BuildDocumentTabContextMenu(docDockable);
            docTabItem.ContextMenu = menu;
            menu.Open(docTabItem);
            e.Handled = true;
            return;
        }

        // 2. Tool Chrome / Tool Tab context menu (Float, Auto Hide / Dock, Close — matching Syncfusion titlebar menu)
        var toolTabItem = visual.FindAncestorOfType<ToolTabStripItem>(includeSelf: true);
        if (toolTabItem?.DataContext is WolvenToolDockable tabTool)
        {
            var menu = BuildToolWindowContextMenu(tabTool);
            toolTabItem.ContextMenu = menu;
            menu.Open(toolTabItem);
            e.Handled = true;
            return;
        }

        var toolChrome = visual.FindAncestorOfType<ToolChromeControl>(includeSelf: true);
        if (toolChrome is not null && visual.FindAncestorOfType<ContentControl>() is null)
        {
            // Only trigger on the header grip region, not inside tool content!
            var grip = visual.FindAncestorOfType<Grid>(includeSelf: true);
            if (grip?.Name == "PART_Grip" && toolChrome.DataContext is Dock.Model.Controls.IToolDock { ActiveDockable: WolvenToolDockable activeTool })
            {
                var menu = BuildToolWindowContextMenu(activeTool);
                toolChrome.ContextMenu = menu;
                menu.Open(toolChrome);
                e.Handled = true;
            }
        }
    }

    private ContextMenu BuildDocumentTabContextMenu(WolvenDocumentDockable doc)
    {
        var menu = new ContextMenu();

        var closeItem = new MenuItem
        {
            Header = "Close",
            Icon = new IconBox { IconPack = IconPackType.Codicons, Kind = "Close", Size = 13, Foreground = Brushes.White },
        };
        closeItem.Click += (_, _) => _factory?.TryCloseDocumentDockable(doc);

        var closeOthersItem = new MenuItem { Header = "Close All But This" };
        closeOthersItem.Click += (_, _) => _factory?.CloseOtherDocuments(doc);

        var closeAllItem = new MenuItem { Header = "Close All Tabs" };
        closeAllItem.Click += (_, _) => _factory?.CloseAllDocuments();

        var floatItem = new MenuItem
        {
            Header = "Float",
            Icon = new IconBox { IconPack = IconPackType.Material, Kind = "OpenInNew", Size = 13, Foreground = Brush.Parse("#52F1FF") },
        };
        floatItem.Click += (_, _) => _factory?.FloatDockable(doc);

        var splitHItem = new MenuItem { Header = "New Horizontal Tab Group" };
        splitHItem.Click += (_, _) => _factory?.NewHorizontalDocumentDock(doc);

        var splitVItem = new MenuItem { Header = "New Vertical Tab Group" };
        splitVItem.Click += (_, _) => _factory?.NewVerticalDocumentDock(doc);

        menu.Items.Add(closeItem);
        menu.Items.Add(closeOthersItem);
        menu.Items.Add(closeAllItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(floatItem);
        menu.Items.Add(splitHItem);
        menu.Items.Add(splitVItem);
        return menu;
    }

    private ContextMenu BuildToolWindowContextMenu(WolvenToolDockable tool)
    {
        var menu = new ContextMenu();
        var isPinned = _factory?.RootDock is not null && _factory.IsDockablePinned(tool, _factory.RootDock);

        var floatItem = new MenuItem
        {
            Header = "Float",
            Icon = new IconBox { IconPack = IconPackType.Material, Kind = "OpenInNew", Size = 13, Foreground = Brushes.White },
        };
        floatItem.Click += (_, _) => _factory?.FloatDockable(tool);

        var pinItem = new MenuItem
        {
            Header = isPinned ? "Dock" : "Auto Hide",
            Icon = new IconBox { IconPack = IconPackType.Material, Kind = isPinned ? "Pin" : "Pinned", Size = 13, Foreground = Brushes.White },
        };
        pinItem.Click += (_, _) =>
        {
            if (isPinned)
            {
                _factory?.UnpinDockable(tool);
            }
            else
            {
                _factory?.PinDockable(tool);
            }
        };

        var hideItem = new MenuItem
        {
            Header = "Hide",
            Icon = new IconBox { IconPack = IconPackType.Codicons, Kind = "Close", Size = 13, Foreground = Brush.Parse("#DF2935") },
        };
        hideItem.Click += (_, _) => _factory?.CloseDockable(tool);

        menu.Items.Add(floatItem);
        menu.Items.Add(pinItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(hideItem);
        return menu;
    }
}
