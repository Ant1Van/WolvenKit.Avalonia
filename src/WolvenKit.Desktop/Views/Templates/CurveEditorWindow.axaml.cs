using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.RED4.Types;
using Point = Avalonia.Point;
using Rect = Avalonia.Rect;
using Window = Avalonia.Controls.Window;

namespace WolvenKit.Desktop.Views.Templates;

public partial class CurveEditorWindow : Window
{
    private readonly ChunkViewModel _chunk;
    private readonly IRedLegacySingleChannelCurve? _curve;
    private readonly CurvePlotCanvas _canvas;
    private int _selectedIndex = -1;
    private bool _updatingUi;

    public CurveEditorWindow() : this(null!)
    {
    }

    public CurveEditorWindow(ChunkViewModel? chunk)
    {
        InitializeComponent();

        _chunk = chunk!;
        _curve = chunk?.ResolvedData as IRedLegacySingleChannelCurve;
        Title = chunk is not null ? $"Curve Editor — {chunk.Name} ({chunk.Type})" : "Curve Editor";

        _canvas = new CurvePlotCanvas();
        _canvas.PointSelected += idx => SelectPoint(idx);
        _canvas.PointMoved += OnCanvasPointMoved;
        _canvas.PointAdded += OnCanvasPointAdded;
        CanvasHost.Children.Add(_canvas);

        InterpolationCombo.ItemsSource = Enum.GetValues<Enums.EInterpolationType>();
        LinkTypeCombo.ItemsSource = Enum.GetValues<Enums.ESegmentsLinkType>();

        if (_curve is not null)
        {
            _updatingUi = true;
            InterpolationCombo.SelectedItem = _curve.InterpolationType;
            LinkTypeCombo.SelectedItem = _curve.LinkType;
            _updatingUi = false;
        }

        RefreshCurveDisplay();
    }

    private void RefreshCurveDisplay()
    {
        if (_curve is null)
        {
            CurveSummaryText.Text = "Not a supported curve.";
            return;
        }

        var pts = ExtractPoints();
        CurveSummaryText.Text = $"{pts.Count} points · {_curve.RedElementType}";

        _updatingUi = true;
        try
        {
            PointsList.ItemsSource = pts
                .Select((p, idx) => $"[{idx}] X: {p.X:0.####}  Y: {p.Y:0.####}")
                .ToList();
            if (_selectedIndex >= pts.Count)
            {
                _selectedIndex = pts.Count - 1;
            }

            PointsList.SelectedIndex = _selectedIndex;
            DeletePointBtn.IsEnabled = _selectedIndex >= 0 && pts.Count > 1;
            UpdateNumericBoxes(pts);
        }
        finally
        {
            _updatingUi = false;
        }

        _canvas.SetCurve(pts, _curve.InterpolationType, _selectedIndex);
    }

    private List<(double X, double Y)> ExtractPoints()
    {
        var list = new List<(double X, double Y)>();
        if (_curve is null)
        {
            return list;
        }

        foreach (var pt in _curve)
        {
            var x = (double)(float)pt.GetPoint();
            var y = ExtractNumericValue(pt.GetValue());
            list.Add((x, y));
        }

        return list;
    }

    private static double ExtractNumericValue(IRedType? value) => value switch
    {
        CFloat f => (float)f,
        CDouble d => (double)d,
        CInt32 i32 => (int)i32,
        CUInt32 u32 => (uint)u32,
        CInt16 i16 => (short)i16,
        CUInt16 u16 => (ushort)u16,
        CInt8 i8 => (sbyte)i8,
        CUInt8 u8 => (byte)u8,
        HDRColor hdr => (float)hdr.Red,
        CColor col => col.Red / 255.0,
        _ => 0.0,
    };

