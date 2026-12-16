using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using WolvenKit.App.Models.Docking;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Exporters;
using WolvenKit.App.ViewModels.Importers;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Core.Interfaces;

namespace WolvenKit.Desktop.Docking;

/// <summary>
/// Resolves Avalonia controls for every <see cref="WolvenToolDockable"/> and <see cref="WolvenDocumentDockable"/>
/// inside <see cref="Views.Shell.DockingAdapter"/>.
/// All 9 Sprint 2 tool panes now resolve to their 1:1 upstream XAML views; document editors arrive in Sprint 3.
/// </summary>
public sealed class DockPaneViewLocator : IDataTemplate
{
    private readonly Dictionary<object, Control> _cachedViews = [];

    public DockPaneViewLocator(AppViewModel appViewModel, ILoggerService logger)
    {
        _ = appViewModel;
        _ = logger;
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
            ProjectExplorerViewModel projVm => new Views.Tools.ProjectExplorerView { DataContext = projVm },
            AssetBrowserViewModel assetVm => new Views.Tools.AssetBrowserView { DataContext = assetVm },
            PropertiesViewModel propVm => new Views.Tools.PropertiesView { DataContext = propVm },
            LogViewModel logVm => new Views.Tools.LogView { DataContext = logVm },
            ExportViewModel exportVm => new Views.Exporters.ExportView { DataContext = exportVm },
            ImportViewModel importVm => new Views.Importers.ImportView { DataContext = importVm },
            TweakBrowserViewModel tweakVm => new Views.Tools.TweakBrowserView { DataContext = tweakVm },
            LocKeyBrowserViewModel locVm => new Views.Tools.LocKeyBrowserView { DataContext = locVm },
            HashToolViewModel hashVm => new Views.Tools.HashToolView { DataContext = hashVm },
            RedDocumentViewModel redDocVm => BuildRedDocumentBridge(redDocVm),
            IDockElement dockEl => BuildGenericToolPlaceholder(dockEl),
            _ => new TextBlock { Text = model.GetType().Name, Margin = new Thickness(12) },
        };

        _cachedViews[model] = view;
        return view;
    }

    private Control BuildRedDocumentBridge(RedDocumentViewModel docVm)
    {
        var tabs = new TabControl { Background = Brush.Parse("#1F1F1F") };
        foreach (var tab in docVm.TabItemViewModels)
        {
            Control tabContent = tab switch
            {
                RDTTextureViewModel tex => new TexturePreviewView { DataContext = tex },
                RDTInkTextureAtlasViewModel atlas => new InkTextureAtlasView { DataContext = atlas },
                RDTGraphViewModel2 graph => new GraphEditorView { DataContext = graph },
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

    private static Control BuildGenericToolPlaceholder(IDockElement element) =>
        new Border
        {
            Background = Brush.Parse("#161616"),
            Padding = new Thickness(12),
            Child = new TextBlock
            {
                Text = $"{element.Header} ({element.GetType().Name})",
                Foreground = Brush.Parse("#A8A8A8"),
            },
        };
}
