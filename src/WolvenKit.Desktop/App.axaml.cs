using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
namespace WolvenKit.Desktop;

public partial class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime) lifetime.MainWindow = new MainWindow(lifetime.Args?.FirstOrDefault(a => a.EndsWith(".archive", StringComparison.OrdinalIgnoreCase)));
        base.OnFrameworkInitializationCompleted();
    }
}
