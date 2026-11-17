using Avalonia;
namespace WolvenKit.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
#if WK_ENCODER_IPC
        if (OperatingSystem.IsMacOS() && args.Length > 0 && args[0].StartsWith("--kraken-", StringComparison.Ordinal))
            return MacEncoding.EncoderCommands.Run(args);
#endif
#if WK_WINDOWS_W6_DIAGNOSTIC
        try
        {
            Console.Error.WriteLine($"W6_DESKTOP_START pid={Environment.ProcessId} runtime={Environment.Version}");
            return Build().LogToTrace().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"W6_DESKTOP_ERROR {error}");
            return 1;
        }
#else
        return Build().LogToTrace().StartWithClassicDesktopLifetime(args);
#endif
    }
    private static AppBuilder Build()
    {
        var builder = AppBuilder.Configure<App>().UseSkia().UseHarfBuzz();
#if WK_MACOS
        return builder.UseAvaloniaNative();
#elif WK_WINDOWS
        return builder.UseWin32();
#else
        return builder.UseX11();
#endif
    }
}
