using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.Models;
using WolvenKit.App.Models.Docking;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Exporters;
using WolvenKit.App.ViewModels.Importers;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Core.Interfaces;
using WolvenKit.Desktop.Views.Others;

namespace WolvenKit.Desktop.Docking;

/// <summary>
/// Resolves Avalonia controls for every <see cref="WolvenToolDockable"/> and <see cref="WolvenDocumentDockable"/>
/// inside <see cref="Views.Shell.DockingAdapter"/>, bridging cleanly to existing working panels until Sprints 2-4
/// replace each individual pane with its 1:1 XAML implementation.
/// </summary>
public sealed class DockPaneViewLocator : IDataTemplate
{
    private readonly AppViewModel _appViewModel;
    private readonly ILoggerService _logger;
    private readonly Dictionary<object, Control> _cachedViews = [];

    public DockPaneViewLocator(AppViewModel appViewModel, ILoggerService logger)
    {
        _appViewModel = appViewModel;
        _logger = logger;
    }

    public bool Match(object? data) =>
        data is WolvenToolDockable or WolvenDocumentDockable or IDockElement;

    public Control Build(object? param)
    {
        var model = param switch
        {
            WolvenToolDockable tool => (object)tool.Element,
            WolvenDocumentDockable doc => doc.DocumentModel,
            _ => param,
        };

        if (model is null)
        {
            return new TextBlock { Text = "Empty pane", Margin = new Thickness(12) };
        }

        if (_cachedViews.TryGetValue(model, out var cached))
        {
            return cached;
        }

        Control view = model switch
        {
            LogViewModel logVm => BuildLogView(logVm),
            ExportViewModel exportVm => BuildImportExportView(exportVm),
            ImportViewModel importVm => BuildImportExportView(importVm),
            TweakBrowserViewModel tweakVm => BuildTweakBrowserView(tweakVm),
            LocKeyBrowserViewModel locVm => BuildLocKeyBrowserView(locVm),
            ProjectExplorerViewModel projVm => BuildProjectExplorerBridge(projVm),
            AssetBrowserViewModel assetVm => BuildAssetBrowserBridge(assetVm),
            PropertiesViewModel propVm => BuildPropertiesBridge(propVm),
            RedDocumentViewModel redDocVm => BuildRedDocumentBridge(redDocVm),
            IDockElement dockEl => BuildGenericToolPlaceholder(dockEl),
            _ => new TextBlock { Text = model.GetType().Name, Margin = new Thickness(12) },
        };

        _cachedViews[model] = view;
        return view;
    }

    private Control BuildLogView(LogViewModel vm)
    {
        var view = new LogToolView();
        view.Connect(vm);
        return view;
    }

    private Control BuildImportExportView(AbstractImportExportViewModel vm)
    {
        var view = new ImportExportToolView();
        view.Connect(
            vm,
            status => _logger.Info(status),
            error => _logger.Error(error),
            () => _appViewModel.GetToolViewModel<ProjectExplorerViewModel>().RefreshCommand.Execute(null));
        return view;
    }

    private Control BuildTweakBrowserView(TweakBrowserViewModel vm)
    {
        var view = new TweakBrowserView();
        view.Connect(
            vm,
            () => _appViewModel.SettingsManager.IsHealthy() ? _appViewModel.SettingsManager.GetRED4GameRootDir() : null,
            () => _appViewModel.ActiveProject?.ProjectDirectory,
            status => _logger.Info(status),
            error => _logger.Error(error),
            () => _appViewModel.GetToolViewModel<ProjectExplorerViewModel>().RefreshCommand.Execute(null));
        return view;
    }

    private Control BuildLocKeyBrowserView(LocKeyBrowserViewModel vm)
    {
        var view = new LocKeyBrowserView();
        view.Connect(vm, status => _logger.Info(status));
        return view;
    }

