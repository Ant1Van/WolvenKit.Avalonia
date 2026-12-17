using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.Models.Timeline;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Timeline;

namespace WolvenKit.Desktop.Views.Timeline;

public partial class SectionTimelineView : UserControl
{
    private readonly SectionTimelineViewModel _vm;
    private readonly RulerControl _ruler;
    private readonly TimelineTracksCanvas _canvas;
    private bool _syncingControls;

    public SectionTimelineView()
    {
        InitializeComponent();

        _vm = new SectionTimelineViewModel();
        DataContext = _vm;

        _ruler = new RulerControl(_vm);
        RulerHost.Children.Add(_ruler);

        _canvas = new TimelineTracksCanvas(_vm);
        TimelineCanvasHost.Children.Add(_canvas);

        _vm.PropertyChanged += OnVmPropertyChanged;
        SizeChanged += (_, e) => _vm.ViewportWidth = Math.Max(300, e.NewSize.Width - 160);
        DetachedFromVisualTree += (_, _) => _vm.Dispose();

        SyncFromVm();
    }

    public SectionTimelineViewModel ViewModel => _vm;

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(SyncFromVm);
    }

    private void SyncFromVm()
    {
        var hasSection = _vm.HasSectionNode;
        SectionNameText.IsVisible = hasSection;
        SectionNameText.Text = hasSection ? $"— {_vm.SectionName}" : string.Empty;
        DurationPanel.IsVisible = hasSection;
        DurationText.Text = $"{_vm.SectionDuration:N0}ms ({_vm.SectionDuration / 1000.0:N2}s)";
        ExtendDurationBtn.IsVisible = _vm.IsSectionDurationTooShort;

        RulerBorder.IsVisible = hasSection;
        TrackScrollViewer.IsVisible = hasSection;
        FooterBorder.IsVisible = hasSection;
        NoSelectionPanel.IsVisible = !hasSection;

        _syncingControls = true;
        try
        {
            SnapCheckBox.IsChecked = _vm.IsSnapEnabled;
            SnapIntervalBox.IsEnabled = _vm.IsSnapEnabled;
            SnapIntervalBox.Text = _vm.SnapInterval.ToString(CultureInfo.InvariantCulture);
            ZoomSlider.Minimum = _vm.MinPixelsPerMs;
            ZoomSlider.Maximum = _vm.MaxPixelsPerMs;
            ZoomSlider.Value = Math.Clamp(_vm.PixelsPerMs, _vm.MinPixelsPerMs, _vm.MaxPixelsPerMs);
        }
        finally
        {
            _syncingControls = false;
        }

        RebuildTrackLabels();

        _canvas.Width = Math.Max(600, _vm.TimelineWidth);
        _canvas.Height = Math.Max(120, _vm.TotalTrackHeight);
        _canvas.InvalidateVisual();
        _ruler.InvalidateVisual();
    }

    private void RebuildTrackLabels()
    {
        TrackLabelsPanel.Children.Clear();
        foreach (var track in _vm.Tracks)
        {
            var height = _vm.GetTrackHeight(track);
            var rowBorder = new Border
            {
                Height = height,
                BorderBrush = Brush.Parse("#474747"),
                BorderThickness = new Thickness(0, 0, 1, 1),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Spacing = 6,
                    Children =
                    {
                        new Border
                        {
                            Width = 4,
                            Height = 20,
                            Margin = new Thickness(8, 0, 0, 0),
                            CornerRadius = new CornerRadius(2),
                            Background = track.ColorBrush,
                        },
                        new TextBlock
                        {
                            Text = track.Category,
                            FontSize = 12,
                            FontWeight = FontWeight.Medium,
                            Foreground = Brushes.White,
                            VerticalAlignment = VerticalAlignment.Center,
                        },
                        new TextBlock
                        {
                            Text = $"({track.Events.Count})",
                            FontSize = 10,
                            Foreground = Brushes.Gray,
                            VerticalAlignment = VerticalAlignment.Center,
                        },
                    },
                },
            };
            TrackLabelsPanel.Children.Add(rowBorder);
        }
    }

    private void OnTrackScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        _ruler.ScrollOffsetX = TrackScrollViewer.Offset.X;
        _ruler.InvalidateVisual();
    }

    private void OnExtendDurationClick(object? sender, RoutedEventArgs e) =>
        _vm.ExtendSectionDurationToEventsCommand.Execute(null);

    private void OnSnapChanged(object? sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        _vm.IsSnapEnabled = SnapCheckBox.IsChecked == true;
        SnapIntervalBox.IsEnabled = _vm.IsSnapEnabled;
    }

    private void OnSnapIntervalChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncingControls) return;
        if (uint.TryParse(SnapIntervalBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) && val > 0)
        {
            _vm.SnapInterval = val;
        }
    }

    private void OnZoomSliderChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_syncingControls) return;
        _vm.PixelsPerMs = e.NewValue;
    }

    private void OnZoomInClick(object? sender, RoutedEventArgs e) => _vm.ZoomInCommand.Execute(null);
    private void OnZoomOutClick(object? sender, RoutedEventArgs e) => _vm.ZoomOutCommand.Execute(null);
    private void OnZoomFitClick(object? sender, RoutedEventArgs e) => _vm.ZoomToFitCommand.Execute(null);

    private sealed class RulerControl : Control
    {
        private static readonly Pen TickPen = new(Brush.Parse("#666666"), 1);
        private static readonly Pen SectionEndPen = new(Brush.Parse("#DF2935"), 2);
        private static readonly IBrush TextBrush = Brush.Parse("#CCCCCC");
        private readonly SectionTimelineViewModel _vm;

        public double ScrollOffsetX { get; set; }

        public RulerControl(SectionTimelineViewModel vm)
        {
            _vm = vm;
            ClipToBounds = true;
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            var ppm = Math.Max(0.005, _vm.PixelsPerMs);
            var stepMs = ppm >= 0.2 ? 500u : ppm >= 0.08 ? 1000u : ppm >= 0.03 ? 2000u : 5000u;
            var typeface = new Typeface("Segoe UI, SF Pro Text, sans-serif");

            var maxMs = Math.Max(_vm.TimelineDuration, (uint)((Bounds.Width + ScrollOffsetX) / ppm));
            for (uint t = 0; t <= maxMs; t += stepMs)
            {
                var x = (t * ppm) - ScrollOffsetX;
                if (x < -40 || x > Bounds.Width + 40)
                {
                    continue;
                }

                context.DrawLine(TickPen, new Point(x, 12), new Point(x, Bounds.Height));
                var label = t >= 1000 ? $"{t / 1000.0:0.#}s" : $"{t}ms";
                var txt = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, TextBrush);
                context.DrawText(txt, new Point(x + 3, 2));
            }

            var endX = (_vm.SectionDuration * ppm) - ScrollOffsetX;
            if (endX >= 0 && endX <= Bounds.Width)
            {
                context.DrawLine(SectionEndPen, new Point(endX, 0), new Point(endX, Bounds.Height));
            }
        }
    }

    private sealed class TimelineTracksCanvas : Control
    {
        private static readonly Pen TrackLinePen = new(Brush.Parse("#363636"), 1);
        private static readonly Pen SectionEndPen = new(Brush.Parse("#DF2935"), 2);
        private static readonly Pen SelectedPen = new(Brush.Parse("#52F1FF"), 1.8);
        private static readonly IBrush BeyondSectionShade = Brush.Parse("#22DF2935");

        private readonly SectionTimelineViewModel _vm;
        private readonly List<(TimelineEvent Event, Rect Bounds)> _hitBoxes = [];

        private TimelineEvent? _selectedEvent;
        private TimelineEvent? _dragEvent;
        private bool _resizingRight;
        private bool _draggingSectionEnd;
        private Point _dragStart;
        private uint _origStart;
        private uint _origDuration;

        public TimelineTracksCanvas(SectionTimelineViewModel vm)
        {
            _vm = vm;
            ClipToBounds = true;
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            _hitBoxes.Clear();

            var ppm = Math.Max(0.005, _vm.PixelsPerMs);
            var endX = _vm.SectionDuration * ppm;

            if (endX < Bounds.Width)
            {
                context.FillRectangle(BeyondSectionShade, new Rect(endX, 0, Bounds.Width - endX, Bounds.Height));
            }

            var typeface = new Typeface("Segoe UI, SF Pro Text, sans-serif");
            var rowHeight = _vm.GetRowHeight();
            double y = 0;

            foreach (var track in _vm.Tracks)
            {
                var trackH = _vm.GetTrackHeight(track);
                context.DrawLine(TrackLinePen, new Point(0, y + trackH), new Point(Bounds.Width, y + trackH));

                foreach (var evt in track.Events)
                {
                    var ex = evt.StartTime * ppm;
                    var ew = Math.Max(14, evt.Duration * ppm);
                    var ey = y + (evt.Row * rowHeight) + 6;
                    var eh = Math.Max(22, rowHeight - 14);
                    var rect = new Rect(ex, ey, ew, eh);
                    _hitBoxes.Add((evt, rect));

                    var isSel = ReferenceEquals(evt, _selectedEvent);
                    context.DrawRectangle(track.ColorBrush, isSel ? SelectedPen : new Pen(Brushes.Black, 1), rect, 3, 3);

                    // Clip text to bar width
                    using (context.PushClip(rect.Deflate(3)))
                    {
                        var titleTxt = new FormattedText(evt.TitleLine, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 11, Brushes.White);
                        context.DrawText(titleTxt, new Point(rect.X + 4, rect.Y + 3));
                        if (!string.IsNullOrEmpty(evt.DetailsLine) && rect.Height >= 34)
                        {
                            var detailTxt = new FormattedText(evt.DetailsLine, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, Brush.Parse("#DDDDDD"));
                            context.DrawText(detailTxt, new Point(rect.X + 4, rect.Y + 18));
                        }
                    }
                }

                y += trackH;
            }

            context.DrawLine(SectionEndPen, new Point(endX, 0), new Point(endX, Bounds.Height));
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                return;
            }

            var pt = e.GetPosition(this);
            _dragStart = pt;

            // Check section duration end marker drag
            var endX = _vm.SectionDuration * Math.Max(0.005, _vm.PixelsPerMs);
            if (Math.Abs(pt.X - endX) <= 6)
            {
                _draggingSectionEnd = true;
                _origDuration = _vm.SectionDuration;
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }

            // Hit-test event bars
            for (var i = _hitBoxes.Count - 1; i >= 0; i--)
            {
                var (evt, rect) = _hitBoxes[i];
                if (rect.Contains(pt))
                {
                    _selectedEvent = evt;
                    _dragEvent = evt;
                    _resizingRight = Math.Abs(pt.X - rect.Right) <= 7;
                    _origStart = evt.StartTime;
                    _origDuration = evt.Duration;
                    NodePropertyUpdateService.RequestEventSelection(evt.EventIndex);
                    e.Pointer.Capture(this);
                    InvalidateVisual();
                    e.Handled = true;
                    return;
                }
            }
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var pt = e.GetPosition(this);
            var ppm = Math.Max(0.005, _vm.PixelsPerMs);
            var deltaMs = (long)Math.Round((pt.X - _dragStart.X) / ppm);

            if (_draggingSectionEnd)
            {
                var nextDur = (uint)Math.Max(100, (long)_origDuration + deltaMs);
                _vm.PreviewSectionDuration(_vm.GetSnappedSectionDuration(nextDur));
                InvalidateVisual();
                return;
            }

            if (_dragEvent is null)
            {
                return;
            }

            if (_resizingRight)
            {
                var nextDur = (uint)Math.Max(50, (long)_origDuration + deltaMs);
                _dragEvent.Duration = _vm.SnapValue(nextDur);
            }
            else
            {
                var nextStart = (uint)Math.Max(0, (long)_origStart + deltaMs);
                _dragEvent.StartTime = _vm.SnapValue(nextStart);
            }

            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (_draggingSectionEnd)
            {
                _vm.SetSectionDuration(_vm.SectionDuration);
                _draggingSectionEnd = false;
            }

            if (_dragEvent is not null)
            {
                _dragEvent = null;
                _vm.RefreshAfterDrag();
                NodePropertyUpdateService.RequestPropertyPanelRefresh();
            }

            e.Pointer.Capture(null);
            InvalidateVisual();
        }
    }
}
