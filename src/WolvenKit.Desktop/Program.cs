using Avalonia;
using Microsoft.Extensions.Hosting;
using WolvenKit.App.Services;
namespace WolvenKit.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            WriteCrashLog("UnhandledException", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
            WriteCrashLog("UnobservedTaskException", e.Exception);

        try
        {
            return RunDesktop(args);
        }
        catch (Exception ex)
        {
            WriteCrashLog("Main", ex);
            throw;
        }
    }

    private static void WriteCrashLog(string source, Exception? ex)
    {
        try
        {
            var logsDir = ISettingsManager.GetLogsDir();
            var crashPath = Path.Combine(logsDir, "crash.log");
            var entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{source}] {ex}{Environment.NewLine}{Environment.NewLine}";
            File.AppendAllText(crashPath, entry);
            Console.Error.WriteLine(entry);
        }
        catch
        {
            // Never throw while reporting a crash.
        }
    }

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
