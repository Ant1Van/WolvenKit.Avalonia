using System;
using SkiaSharp;

namespace WolvenKit.App.Helpers;

public static class UIHelper
{
    private static readonly SKTypeface s_defaultTypeface =
        SKTypeface.FromFamilyName("Segoe UI")
        ?? SKTypeface.FromFamilyName("Inter")
        ?? SKTypeface.FromFamilyName("Arial")
        ?? SKTypeface.Default;

    /// <summary>
    /// Computes the horizontal text width in DIPs using SkiaSharp (cross-platform and headless-safe).
    /// </summary>
    public static int GetTextWidth(string text, double fontSize = 13)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var size = (float)Math.Max(1.0, fontSize);
        using var font = new SKFont(s_defaultTypeface, size);
        return Convert.ToInt32(Math.Ceiling(font.MeasureText(text)));
    }
}
