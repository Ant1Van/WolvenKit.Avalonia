using System.Diagnostics;

namespace WolvenKit.Desktop;

public partial class MainWindow
{
    private static readonly bool ProfileAssetBrowser = Environment.GetEnvironmentVariable("WK_ASSET_BROWSER_PROFILE") == "1";

    private static int profileEvents;

    private static void TraceAssetBrowser(string detail)
    {
        if (Interlocked.Increment(ref profileEvents) > 30_000) return;
        Console.Error.WriteLine($"WK_AB {Stopwatch.GetTimestamp()} {detail}");
    }

    private async Task MeasureAssetBrowserAsync(string action, Func<Task> run, bool startup = false)
    {
        if (!ProfileAssetBrowser)
        {
            await run();
            return;
        }

        var start = Stopwatch.GetTimestamp();
        using var process = Process.GetCurrentProcess();
        var beforeWindow = startup ? DateTime.UtcNow - process.StartTime.ToUniversalTime() : TimeSpan.Zero;
        TraceAssetBrowser($"dispatch action={action}");
        await run();
        var model = Stopwatch.GetElapsedTime(start) + beforeWindow;
        RequestAnimationFrame(_ => RequestAnimationFrame(_ =>
        {
            using var current = Process.GetCurrentProcess();
            var frame = Stopwatch.GetElapsedTime(start) + beforeWindow;
            TraceAssetBrowser($"{action} model_ms={model.TotalMilliseconds:F1} frame_tick_ms={frame.TotalMilliseconds:F1} rows={viewModel.Resources.Count} row_realized={ResourceList.IsEffectivelyVisible && ResourceList.ContainerFromIndex(0) is not null} desktop_rss_mib={current.WorkingSet64 / 1048576.0:F1}");
        }));
    }
}
