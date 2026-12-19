using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.VisualTree;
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
/// All Sprint 2 tool panes and Sprint 3 1:1 document editors resolve directly to their upstream-parity views.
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

    public void ClearCache()
    {
        foreach (var control in _cachedViews.Values)
        {
            TryDetachFromParent(control);
        }

        _cachedViews.Clear();
    }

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
            if (cached.Parent is null && cached.GetVisualParent() is null)
            {
                return cached;
            }

            // Detach before reusing, or drop from cache if still anchored to an active parent
            TryDetachFromParent(cached);
            if (cached.Parent is null && cached.GetVisualParent() is null)
            {
                return cached;
            }

            _cachedViews.Remove(model);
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
            RedDocumentViewModel redDocVm => new Views.Documents.RedDocumentView { DataContext = redDocVm },
            WScriptDocumentViewModel wscriptVm => new Views.Documents.WScriptDocumentView { DataContext = wscriptVm },
            IDockElement dockEl => BuildGenericToolPlaceholder(dockEl),
            _ => new TextBlock { Text = model.GetType().Name, Margin = new Thickness(12) },
        };

        _cachedViews[model] = view;
        return view;
    }

    private static void TryDetachFromParent(Control control)
    {
        switch (control.Parent)
        {
            case ContentPresenter presenter when ReferenceEquals(presenter.Content, control):
                presenter.Content = null;
                break;
            case ContentControl contentControl when ReferenceEquals(contentControl.Content, control):
                contentControl.Content = null;
                break;
            case Decorator decorator when ReferenceEquals(decorator.Child, control):
                decorator.Child = null;
                break;
            case Panel panel:
                panel.Children.Remove(control);
                break;
        }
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
