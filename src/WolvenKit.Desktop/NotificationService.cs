using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Notifications;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WolvenKit.Common.Services;

namespace WolvenKit.Desktop;

internal sealed class NotificationService : INotificationService
{
    private Window? ownerWindow;
    private WindowNotificationManager? notifications;

    public bool IsShowNotificationsEnabled { get; set; } = true;
    public ENotificationCategory NotificationCategory { get; set; } = ENotificationCategory.App;

    public void Error(string message, bool staysOpen = false) => Show(message, ENotificationType.Error, staysOpen);
    public void Fatal(string message, bool staysOpen = false) => Show(message, ENotificationType.Fatal, staysOpen);
    public void Info(string message, bool staysOpen = false) => Show(message, ENotificationType.Info, staysOpen);
    public void Success(string message, bool staysOpen = false) => Show(message, ENotificationType.Success, staysOpen);
    public void Warning(string message, bool staysOpen = false) => Show(message, ENotificationType.Warning, staysOpen);

    public void ShowAppNotification(string message, ENotificationType type, bool staysOpen = false) =>
        Show(message, type, staysOpen);

    public void ShowDesktopNotification(string message, ENotificationType type, bool staysOpen = false) =>
        Show(message, type, staysOpen);

    public void ShowNotification(string message, ENotificationType type, ENotificationCategory category) =>
        Show(message, type, false);

    private void Show(string message, ENotificationType type, bool staysOpen)
    {
        if (!IsShowNotificationsEnabled)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (MainWindow() is not { } window)
                return;

            if (!ReferenceEquals(ownerWindow, window) || notifications is null)
            {
                ownerWindow = window;
                notifications = new WindowNotificationManager(window)
                {
                    Position = NotificationPosition.BottomRight,
                    MaxItems = 4,
                    Margin = new Thickness(0, 0, 12, 32),
                };
            }

            var appearance = type switch
            {
                ENotificationType.Success => NotificationType.Success,
                ENotificationType.Info => NotificationType.Information,
                ENotificationType.Warning => NotificationType.Warning,
                ENotificationType.Error or ENotificationType.Fatal => NotificationType.Error,
                _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
            };
            notifications.Show(new Notification("WolvenKit", message, appearance,
                staysOpen ? TimeSpan.Zero : TimeSpan.FromSeconds(5)));
        });
    }

    public void AskInApp(string message, Func<bool, bool> func) => Ask(message, func);

    public void AskInDesktop(string message, Func<bool, bool> func) => Ask(message, func);

    public void Ask(string message, Func<bool, bool> isConfirmedFunc)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            if (MainWindow() is not { } owner)
                return;

            var dialog = new Window
            {
                Title = "WolvenKit",
                SizeToContent = SizeToContent.WidthAndHeight,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Brush.Parse("#252525"),
                Foreground = Brush.Parse("#EBEBEB"),
            };

            var confirm = new Button { Content = "Yes", IsDefault = true, MinWidth = 76 };
            confirm.Classes.Add("wk-accent");
            var cancel = new Button { Content = "No", IsCancel = true, MinWidth = 76 };
            confirm.Click += (_, _) => dialog.Close(true);
            cancel.Click += (_, _) => dialog.Close(false);

            dialog.Content = new StackPanel
            {
                Margin = new Thickness(18),
                Spacing = 14,
                Children =
                {
                    new TextBlock
                    {
                        Text = message,
                        TextWrapping = TextWrapping.Wrap,
                        MaxWidth = 460,
                        Foreground = Brush.Parse("#EBEBEB"),
                    },
                    new StackPanel
                    {
                        Spacing = 8,
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Children = { cancel, confirm }
                    }
                }
            };
            _ = isConfirmedFunc(await dialog.ShowDialog<bool>(owner));
        });
    }

    private static Window? MainWindow() =>
        (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
}
