using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Splat.Microsoft.Extensions.DependencyInjection;
using System.Runtime.InteropServices;
using WolvenKit.App.Services;
using WolvenKit.Codec;
using WolvenKit.Common.Services;
using WolvenKit.Core.Compression;
using WolvenKit.Desktop.Views.Shell;
namespace WolvenKit.Desktop;

public partial class App(IServiceProvider services) : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        {
            lifetime.ShutdownMode = ShutdownMode.OnMainWindowClose;

            var splash = new SplashScreenWindow();
            splash.Show();

            Dispatcher.UIThread.Post(() => InitializeMainWindow(lifetime, splash), DispatcherPriority.Background);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void InitializeMainWindow(IClassicDesktopStyleApplicationLifetime lifetime, SplashScreenWindow splash)
    {
        try
        {
            services.UseMicrosoftDependencyResolver();
            InitializeReaderCodec();

            var mainWindow = services.GetRequiredService<MainView>();
            lifetime.MainWindow = mainWindow;

            if (services.GetRequiredService<IHashService>() is HashServiceExt hashService)
                hashService.LoadGlobalCache();

            StartDeferredServiceLoad();

            mainWindow.Show();
            _ = splash.FadeOutAndCloseAsync();
        }
        catch
        {
            splash.Close();
            throw;
        }
    }

    private void InitializeReaderCodec()
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 &&
            (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()))
            NativeCodecBackendFactory.CreateCurrent().EnsureInstalled();

        var settings = services.GetRequiredService<ISettingsManager>();
        if (settings.IsHealthy() && !Oodle.Load(settings.GetRED4OodleDll()))
            throw new InvalidOperationException("Failed to load the Oodle library.");
    }

    private void StartDeferredServiceLoad()
    {
        var cruidService = services.GetRequiredService<CRUIDService>();
        var hashService = services.GetRequiredService<IHashService>();
        var thread = new Thread(() =>
        {
            cruidService.Load();
            hashService.Load();
            if (Environment.GetEnvironmentVariable("WK_ASSET_BROWSER_PROFILE") == "1")
                Console.Error.WriteLine("WolvenKit.DeferredServiceLoad complete");
        })
        {
            Name = "WolvenKit.DeferredServiceLoad",
            Priority = ThreadPriority.BelowNormal,
            IsBackground = true
        };

        thread.Start();
    }
}
