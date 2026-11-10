using Avalonia;
namespace WolvenKit.Desktop;

internal static class Program
{
    [STAThread] public static void Main(string[] args) => Build().LogToTrace().StartWithClassicDesktopLifetime(args);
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
