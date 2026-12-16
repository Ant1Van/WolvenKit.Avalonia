using System;
using Avalonia.Threading;

namespace WolvenKit.App.Services;

public class AppIdleStateService : IDisposable
{
    private readonly DispatcherTimer? _timerTenSeconds;
    private readonly DispatcherTimer? _timerThirtySeconds;
    private readonly DispatcherTimer? _timerOneMinute;
    private readonly DispatcherTimer? _timerFiveMinutes;

    public AppIdleStateService()
    {
        if (Avalonia.Application.Current is null)
        {
            return;
        }

        _timerTenSeconds = CreateTimer(TimeSpan.FromSeconds(10), (s, e) => ThreadIdleTenSeconds?.Invoke(this, e));
        _timerThirtySeconds = CreateTimer(TimeSpan.FromSeconds(30), (s, e) => ThreadIdleThirtySeconds?.Invoke(this, e));
        _timerOneMinute = CreateTimer(TimeSpan.FromMinutes(1), (s, e) => ThreadIdleOneMinute?.Invoke(this, e));
        _timerFiveMinutes = CreateTimer(TimeSpan.FromMinutes(5), (s, e) => ThreadIdleFiveMinutes?.Invoke(this, e));

        StartTimers();
    }

    private static DispatcherTimer CreateTimer(TimeSpan interval, EventHandler tick)
    {
        var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = interval };
        timer.Tick += tick;
        return timer;
    }

    private void StartTimers()
    {
        _timerTenSeconds?.Start();
        _timerThirtySeconds?.Start();
        _timerOneMinute?.Start();
        _timerFiveMinutes?.Start();
    }

    private void StopTimers()
    {
        _timerTenSeconds?.Stop();
        _timerThirtySeconds?.Stop();
        _timerOneMinute?.Stop();
        _timerFiveMinutes?.Stop();
    }

    public void NotifyActivity()
    {
        StopTimers();
        StartTimers();
    }

    public event EventHandler? ThreadIdleTenSeconds;
    public event EventHandler? ThreadIdleThirtySeconds;
    public event EventHandler? ThreadIdleOneMinute;
    public event EventHandler? ThreadIdleFiveMinutes;

    public void Dispose() => StopTimers();
}
