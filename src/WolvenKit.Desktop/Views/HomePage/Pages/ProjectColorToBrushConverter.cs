using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace WolvenKit.Desktop.Views.HomePage.Pages;

/// <summary>
/// Maps <see cref="WolvenKit.App.ViewModels.HomePage.Pages.WelcomePageViewModel.FancyProjectObject.ProjectColor"/>
/// to WolvenKit's exact upstream ProjectIconBackground trigger palette
/// (upstream WelcomePageView.xaml lines 110-146).
/// </summary>
public sealed class ProjectColorToBrushConverter : IValueConverter
{
    public static readonly ProjectColorToBrushConverter Instance = new();

    private static readonly IBrush s_yellow = SolidColorBrush.Parse("#FFEA0A"); // Default / "1"
    private static readonly IBrush s_cyan = SolidColorBrush.Parse("#52F1FF");   // "2"
    private static readonly IBrush s_red = SolidColorBrush.Parse("#DF2935");    // "3", "4"
    private static readonly IBrush s_purple = SolidColorBrush.Parse("#6495ED"); // "5"
    private static readonly IBrush s_tan = SolidColorBrush.Parse("#D0A467");    // "6"

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value?.ToString() switch
        {
            "1" => s_yellow,
            "2" => s_cyan,
            "3" => s_red,
            "4" => s_red,
            "5" => s_purple,
            "6" => s_tan,
            _ => s_yellow
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
