using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WolvenKit.App.Helpers;
using WolvenKit.App.Interaction;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Core.Services;

namespace WolvenKit.Desktop.Views.Tools;

public sealed class LogLevelToBrushConverter : IValueConverter
{
    public static readonly LogLevelToBrushConverter Instance = new();

    private static readonly IBrush s_defaultBrush = Brushes.LightGray;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not AppLogLevel level)
        {
            return s_defaultBrush;
        }

        var key = level switch
        {
            AppLogLevel.Error => "WolvenKitRed",
            AppLogLevel.Warning => "WolvenKitYellow",
            AppLogLevel.Success => "WolvenKitGreen",
            AppLogLevel.Debug => "WolvenKitPurple",
            _ => null,
        };

        if (key is not null &&
            Avalonia.Application.Current?.TryFindResource(key, out var res) == true &&
            res is IBrush brush)
        {
            return brush;
        }

        return s_defaultBrush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public partial class LogView : UserControl
{
    private LogViewModel? _vm;
    private bool _autoscroll = true;

    public LogView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        DetachViewModel();

        if (DataContext is not LogViewModel vm)
        {
            return;
        }

        _vm = vm;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.Entries.CollectionChanged += OnEntriesCollectionChanged;
        UpdateFilterButtonOpacities();
    }

    private void DetachViewModel()
    {
        if (_vm is null)
        {
            return;
        }

        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.Entries.CollectionChanged -= OnEntriesCollectionChanged;
        _vm = null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LogViewModel.FilterByLevel))
        {
            Dispatcher.UIThread.Post(UpdateFilterButtonOpacities);
        }
    }

    private void OnEntriesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_autoscroll && e.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Reset)
        {
            Dispatcher.UIThread.Post(() => LogScrollViewer.ScrollToEnd(), DispatcherPriority.Background);
        }
    }

    private void UpdateFilterButtonOpacities()
    {
        var levels = _vm?.FilterByLevel;
        if (levels is null || levels.Length < 5)
        {
            return;
        }

        FilterDebugButton.Opacity = levels[0] ? 1.0 : 0.33;
        FilterInfoButton.Opacity = levels[1] ? 1.0 : 0.33;
        FilterSuccessButton.Opacity = levels[2] ? 1.0 : 0.33;
        FilterWarningButton.Opacity = levels[3] ? 1.0 : 0.33;
        FilterErrorButton.Opacity = levels[4] ? 1.0 : 0.33;
    }

    private void OnAutoScrollChanged(object? sender, RoutedEventArgs e)
    {
        _autoscroll = AutoScrollToggle.IsChecked == true;
        ToolTip.SetTip(AutoScrollToggle, _autoscroll ? "Disable autoscroll" : "Enable autoscroll");
    }

    private void OnScrollToBottomClick(object? sender, RoutedEventArgs e) =>
        LogScrollViewer.ScrollToEnd();

    private void OnCopyLineClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string line })
        {
            Interactions.SetClipboardText($"```{line}```");
        }
    }

    private void OnMoreInfoClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Uri uri })
        {
            _ = TopLevel.GetTopLevel(this)?.Launcher.LaunchUriAsync(uri);
        }
    }

    private void OnOpenLogFolderClick(object? sender, RoutedEventArgs e)
    {
        var logsDir = ISettingsManager.GetLogsDir();
        if (!ModifierViewStateService.IsShiftBeingHeld)
        {
            Commonfunctions.ShowFolderInExplorer(logsDir);
            return;
        }

        if (Directory.Exists(logsDir))
        {
            var latest = new DirectoryInfo(logsDir)
                .GetFiles("*.txt")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault();

            if (latest is not null)
            {
                Commonfunctions.ShowFileInExplorer(latest.FullName);
                return;
            }
        }

        Commonfunctions.ShowFolderInExplorer(logsDir);
    }

    private void LogView_OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        const double breakpoint = 504.0;
        var width = e.NewSize.Width;

        if (width > breakpoint && LogLevelFilter.Orientation != Orientation.Horizontal)
        {
            LogPanelButtons.Children.Remove(LogLevelFilter);
            if (!LogViewHeader.Children.Contains(LogLevelFilter))
            {
                LogViewHeader.Children.Add(LogLevelFilter);
            }

            Grid.SetColumn(LogLevelFilter, 0);
            LogLevelFilter.HorizontalAlignment = HorizontalAlignment.Left;
            LogLevelFilter.VerticalAlignment = VerticalAlignment.Center;
            LogLevelFilter.Orientation = Orientation.Horizontal;
            UpdateFilterMargins(new Thickness(0, 0, 4, 0));
        }
        else if (width > 0 && width <= breakpoint && LogLevelFilter.Orientation != Orientation.Vertical)
        {
            LogViewHeader.Children.Remove(LogLevelFilter);
            if (!LogPanelButtons.Children.Contains(LogLevelFilter))
            {
                LogPanelButtons.Children.Add(LogLevelFilter);
            }

            LogLevelFilter.HorizontalAlignment = HorizontalAlignment.Center;
            LogLevelFilter.VerticalAlignment = VerticalAlignment.Top;
            LogLevelFilter.Orientation = Orientation.Vertical;
            UpdateFilterMargins(new Thickness(0, 4, 0, 0));
        }
    }

    private void UpdateFilterMargins(Thickness margin)
    {
        foreach (var child in LogLevelFilter.Children.OfType<Button>())
        {
            child.Margin = margin;
        }
    }
}
