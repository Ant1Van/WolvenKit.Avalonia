using System;
using Avalonia;
using Avalonia.Controls;

namespace WolvenKit.App.Extensions;

public static class AvaloniaThicknessExtensions
{
    public static Thickness Mul(this Thickness thickness, double factor) =>
        new(thickness.Left * factor, thickness.Top * factor, thickness.Right * factor, thickness.Bottom * factor);

    public static Thickness Round(this Thickness thickness) =>
        new(Math.Round(thickness.Left), Math.Round(thickness.Top), Math.Round(thickness.Right), Math.Round(thickness.Bottom));

    public static Rect Mul(this Rect rect, double factor) =>
        new(rect.X * factor, rect.Y * factor, rect.Width * factor, rect.Height * factor);

    public static Rect Round(this Rect rect) =>
        new(Math.Round(rect.X), Math.Round(rect.Y), Math.Round(rect.Width), Math.Round(rect.Height));

    public static CornerRadius Mul(this CornerRadius radius, double factor) =>
        new(radius.TopLeft * factor, radius.TopRight * factor, radius.BottomRight * factor, radius.BottomLeft * factor);

    public static CornerRadius Round(this CornerRadius radius) =>
        new(Math.Round(radius.TopLeft), Math.Round(radius.TopRight), Math.Round(radius.BottomRight), Math.Round(radius.BottomLeft));

    public static GridLength Mul(this GridLength length, double factor) =>
        new(length.Value * factor, length.GridUnitType);

    public static GridLength Round(this GridLength length) =>
        new(Math.Round(length.Value), length.GridUnitType);
}
