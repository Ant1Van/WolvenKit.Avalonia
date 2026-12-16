using System;
using Avalonia.Controls;
using Dock.Model.Core;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Core.Interfaces;
using WolvenKit.Desktop.Docking;

namespace WolvenKit.Desktop.Views.Shell;

public partial class DockingAdapter : UserControl
{
    private WolvenDockFactory? _factory;
    private AppViewModel? _appViewModel;

    public DockingAdapter()
    {
        InitializeComponent();
    }

    public WolvenDockFactory? DockFactory => _factory;

    public void Initialize(AppViewModel appViewModel, ILoggerService logger)
    {
        _appViewModel = appViewModel;
        _factory = new WolvenDockFactory(appViewModel);

        DataTemplates.Clear();
        DataTemplates.Add(new DockPaneViewLocator(appViewModel, logger));

        var snapshot = LoadBestLayoutSnapshot();
        var layout = _factory.BuildWorkspaceLayout(snapshot);
        PART_DockControl.Factory = _factory;
        PART_DockControl.Layout = layout;
    }

    public void SaveDefaultLayout()
    {
        if (_factory is null)
        {
            return;
        }

        WolvenDockLayoutStore.Save(WolvenDockLayoutStore.GetDefaultLayoutPath(), _factory.CaptureSnapshot());
    }

    public void ResetDefaultLayout()
    {
        WolvenDockLayoutStore.DeleteIfExists(WolvenDockLayoutStore.GetDefaultLayoutPath());
        RebuildLayout(snapshot: null);
    }

    public void SaveProjectLayout()
    {
        if (_factory is null || _appViewModel?.ActiveProject is not { } project)
        {
            return;
        }

        WolvenDockLayoutStore.Save(
            WolvenDockLayoutStore.GetProjectLayoutPath(project.ProjectDirectory),
            _factory.CaptureSnapshot());
    }

    public void ResetProjectLayout()
    {
        if (_appViewModel?.ActiveProject is { } project)
        {
            WolvenDockLayoutStore.DeleteIfExists(WolvenDockLayoutStore.GetProjectLayoutPath(project.ProjectDirectory));
        }

        RebuildLayout(WolvenDockLayoutStore.TryLoad(WolvenDockLayoutStore.GetDefaultLayoutPath()));
    }

    public void CloseActiveDocument() => _factory?.CloseActiveDocument();

    private void RebuildLayout(WolvenDockLayoutSnapshot? snapshot)
    {
        if (_factory is null)
        {
            return;
        }

        var layout = _factory.BuildWorkspaceLayout(snapshot);
        PART_DockControl.Layout = layout;
    }

    private WolvenDockLayoutSnapshot? LoadBestLayoutSnapshot()
    {
        if (_appViewModel?.ActiveProject is { } project)
        {
            var projSnap = WolvenDockLayoutStore.TryLoad(WolvenDockLayoutStore.GetProjectLayoutPath(project.ProjectDirectory));
            if (projSnap is not null)
            {
                return projSnap;
            }
        }

        return WolvenDockLayoutStore.TryLoad(WolvenDockLayoutStore.GetDefaultLayoutPath());
    }
}