    private static object? ConvertToElementValue(Type elementType, double y)
    {
        if (elementType == typeof(CFloat)) return (CFloat)(float)y;
        if (elementType == typeof(CDouble)) return (CDouble)y;
        if (elementType == typeof(CInt32)) return (CInt32)(int)Math.Round(y);
        if (elementType == typeof(CUInt32)) return (CUInt32)(uint)Math.Max(0, Math.Round(y));
        if (elementType == typeof(CInt16)) return (CInt16)(short)Math.Round(y);
        if (elementType == typeof(CUInt16)) return (CUInt16)(ushort)Math.Max(0, Math.Round(y));
        if (elementType == typeof(CInt8)) return (CInt8)(sbyte)Math.Clamp(Math.Round(y), sbyte.MinValue, sbyte.MaxValue);
        if (elementType == typeof(CUInt8)) return (CUInt8)(byte)Math.Clamp(Math.Round(y), byte.MinValue, byte.MaxValue);
        return null;
    }

    private void UpdateNumericBoxes(List<(double X, double Y)> pts)
    {
        if (_selectedIndex >= 0 && _selectedIndex < pts.Count)
        {
            PointXBox.IsEnabled = true;
            PointYBox.IsEnabled = true;
            PointXBox.Text = pts[_selectedIndex].X.ToString("0.####", CultureInfo.InvariantCulture);
            PointYBox.Text = pts[_selectedIndex].Y.ToString("0.####", CultureInfo.InvariantCulture);
        }
        else
        {
            PointXBox.IsEnabled = false;
            PointYBox.IsEnabled = false;
            PointXBox.Text = string.Empty;
            PointYBox.Text = string.Empty;
        }
    }

    private void SelectPoint(int index)
    {
        _selectedIndex = index;
        RefreshCurveDisplay();
    }

