using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace WolvenKit.Desktop.Views.Controls;

/// <summary>
/// 1:1 Avalonia port of upstream WolvenKit/Views/Others/ImageCanvas.xaml(.cs).
/// Zoomable, pannable 2D image canvas with transparency checkerboard and pixel-aligned Overlay host.
/// </summary>
public partial class ImageCanvas : UserControl
{
    public static readonly StyledProperty<Bitmap?> SourceProperty =
        AvaloniaProperty.Register<ImageCanvas, Bitmap?>(nameof(Source));

    public static readonly StyledProperty<object?> OverlayProperty =
        AvaloniaProperty.Register<ImageCanvas, object?>(nameof(Overlay));

    private double _zoom = 1.0;
    private double _panX;
    private double _panY;
    private bool _isPanning;
    private Point _panStart;
    private double _panStartX;
    private double _panStartY;
    private bool _needsInitialFit = true;

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public object? Overlay
    {
        get => GetValue(OverlayProperty);
        set => SetValue(OverlayProperty, value);
    }

    public double Zoom => _zoom;

    static ImageCanvas()
    {
        SourceProperty.Changed.AddClassHandler<ImageCanvas>((x, _) => x.OnSourceChanged());
        OverlayProperty.Changed.AddClassHandler<ImageCanvas>((x, e) => x.OverlayHost.Content = e.NewValue);
    }

    public ImageCanvas()
    {
        InitializeComponent();

        ViewportRoot.PointerPressed += OnViewportPointerPressed;
        ViewportRoot.PointerMoved += OnViewportPointerMoved;
        ViewportRoot.PointerReleased += OnViewportPointerReleased;
        ViewportRoot.PointerWheelChanged += OnViewportPointerWheelChanged;
        AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) =>
        {
            var factor = 1.0 + Math.Clamp(e.Delta.X, -0.5, 0.5);
            if (factor > 0.1)
                ZoomAt(e.GetPosition(ViewportRoot), factor);
            e.Handled = true;
        });

        SizeChanged += (_, _) =>
        {
            if (_needsInitialFit && Source is not null && Bounds.Width > 16 && Bounds.Height > 16)
                ResetZoomPan();
        };
    }

    private void OnSourceChanged()
    {
        SourceImage.Source = Source;
        if (Source is not null)
        {
            var w = Source.Size.Width;
            var h = Source.Size.Height;
            StageGrid.Width = w;
            StageGrid.Height = h;
            CheckerBorder.Width = w;
            CheckerBorder.Height = h;
            CheckerBorder.IsVisible = true;
            _needsInitialFit = true;
            Dispatcher.UIThread.Post(ResetZoomPan, DispatcherPriority.Loaded);
        }
        else
        {
            CheckerBorder.IsVisible = false;
            StageGrid.Width = 0;
            StageGrid.Height = 0;
        }
    }

    public void ResetZoomPan()
    {
        if (Source is null)
        {
            _zoom = 1.0;
            _panX = 0;
            _panY = 0;
            ApplyTransform();
            return;
        }

        var vw = Bounds.Width > 20 ? Bounds.Width : 600;
        var vh = Bounds.Height > 20 ? Bounds.Height : 400;
        var iw = Math.Max(1.0, Source.Size.Width);
        var ih = Math.Max(1.0, Source.Size.Height);

        _zoom = Math.Clamp(Math.Min((vw - 24) / iw, (vh - 24) / ih), 0.05, 4.0);
        _panX = (vw - iw * _zoom) / 2.0;
        _panY = (vh - ih * _zoom) / 2.0;
        _needsInitialFit = false;
        ApplyTransform();
    }

    private void ZoomAt(Point anchor, double factor)
    {
        var oldZoom = _zoom;
        _zoom = Math.Clamp(_zoom * factor, 0.05, 32.0);
        var scale = _zoom / oldZoom;
        _panX = anchor.X - (anchor.X - _panX) * scale;
        _panY = anchor.Y - (anchor.Y - _panY) * scale;
        ApplyTransform();
    }

    private void ApplyTransform()
    {
        StageGrid.RenderTransform = new TransformGroup
        {
            Children =
            {
                new ScaleTransform(_zoom, _zoom),
                new TranslateTransform(_panX, _panY)
            }
        };

        RenderOptions.SetBitmapInterpolationMode(
            SourceImage,
            _zoom >= 2.0 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality);
    }

    private void OnViewportPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint(ViewportRoot).Properties;
        if (!props.IsLeftButtonPressed && !props.IsMiddleButtonPressed)
            return;

        // Let interactive overlay elements (e.g. sprite selection boxes) click without stealing press unless middle-button
        if (props.IsLeftButtonPressed && e.Source is Visual v && IsInsideOverlayInteractive(v))
            return;

        _isPanning = true;
        _panStart = e.GetPosition(ViewportRoot);
        _panStartX = _panX;
        _panStartY = _panY;
        e.Pointer.Capture(ViewportRoot);
        e.Handled = true;
    }

    private bool IsInsideOverlayInteractive(Visual? visual)
    {
        var current = visual;
        while (current is not null && !ReferenceEquals(current, ViewportRoot))
        {
            if (current is Button or ListBoxItem)
                return true;
            current = current.Parent as Visual;
        }
        return false;
    }

    private void OnViewportPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isPanning) return;
        var pos = e.GetPosition(ViewportRoot);
        _panX = _panStartX + (pos.X - _panStart.X);
        _panY = _panStartY + (pos.Y - _panStart.Y);
        ApplyTransform();
    }

    private void OnViewportPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isPanning) return;
        _isPanning = false;
        e.Pointer.Capture(null);
    }

    private void OnViewportPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        var pos = e.GetPosition(ViewportRoot);
        var clamped = Math.Clamp(e.Delta.Y, -3.0, 3.0);
        if (Math.Abs(clamped) > 0.001)
            ZoomAt(pos, Math.Pow(1.15, clamped));
        e.Handled = true;
    }
}
