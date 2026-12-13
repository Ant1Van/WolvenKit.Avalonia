using Avalonia;
using Microsoft.Extensions.Hosting;
namespace WolvenKit.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args) => RunDesktop(args);
    private static int RunDesktop(string[] args)
    {
        using var host = GenericHost.CreateHostBuilder(args).Build();
        return Build(host.Services).LogToTrace().StartWithClassicDesktopLifetime(args);
    }

    private static AppBuilder Build(IServiceProvider services)
    {
        var builder = AppBuilder.Configure(() => new App(services)).UseSkia().UseHarfBuzz();
#if WK_MACOS
        return builder.UseAvaloniaNative();
#elif WK_WINDOWS
        return builder.UseWin32();
#else
        return builder.UseX11();
#endif
    }
}
