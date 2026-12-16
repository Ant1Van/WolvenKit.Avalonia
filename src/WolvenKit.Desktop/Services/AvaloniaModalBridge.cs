using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace WolvenKit.Desktop.Services;

/// <summary>
/// Deadlock-free synchronous modal bridge for <see cref="WolvenKit.App.Interaction.Interactions"/>
/// using Avalonia 12's <see cref="DispatcherFrame"/> nested message loop on the UI thread.
/// </summary>
public static class AvaloniaModalBridge
{
    public static Window? GetOwnerWindow(Window? preferredOwner = null)
    {
        if (preferredOwner is { IsVisible: true })
        {
            return preferredOwner;
        }

        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            foreach (var win in desktop.Windows)
            {
                if (win.IsActive && win.IsVisible)
                {
                    return win;
                }
            }

            if (desktop.MainWindow is not null)
            {
                return desktop.MainWindow;
            }
        }

        return preferredOwner;
    }

    public static T RunSync<T>(Func<Window?, Task<T>> showAsync, T fallback = default!, Window? preferredOwner = null)
    {
        if (Avalonia.Application.Current is null)
        {
            return fallback;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            return RunNestedFrameOnUiThread(showAsync, fallback, preferredOwner);
        }

        return Dispatcher.UIThread.InvokeAsync(() => showAsync(GetOwnerWindow(preferredOwner)))
            .GetAwaiter()
            .GetResult();
    }

    public static void RunSync(Func<Window?, Task> actionAsync, Window? preferredOwner = null)
    {
        _ = RunSync<bool>(async owner =>
        {
            await actionAsync(owner);
            return true;
        }, fallback: false, preferredOwner: preferredOwner);
    }

    private static T RunNestedFrameOnUiThread<T>(Func<Window?, Task<T>> showAsync, T fallback, Window? preferredOwner)
    {
        var frame = new DispatcherFrame();
        var result = fallback;
        Exception? capturedException = null;

        async void Execute()
        {
            try
            {
                result = await showAsync(GetOwnerWindow(preferredOwner));
            }
            catch (Exception ex)
            {
                capturedException = ex;
            }
            finally
            {
                frame.Continue = false;
            }
        }

        Execute();
        Dispatcher.UIThread.PushFrame(frame);

        if (capturedException is not null)
        {
            throw capturedException;
        }

        return result;
    }
}