    private Control BuildProjectExplorerBridge(ProjectExplorerViewModel vm)
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = Brush.Parse("#161616") };

        var header = new DockPanel { Margin = new Thickness(8, 6) };
        var refreshBtn = new Button { Content = "Refresh", Padding = new Thickness(8, 3) };
        refreshBtn.Classes.Add("wk-surface");
        refreshBtn.Click += (_, _) => vm.RefreshCommand.Execute(null);
        DockPanel.SetDock(refreshBtn, Avalonia.Controls.Dock.Right);
        header.Children.Add(refreshBtn);

        var title = new TextBlock
        {
            Text = "Project Explorer",
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeight.SemiBold,
        };
        header.Children.Add(title);
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var list = new ListBox
        {
            Background = Brush.Parse("#161616"),
            ItemsSource = vm.FileList,
            ItemTemplate = new FuncDataTemplate<FileSystemModel>((item, _) =>
            {
                var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                panel.Children.Add(new FileIcon
                {
                    Icon = item?.IsDirectory == true ? "ClosedDirImageKey" : (item?.Extension ?? string.Empty),
                    Width = 15,
                    Height = 15,
                });
                panel.Children.Add(new TextBlock
                {
                    Text = item?.Name ?? string.Empty,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                return panel;
            }),
        };

        list.DoubleTapped += (_, _) =>
        {
            if (list.SelectedItem is FileSystemModel { IsDirectory: false } file)
            {
                _ = _appViewModel.OpenFileAsync(file);
            }
        };

        Grid.SetRow(list, 1);
        root.Children.Add(list);
        return root;
    }

    private Control BuildAssetBrowserBridge(AssetBrowserViewModel vm)
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = Brush.Parse("#161616") };

        var bar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 6,
            Margin = new Thickness(8, 6),
        };
        var searchBox = new TextBox { PlaceholderText = "Search game archives (Sprint 2 will add full tree + DataGrid)..." };
        var searchBtn = new Button { Content = "Search", Padding = new Thickness(10, 4) };
        searchBtn.Classes.Add("wk-accent");

        void TriggerSearch()
        {
            vm.SearchBarText = searchBox.Text ?? string.Empty;
            _ = vm.PerformSearch(vm.SearchBarText);
        }

        searchBtn.Click += (_, _) => TriggerSearch();
        searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                TriggerSearch();
            }
        };

        Grid.SetColumn(searchBox, 0);
        Grid.SetColumn(searchBtn, 1);
        bar.Children.Add(searchBox);
        bar.Children.Add(searchBtn);
        Grid.SetRow(bar, 0);
        root.Children.Add(bar);

        var status = new TextBlock
        {
            Text = "Asset Browser connected. Open a Cyberpunk 2077 installation in Settings to browse archives.",
            Margin = new Thickness(12),
            Foreground = Brush.Parse("#A8A8A8"),
            TextWrapping = TextWrapping.Wrap,
        };
        Grid.SetRow(status, 1);
        root.Children.Add(status);
        return root;
    }

    private Control BuildPropertiesBridge(PropertiesViewModel vm)
    {
        var stack = new StackPanel
        {
            Margin = new Thickness(10),
            Spacing = 6,
            Background = Brush.Parse("#161616"),
        };
        stack.Children.Add(new TextBlock
        {
            Text = "Properties & File Preview",
            FontWeight = FontWeight.SemiBold,
        });
        stack.Children.Add(new TextBlock
        {
            Text = "Select a file in Project Explorer or Asset Browser to inspect metadata, 2D textures, or audio.",
            Foreground = Brush.Parse("#A8A8A8"),
            TextWrapping = TextWrapping.Wrap,
        });
        return stack;
    }

    private Control BuildRedDocumentBridge(RedDocumentViewModel docVm)
    {
        var tabs = new TabControl { Background = Brush.Parse("#1F1F1F") };
        foreach (var tab in docVm.TabItemViewModels)
        {
            Control tabContent = tab switch
            {
                RDTTextureViewModel tex => BuildTextureTab(tex),
                RDTInkTextureAtlasViewModel atlas => BuildAtlasTab(atlas),
                RDTGraphViewModel2 graph => BuildGraphTab(graph),
                _ => new TextBlock
                {
                    Text = $"{tab.Header} ({tab.GetType().Name}) — full RedTreeView + RedTypeView arrives in UI Sprint 3.",
                    Margin = new Thickness(16),
                    Foreground = Brush.Parse("#EBEBEB"),
                    TextWrapping = TextWrapping.Wrap,
                },
            };

            tabs.Items.Add(new TabItem
            {
                Header = tab.Header,
                Content = tabContent,
            });
        }

        return tabs;
    }

    private static Control BuildTextureTab(RDTTextureViewModel vm) =>
        new TexturePreviewView { DataContext = vm };

    private static Control BuildAtlasTab(RDTInkTextureAtlasViewModel vm) =>
        new InkTextureAtlasView { DataContext = vm };

    private static Control BuildGraphTab(RDTGraphViewModel2 vm) =>
        new GraphEditorView { DataContext = vm };

    private static Control BuildGenericToolPlaceholder(IDockElement element) =>
        new Border
        {
            Background = Brush.Parse("#1F1F1F"),
            Padding = new Thickness(12),
            Child = new TextBlock
            {
                Text = $"{element.Header} ({element.GetType().Name})",
                Foreground = Brush.Parse("#A8A8A8"),
            },
        };
}
