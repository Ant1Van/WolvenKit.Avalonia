using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using WolvenKit.RED4.Types;

namespace WolvenKit.Desktop.Views.Tools;

public partial class RedColorPicker : UserControl
{
    public static readonly StyledProperty<bool> IsHdrModeProperty =
        AvaloniaProperty.Register<RedColorPicker, bool>(nameof(IsHdrMode));

    public static readonly StyledProperty<bool> ShowAlphaProperty =
        AvaloniaProperty.Register<RedColorPicker, bool>(nameof(ShowAlpha), defaultValue: true);

    public static readonly StyledProperty<float> ExposureProperty =
        AvaloniaProperty.Register<RedColorPicker, float>(nameof(Exposure));

    public const float MinExposure = -4.0f;
    public const float MaxExposure = 8.0f;

    private bool _updating;
    private float _hdrR = 1f;
    private float _hdrG = 1f;
    private float _hdrB = 1f;
    private float _hdrA = 1f;

    static RedColorPicker()
    {
        IsHdrModeProperty.Changed.AddClassHandler<RedColorPicker>((x, e) =>
            x.OnIsHdrModeChanged(e.GetNewValue<bool>()));
        ShowAlphaProperty.Changed.AddClassHandler<RedColorPicker>((x, e) =>
            x.OnShowAlphaChanged(e.GetNewValue<bool>()));
        ExposureProperty.Changed.AddClassHandler<RedColorPicker>((x, e) =>
            x.OnExposurePropertyChanged(e.GetNewValue<float>()));
    }

    public RedColorPicker()
    {
        InitializeComponent();

        ColorViewControl.ColorChanged += OnColorViewColorChanged;
        ExposureSlider.PropertyChanged += OnExposureSliderPropertyChanged;

        WireLinearBox(LinearRBox, v => _hdrR = v);
        WireLinearBox(LinearGBox, v => _hdrG = v);
        WireLinearBox(LinearBBox, v => _hdrB = v);
        WireLinearBox(LinearABox, v => _hdrA = Math.Clamp(v, 0f, 1f));
    }

    public bool IsHdrMode
    {
        get => GetValue(IsHdrModeProperty);
        set => SetValue(IsHdrModeProperty, value);
    }

    public bool ShowAlpha
    {
        get => GetValue(ShowAlphaProperty);
        set => SetValue(ShowAlphaProperty, value);
    }

    public float Exposure
    {
        get => GetValue(ExposureProperty);
        set => SetValue(ExposureProperty, Math.Clamp(value, MinExposure, MaxExposure));
    }

    public event EventHandler<CColor>? CColorChanged;
    public event EventHandler<HDRColor>? HdrColorChanged;

    /// <summary>
    /// Decomposes a linear HDR color into an SDR base color [0..255] plus an exposure (EV) value,
    /// such that <see cref="ComposeHdrColor"/> reproduces the original linear RGB within 8-bit quantization.
    /// </summary>
    public static (Color BaseColor, float Exposure) DecomposeHdrColor(float red, float green, float blue, float alpha)
    {
        var r = float.IsFinite(red) ? MathF.Max(0f, red) : 0f;
        var g = float.IsFinite(green) ? MathF.Max(0f, green) : 0f;
        var b = float.IsFinite(blue) ? MathF.Max(0f, blue) : 0f;
        var a = float.IsFinite(alpha) ? Math.Clamp(alpha, 0f, 1f) : 1f;

        var maxRgb = MathF.Max(MathF.Max(r, g), b);
        float exposure;
        float scale;

        if (maxRgb > 1.0f)
        {
            exposure = Math.Clamp(MathF.Log2(maxRgb), MinExposure, MaxExposure);
            scale = MathF.Pow(2f, exposure);
        }
        else
        {
            exposure = 0f;
            scale = 1f;
        }

        static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

        var baseColor = Color.FromArgb(
            ToByte(a),
            ToByte(r / scale),
            ToByte(g / scale),
            ToByte(b / scale));

        return (baseColor, exposure);
    }

    /// <summary>
    /// Composes a linear HDR RGBA tuple from an SDR base color and an exposure (EV) value.
    /// </summary>
    public static (float Red, float Green, float Blue, float Alpha) ComposeHdrColor(Color baseColor, float exposure)
    {
        var clampedEv = float.IsFinite(exposure) ? Math.Clamp(exposure, MinExposure, MaxExposure) : 0f;
        var scale = MathF.Pow(2f, clampedEv);
        return (
            (baseColor.R / 255f) * scale,
            (baseColor.G / 255f) * scale,
            (baseColor.B / 255f) * scale,
            baseColor.A / 255f);
    }

