using Avalonia.Controls;
using Avalonia.Media;
using Dock.Avalonia.Controls;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Core.Interfaces;

namespace WolvenKit.Desktop.Docking;

/// <summary>
/// Native OS floating window host mirroring upstream Syncfusion's <c>NativeFloatWindow</c>
/// (<c>UseNativeFloatWindow="True"</c>, <c>ShowFloatWindowInTaskbar="True"</c>, MaterialDark theme).
/// Attaches <see cref="DockPaneViewLocator"/> so floated tools and documents render their full 1:1 views.
/// </summary>
public sealed class WolvenHostWindow : HostWindow
{
    public WolvenHostWindow(AppViewModel appViewModel, ILoggerService? logger)
    {
        ShowInTaskbar = true;
        Background = Brush.Parse("#1F1F1F");
        Foreground = Brush.Parse("#EBEBEB");
        MinWidth = 280;
        MinHeight = 180;
        WindowStartupLocation = WindowStartupLocation.Manual;

        DataTemplates.Add(new DockPaneViewLocator(appViewModel, logger!));
    }
}
