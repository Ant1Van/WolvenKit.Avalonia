using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WolvenKit.App.ViewModels.GraphEditor;

public partial class GraphCommentViewModel : ObservableObject
{
    private const double MinWidth = 180;
    private const double MinHeight = 120;
    private const double MaxWidth = 4000;
    private const double MaxHeight = 2600;
    public const string DefaultAccentColor = "#FFAAAAAA";
    public const double DefaultWidth = 360;
    public const double DefaultHeight = 220;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    [ObservableProperty]
    private int _zIndex = -1000;

    public double MaximumWidth => MaxWidth;

    public double MaximumHeight => MaxHeight;

    [ObservableProperty]
    private string _text = "Comment";

    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    private string _accentColor = DefaultAccentColor;

    [ObservableProperty]
    private Point _location;

    private double _width = DefaultWidth;
    public double Width
    {
        get => _width;
        set => SetProperty(ref _width, ClampDimension(value, MinWidth, MaxWidth));
    }

    private double _height = DefaultHeight;
    public double Height
    {
        get => _height;
        set => SetProperty(ref _height, ClampDimension(value, MinHeight, MaxHeight));
    }

    public Size Size
    {
        get => new(Width, Height);
        set { }
    }

    public IBrush BorderBrush => CreateBrush(AccentColor, 0xFF);

    public IBrush HeaderBrush => CreateBrush(AccentColor, 0xDD);

    public IBrush BackgroundBrush => CreateBrush(AccentColor, 0x22);

    public void ResetSize()
    {
        Width = DefaultWidth;
        Height = DefaultHeight;
    }

    private static double ClampDimension(double value, double min, double max)
    {
        if (double.IsNaN(value))
        {
            return min;
        }

        if (double.IsInfinity(value))
        {
            return max;
        }

        return Math.Clamp(value, min, max);
    }

    partial void OnAccentColorChanged(string value)
    {
        OnPropertyChanged(nameof(BorderBrush));
        OnPropertyChanged(nameof(HeaderBrush));
        OnPropertyChanged(nameof(BackgroundBrush));
    }

    private static IBrush CreateBrush(string colorValue, byte alpha)
    {
        var parsed = ParseColor(colorValue);
        var color = Color.FromArgb(alpha, parsed.R, parsed.G, parsed.B);
        return new ImmutableSolidColorBrush(color);
    }

    private static Color ParseColor(string colorValue)
    {
        if (Color.TryParse(colorValue, out var color))
        {
            return color;
        }

        return Colors.Gold;
    }
}