    public static Color ToAvaloniaColor(CColor color) =>
        Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);

    public static CColor ToCColor(Color color) =>
        new() { Red = color.R, Green = color.G, Blue = color.B, Alpha = color.A };

    public void SetCColor(CColor color)
    {
        _updating = true;
        try
        {
            IsHdrMode = false;
            var avColor = ToAvaloniaColor(color);
            ColorViewControl.Color = avColor;
            ColorFillBorder.Background = new SolidColorBrush(avColor);
            ToolTip.SetTip(SwatchBorder, $"RGBA({color.Red}, {color.Green}, {color.Blue}, {color.Alpha})");
        }
        finally
        {
            _updating = false;
        }
    }

    public void SetHdrColor(HDRColor hdr)
    {
        SetHdrValues(hdr.Red, hdr.Green, hdr.Blue, hdr.Alpha);
    }

    public void SetHdrValues(float red, float green, float blue, float alpha)
    {
        _updating = true;
        try
        {
            IsHdrMode = true;
            _hdrR = red;
            _hdrG = green;
            _hdrB = blue;
            _hdrA = alpha;

            var (baseColor, ev) = DecomposeHdrColor(red, green, blue, alpha);
            Exposure = ev;
            ExposureSlider.Value = ev;
            ColorViewControl.Color = baseColor;
            UpdateHdrVisuals();
        }
        finally
        {
            _updating = false;
        }
    }

    private void OnIsHdrModeChanged(bool isHdr)
    {
        HdrSection.IsVisible = isHdr;
    }

    private void OnShowAlphaChanged(bool showAlpha)
    {
        ColorViewControl.IsAlphaEnabled = showAlpha;
        ColorViewControl.IsAlphaVisible = showAlpha;
    }

    private void OnExposurePropertyChanged(float newEv)
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        try
        {
            ExposureSlider.Value = newEv;
            RecomputeLinearFromPickerAndExposure();
        }
        finally
        {
            _updating = false;
        }

        RaiseColorChanged();
    }

    private void OnColorViewColorChanged(object? sender, ColorChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        try
        {
            if (IsHdrMode)
            {
                RecomputeLinearFromPickerAndExposure();
            }
            else
            {
                var c = e.NewColor;
                ColorFillBorder.Background = new SolidColorBrush(c);
                ToolTip.SetTip(SwatchBorder, $"RGBA({c.R}, {c.G}, {c.B}, {c.A})");
            }
        }
        finally
        {
            _updating = false;
        }

        RaiseColorChanged();
    }

    private void OnExposureSliderPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != Slider.ValueProperty || _updating || !IsHdrMode)
        {
            return;
        }

        _updating = true;
        try
        {
            Exposure = (float)ExposureSlider.Value;
            RecomputeLinearFromPickerAndExposure();
        }
        finally
        {
            _updating = false;
        }

        RaiseColorChanged();
    }

    private void OnResetExposureClick(object? sender, RoutedEventArgs e)
    {
        if (!IsHdrMode)
        {
            return;
        }

        _updating = true;
        try
        {
            Exposure = 0f;
            ExposureSlider.Value = 0.0;
            RecomputeLinearFromPickerAndExposure();
        }
        finally
        {
            _updating = false;
        }

        RaiseColorChanged();
    }

    private void WireLinearBox(TextBox box, Action<float> setter)
    {
        box.LostFocus += (_, _) => CommitLinearBox(box, setter);
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                CommitLinearBox(box, setter);
                e.Handled = true;
            }
        };
    }

    private void CommitLinearBox(TextBox box, Action<float> setter)
    {
        if (_updating || !IsHdrMode)
        {
            return;
        }

        if (!float.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            !float.IsFinite(parsed))
        {
            UpdateHdrVisuals();
            return;
        }

        _updating = true;
        try
        {
            setter(MathF.Max(0f, parsed));
            var (baseColor, ev) = DecomposeHdrColor(_hdrR, _hdrG, _hdrB, _hdrA);
            Exposure = ev;
            ExposureSlider.Value = ev;
            ColorViewControl.Color = baseColor;
            UpdateHdrVisuals();
        }
        finally
        {
            _updating = false;
        }

        RaiseColorChanged();
    }

    private void RecomputeLinearFromPickerAndExposure()
    {
        var (r, g, b, a) = ComposeHdrColor(ColorViewControl.Color, Exposure);
        _hdrR = r;
        _hdrG = g;
        _hdrB = b;
        _hdrA = a;
        UpdateHdrVisuals();
    }

    private void UpdateHdrVisuals()
    {
        static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

        var previewColor = Color.FromArgb(255, ToByte(_hdrR), ToByte(_hdrG), ToByte(_hdrB));
        ColorFillBorder.Background = new SolidColorBrush(previewColor);

        var scale = MathF.Pow(2f, Exposure);
        var sign = Exposure >= 0f ? "+" : "";
        ExposureReadoutText.Text = $"{sign}{Exposure:0.00} EV ({scale:0.00}×)";

        LinearRBox.Text = _hdrR.ToString("0.###", CultureInfo.InvariantCulture);
        LinearGBox.Text = _hdrG.ToString("0.###", CultureInfo.InvariantCulture);
        LinearBBox.Text = _hdrB.ToString("0.###", CultureInfo.InvariantCulture);
        LinearABox.Text = _hdrA.ToString("0.###", CultureInfo.InvariantCulture);

        ToolTip.SetTip(
            SwatchBorder,
            $"HDR RGBA({_hdrR:0.###}, {_hdrG:0.###}, {_hdrB:0.###}, {_hdrA:0.###}) · {sign}{Exposure:0.00} EV");
    }

    private void RaiseColorChanged()
    {
        if (IsHdrMode)
        {
            HdrColorChanged?.Invoke(this, new HDRColor
            {
                Red = _hdrR,
                Green = _hdrG,
                Blue = _hdrB,
                Alpha = _hdrA
            });
        }
        else
        {
            CColorChanged?.Invoke(this, ToCColor(ColorViewControl.Color));
        }
    }
}
