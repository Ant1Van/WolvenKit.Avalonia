using Avalonia;
using Avalonia.Controls;
using Splat;
using WolvenKit.App.ViewModels.HomePage.Pages;

namespace WolvenKit.Desktop.Views.HomePage.Pages;

public partial class PluginsToolView : UserControl
{
    public PluginsToolView()
    {
        InitializeComponent();
        AttachedToVisualTree += OnAttachedToVisualTree;
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (DataContext is not PluginsToolViewModel)
        {
            DataContext = Locator.Current.GetService<PluginsToolViewModel>();
        }

        if (DataContext is PluginsToolViewModel vm)
        {
            if (vm.PluginService.Plugins.Count == 0)
            {
                vm.PluginService.Init();
            }

            EmptyHintText.IsVisible = vm.PluginService.Plugins.Count == 0;
        }
    }
}
