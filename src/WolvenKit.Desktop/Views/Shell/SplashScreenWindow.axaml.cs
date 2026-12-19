using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;

namespace WolvenKit.Desktop.Views.Shell;

public partial class SplashScreenWindow : Window
{
    private readonly Stopwatch _shownStopwatch = Stopwatch.StartNew();

    public SplashScreenWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Ensures the splash screen stays visible for at least <paramref name="minDisplayMs"/>,
    /// then smoothly fades out and closes.
    /// </summary>
    public async Task FadeOutAndCloseAsync(int minDisplayMs = 650, int fadeDurationMs = 220)
    {
        var remaining = minDisplayMs - (int)_shownStopwatch.ElapsedMilliseconds;
        if (remaining > 0)
        {
            await Task.Delay(remaining);
        }

        const int steps = 12;
        var stepDelay = Math.Max(10, fadeDurationMs / steps);
        for (var i = steps - 1; i >= 0; i--)
        {
            var opacity = (double)i / steps;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (IsVisible)
                {
                    Opacity = opacity;
                }
            });
            await Task.Delay(stepDelay);
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (IsVisible)
            {
                Close();
            }
        });
    }
}