    private void OnPointSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        _selectedIndex = PointsList.SelectedIndex;
        RefreshCurveDisplay();
    }

    private void OnCanvasPointMoved(int index, double x, double y)
    {
        if (_curve is null || index < 0 || index >= _curve.Count)
        {
            return;
        }

        var pt = _curve[index];
        pt.SetPoint((CFloat)(float)x);
        var val = ConvertToElementValue(_curve.ElementType, y);
        if (val is not null)
        {
            pt.SetValue(val);
        }

        MarkDirty();
        RefreshCurveDisplay();
    }

    private void OnCanvasPointAdded(double x, double y)
    {
        if (_curve is null)
        {
            return;
        }

        var val = ConvertToElementValue(_curve.ElementType, y) ?? System.Activator.CreateInstance(_curve.ElementType);
        if (val is null)
        {
            return;
        }

        _curve.Add((CFloat)(float)x, val);
        _selectedIndex = _curve.Count - 1;
        MarkDirty();
        RefreshCurveDisplay();
    }

    private void OnAddPointClick(object? sender, RoutedEventArgs e)
    {
        if (_curve is null)
        {
            return;
        }

        var pts = ExtractPoints();
        var nextX = pts.Count > 0 ? pts.Max(p => p.X) + 0.5 : 0.0;
        var nextY = pts.Count > 0 ? pts[^1].Y : 0.5;
        OnCanvasPointAdded(nextX, nextY);
    }

    private void OnDeletePointClick(object? sender, RoutedEventArgs e)
    {
        if (_curve is null || _selectedIndex < 0 || _selectedIndex >= _curve.Count || _curve.Count <= 1)
        {
            return;
        }

        _curve.RemoveAt(_selectedIndex);
        _selectedIndex = Math.Min(_selectedIndex, _curve.Count - 1);
        MarkDirty();
        RefreshCurveDisplay();
    }

    private void OnInterpolationChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingUi || _curve is null || InterpolationCombo.SelectedItem is not Enums.EInterpolationType interp)
        {
            return;
        }

        _curve.InterpolationType = interp;
        MarkDirty();
        RefreshCurveDisplay();
    }

    private void OnLinkTypeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingUi || _curve is null || LinkTypeCombo.SelectedItem is not Enums.ESegmentsLinkType link)
        {
            return;
        }

        _curve.LinkType = link;
        MarkDirty();
    }

    private void OnNumericBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitNumericBoxes();
            e.Handled = true;
        }
    }

    private void OnNumericBoxLostFocus(object? sender, RoutedEventArgs e) => CommitNumericBoxes();

    private void CommitNumericBoxes()
    {
        if (_updatingUi || _curve is null || _selectedIndex < 0 || _selectedIndex >= _curve.Count)
        {
            return;
        }

        if (double.TryParse(PointXBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            && double.TryParse(PointYBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
        {
            OnCanvasPointMoved(_selectedIndex, x, y);
        }
    }

    private void MarkDirty()
    {
        _chunk?.RecalculateProperties();
        _chunk?.Tab?.Parent.SetIsDirty(true);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private sealed class CurvePlotCanvas : Control
    {
        private static readonly IBrush BgBrush = Brush.Parse("#141414");
        private static readonly Pen GridPen = new(Brush.Parse("#262626"), 1);
        private static readonly Pen AxisPen = new(Brush.Parse("#4A4A4A"), 1.2);
        private static readonly Pen CurvePen = new(Brush.Parse("#52F1FF"), 2);
        private static readonly IBrush PointFill = Brush.Parse("#EBEBEB");
        private static readonly IBrush SelectedPointFill = Brush.Parse("#DF2935");
        private static readonly IBrush LabelBrush = Brush.Parse("#969696");

        private const double PadLeft = 44;
        private const double PadRight = 18;
        private const double PadTop = 18;
        private const double PadBottom = 28;

        private List<(double X, double Y)> _points = [];
        private Enums.EInterpolationType _interp = Enums.EInterpolationType.Linear;
        private int _selectedIndex = -1;
        private int _draggingIndex = -1;
        private double _minX, _maxX = 1, _minY, _maxY = 1;

        public event Action<int>? PointSelected;
        public event Action<int, double, double>? PointMoved;
        public event Action<double, double>? PointAdded;

        public void SetCurve(List<(double X, double Y)> points, Enums.EInterpolationType interp, int selectedIndex)
        {
            _points = points;
            _interp = interp;
            _selectedIndex = selectedIndex;
            ComputeBounds();
            InvalidateVisual();
        }

        private void ComputeBounds()
        {
            if (_points.Count == 0)
            {
                _minX = 0; _maxX = 1; _minY = 0; _maxY = 1;
                return;
            }

            _minX = _points.Min(p => p.X);
            _maxX = _points.Max(p => p.X);
            _minY = _points.Min(p => p.Y);
            _maxY = _points.Max(p => p.Y);

            var dx = Math.Max(0.2, _maxX - _minX);
            var dy = Math.Max(0.2, _maxY - _minY);
            _minX -= dx * 0.1;
            _maxX += dx * 0.1;
            _minY -= dy * 0.15;
            _maxY += dy * 0.15;
        }

        private Rect PlotRect => new(
            PadLeft,
            PadTop,
            Math.Max(10, Bounds.Width - PadLeft - PadRight),
            Math.Max(10, Bounds.Height - PadTop - PadBottom));

        private Point DataToScreen(double x, double y)
        {
            var r = PlotRect;
            var nx = (x - _minX) / Math.Max(1e-6, _maxX - _minX);
            var ny = (y - _minY) / Math.Max(1e-6, _maxY - _minY);
            return new Point(r.Left + (nx * r.Width), r.Bottom - (ny * r.Height));
        }

        private (double X, double Y) ScreenToData(Point pt)
        {
            var r = PlotRect;
            var nx = (pt.X - r.Left) / Math.Max(1e-6, r.Width);
            var ny = (r.Bottom - pt.Y) / Math.Max(1e-6, r.Height);
            return (_minX + (nx * (_maxX - _minX)), _minY + (ny * (_maxY - _minY)));
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            context.FillRectangle(BgBrush, new Rect(Bounds.Size));

            var r = PlotRect;
            var typeface = new Typeface("Segoe UI, SF Pro Text, sans-serif");

            // Grid lines + axis ticks
            const int gridSteps = 5;
            for (var i = 0; i <= gridSteps; i++)
            {
                var t = i / (double)gridSteps;
                var gx = r.Left + (t * r.Width);
                var gy = r.Bottom - (t * r.Height);

                context.DrawLine(GridPen, new Point(gx, r.Top), new Point(gx, r.Bottom));
                context.DrawLine(GridPen, new Point(r.Left, gy), new Point(r.Right, gy));

                var xVal = _minX + (t * (_maxX - _minX));
                var yVal = _minY + (t * (_maxY - _minY));

                var xTxt = new FormattedText(xVal.ToString("0.##", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, LabelBrush);
                context.DrawText(xTxt, new Point(gx - (xTxt.Width * 0.5), r.Bottom + 4));

                var yTxt = new FormattedText(yVal.ToString("0.##", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, LabelBrush);
                context.DrawText(yTxt, new Point(Math.Max(2, r.Left - yTxt.Width - 6), gy - (yTxt.Height * 0.5)));
            }

            context.DrawRectangle(null, AxisPen, r);

            if (_points.Count == 0)
            {
                return;
            }

            // Curve polyline
            var ordered = _points.Select((p, i) => (p.X, p.Y, Index: i)).OrderBy(p => p.X).ToList();
            if (ordered.Count >= 2)
            {
                var geom = new StreamGeometry();
                using (var ctx = geom.Open())
                {
                    var p0 = DataToScreen(ordered[0].X, ordered[0].Y);
                    ctx.BeginFigure(p0, false);

                    for (var i = 0; i < ordered.Count - 1; i++)
                    {
                        var a = DataToScreen(ordered[i].X, ordered[i].Y);
                        var b = DataToScreen(ordered[i + 1].X, ordered[i + 1].Y);

                        if (_interp == Enums.EInterpolationType.Constant)
                        {
                            ctx.LineTo(new Point(b.X, a.Y));
                            ctx.LineTo(b);
                        }
                        else if (_interp is Enums.EInterpolationType.Hermite or Enums.EInterpolationType.BezierCubic or Enums.EInterpolationType.BezierQuadratic)
                        {
                            var midX = (a.X + b.X) * 0.5;
                            ctx.CubicBezierTo(new Point(midX, a.Y), new Point(midX, b.Y), b);
                        }
                        else
                        {
                            ctx.LineTo(b);
                        }
                    }
                }

                context.DrawGeometry(null, CurvePen, geom);
            }

            // Control points
            for (var i = 0; i < _points.Count; i++)
            {
                var sp = DataToScreen(_points[i].X, _points[i].Y);
                var isSelected = i == _selectedIndex;
                var radius = isSelected ? 6.0 : 4.5;
                context.DrawEllipse(isSelected ? SelectedPointFill : PointFill, new Pen(Brushes.Black, 1.2), sp, radius, radius);
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var pt = e.GetPosition(this);
            var props = e.GetCurrentPoint(this).Properties;
            if (!props.IsLeftButtonPressed)
            {
                return;
            }

            // Hit-test existing control points
            for (var i = 0; i < _points.Count; i++)
            {
                var sp = DataToScreen(_points[i].X, _points[i].Y);
                var dx = sp.X - pt.X;
                var dy = sp.Y - pt.Y;
                var dist = Math.Sqrt((dx * dx) + (dy * dy));
                if (dist <= 10)
                {
                    _draggingIndex = i;
                    PointSelected?.Invoke(i);
                    e.Pointer.Capture(this);
                    e.Handled = true;
                    return;
                }
            }

            // Double-click on empty plot adds a point
            if (e.ClickCount == 2 && PlotRect.Contains(pt))
            {
                var (dx, dy) = ScreenToData(pt);
                PointAdded?.Invoke(dx, dy);
                e.Handled = true;
            }
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (_draggingIndex < 0)
            {
                return;
            }

            var (dx, dy) = ScreenToData(e.GetPosition(this));
            PointMoved?.Invoke(_draggingIndex, dx, dy);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            _draggingIndex = -1;
            e.Pointer.Capture(null);
        }
    }
}
