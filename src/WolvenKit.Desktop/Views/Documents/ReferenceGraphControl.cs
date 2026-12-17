using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.Models;
using WolvenKit.App.Models.Nodify;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Desktop.Views.Templates;

namespace WolvenKit.Desktop.Views.Documents;

/// <summary>
/// Interactive Avalonia reference-graph viewport replacing WPF's AutomaticNodifyEditor
/// in <see cref="RDTDataView"/> when <c>ShowReferenceGraph</c> is enabled.
/// Supports pan/zoom, node dragging, layered auto-layout ("Rearrange Nodes"),
/// Open-in-tab, and Load References expansion.
/// </summary>
public sealed class ReferenceGraphControl : Control
{
    private static readonly IBrush BgBrush = Brush.Parse("#161616");
    private static readonly Pen GridPen = new(Brush.Parse("#1F1F1F"), 1);
    private static readonly Pen EdgePen = new(Brush.Parse("#55FFFFFF"), 1.8);
    private static readonly IBrush SocketBrush = Brush.Parse("#52F1FF");
    private static readonly IBrush NodeBg = Brush.Parse("#222222");
    private static readonly IBrush NodeHeaderBg = Brush.Parse("#2B2B2B");
    private static readonly IBrush NodeBorder = Brush.Parse("#474747");
    private static readonly IBrush NodeSelectedBorder = Brush.Parse("#52F1FF");
    private static readonly IBrush TanBrush = Brush.Parse("#D0A467");
    private static readonly IBrush CyanBrush = Brush.Parse("#52F1FF");
    private static readonly IBrush YellowBrush = Brush.Parse("#FFEA0A");

    private const double NodeWidth = 260;
    private const double NodeHeight = 82;

    private RDTDataViewModel? _vm;
    private readonly Dictionary<object, Point> _positions = [];
    private readonly Dictionary<object, Rect> _hitRects = [];
    private readonly Dictionary<object, Rect> _openBtnRects = [];
    private readonly Dictionary<object, Rect> _loadBtnRects = [];

    private Point _pan = new(24, 24);
    private double _zoom = 1.0;
    private bool _isPanning;
    private Point _lastPointer;
    private object? _draggedNode;
    private object? _selectedNode;

    public ReferenceGraphControl()
    {
        ClipToBounds = true;
        Focusable = true;

        var menu = new ContextMenu();
        var arrangeItem = new MenuItem
        {
            Header = "Rearrange Nodes",
            Icon = new IconBox { IconPack = IconPackType.Material, Kind = "ViewDashboard", Size = 14, Foreground = Brushes.White },
        };
        arrangeItem.Click += (_, _) => LayoutNodes();

        var resetViewItem = new MenuItem
        {
            Header = "Reset View",
            Icon = new IconBox { IconPack = IconPackType.Material, Kind = "MagnifyExpand", Size = 14, Foreground = Brushes.White },
        };
        resetViewItem.Click += (_, _) =>
        {
            _pan = new Point(24, 24);
            _zoom = 1.0;
            InvalidateVisual();
        };

        menu.Items.Add(arrangeItem);
        menu.Items.Add(resetViewItem);
        ContextMenu = menu;

        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.Nodes.CollectionChanged -= OnCollectionChanged;
            _vm.References.CollectionChanged -= OnCollectionChanged;
            if (_vm.LayoutNodes == LayoutNodes)
            {
                _vm.LayoutNodes = null;
            }
        }

        _vm = DataContext as RDTDataViewModel;
        _positions.Clear();

        if (_vm is not null)
        {
            _vm.Nodes.CollectionChanged += OnCollectionChanged;
            _vm.References.CollectionChanged += OnCollectionChanged;
            _vm.LayoutNodes = LayoutNodes;
            LayoutNodes();
        }
        else
        {
            InvalidateVisual();
        }
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(LayoutNodes);
    }

    public void LayoutNodes()
    {
        if (_vm is null)
        {
            return;
        }

        var nodes = _vm.Nodes.Cast<object>().ToList();
        if (nodes.Count == 0)
        {
            InvalidateVisual();
            return;
        }

        // Layered BFS placement left-to-right based on RedReference edges
        var adjacency = new Dictionary<object, List<object>>();
        var incomingCount = new Dictionary<object, int>();
        foreach (var n in nodes)
        {
            adjacency[n] = [];
            incomingCount[n] = 0;
        }

        foreach (var edge in _vm.References)
        {
            var src = FindNodeForSocket(nodes, edge.Source);
            var dst = FindNodeForSocket(nodes, edge.Destination);
            if (src is not null && dst is not null && !ReferenceEquals(src, dst))
            {
                adjacency[src].Add(dst);
                incomingCount[dst]++;
            }
        }

        var depthMap = new Dictionary<object, int>();
        var queue = new Queue<object>();
        foreach (var n in nodes.Where(n => incomingCount[n] == 0))
        {
            depthMap[n] = 0;
            queue.Enqueue(n);
        }

        if (queue.Count == 0)
        {
            depthMap[nodes[0]] = 0;
            queue.Enqueue(nodes[0]);
        }

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            var d = depthMap[cur];
            foreach (var next in adjacency[cur])
            {
                if (!depthMap.ContainsKey(next))
                {
                    depthMap[next] = d + 1;
                    queue.Enqueue(next);
                }
            }
        }

        foreach (var n in nodes)
        {
            if (!depthMap.ContainsKey(n))
            {
                depthMap[n] = 1;
            }
        }

        var columns = nodes.GroupBy(n => depthMap[n]).OrderBy(g => g.Key);
        foreach (var col in columns)
        {
            var x = col.Key * (NodeWidth + 90);
            var rowIdx = 0;
            foreach (var node in col)
            {
                var y = rowIdx * (NodeHeight + 28);
                _positions[node] = new Point(x, y);
                if (node is INode inode)
                {
                    inode.Location = new Point(x, y);
                }

                rowIdx++;
            }
        }

        InvalidateVisual();
    }

    private static object? FindNodeForSocket(List<object> nodes, ReferenceSocket? socket)
    {
        if (socket is null)
        {
            return null;
        }

        if (socket.Node is not null && nodes.Contains(socket.Node))
        {
            return socket.Node;
        }

        foreach (var n in nodes)
        {
            if (n is ResourcePathWrapper wrapper && wrapper.Socket.File == socket.File)
            {
                return n;
            }

            if (n is ChunkViewModel cvm && cvm.RelativePath == socket.File)
            {
                return n;
            }
        }

        return null;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(BgBrush, new Rect(Bounds.Size));

        // Background grid
        var step = Math.Max(16, 32 * _zoom);
        var startX = _pan.X % step;
        var startY = _pan.Y % step;
        for (var x = startX; x < Bounds.Width; x += step)
        {
            context.DrawLine(GridPen, new Point(x, 0), new Point(x, Bounds.Height));
        }

        for (var y = startY; y < Bounds.Height; y += step)
        {
            context.DrawLine(GridPen, new Point(0, y), new Point(Bounds.Width, y));
        }

        if (_vm is null)
        {
            return;
        }

        var nodes = _vm.Nodes.Cast<object>().ToList();
        _hitRects.Clear();
        _openBtnRects.Clear();
        _loadBtnRects.Clear();

        // Draw Bezier edges
        foreach (var edge in _vm.References)
        {
            var src = FindNodeForSocket(nodes, edge.Source);
            var dst = FindNodeForSocket(nodes, edge.Destination);
            if (src is null || dst is null || !_positions.TryGetValue(src, out var sp) || !_positions.TryGetValue(dst, out var dp))
            {
                continue;
            }

            var p1 = WorldToScreen(new Point(sp.X + NodeWidth, sp.Y + (NodeHeight * 0.5)));
            var p2 = WorldToScreen(new Point(dp.X, dp.Y + (NodeHeight * 0.5)));
            var dx = Math.Max(40 * _zoom, Math.Abs(p2.X - p1.X) * 0.45);
            var geom = new StreamGeometry();
            using (var ctx = geom.Open())
            {
                ctx.BeginFigure(p1, false);
                ctx.CubicBezierTo(new Point(p1.X + dx, p1.Y), new Point(p2.X - dx, p2.Y), p2);
            }

            context.DrawGeometry(null, EdgePen, geom);
        }

        // Draw Nodes
        var typeface = new Typeface("Segoe UI, SF Pro Text, Inter, sans-serif");
        var boldFace = new Typeface("Segoe UI, SF Pro Text, Inter, sans-serif", FontStyle.Normal, FontWeight.SemiBold);

        foreach (var node in nodes)
        {
            if (!_positions.TryGetValue(node, out var pos))
            {
                pos = new Point(0, 0);
                _positions[node] = pos;
            }

            var topLeft = WorldToScreen(pos);
            var w = NodeWidth * _zoom;
            var h = NodeHeight * _zoom;
            var rect = new Rect(topLeft.X, topLeft.Y, w, h);
            _hitRects[node] = rect;

            var borderPen = new Pen(ReferenceEquals(node, _selectedNode) ? NodeSelectedBorder : NodeBorder, ReferenceEquals(node, _selectedNode) ? 1.8 : 1.0);
            context.DrawRectangle(NodeBg, borderPen, rect, 4 * _zoom, 4 * _zoom);

            var headerRect = new Rect(rect.X + 1, rect.Y + 1, Math.Max(0, rect.Width - 2), 26 * _zoom);
            context.DrawRectangle(NodeHeaderBg, null, headerRect);

            // Input & Output cyan sockets
            var socketR = 4 * _zoom;
            context.DrawEllipse(SocketBrush, null, new Point(rect.Left, rect.Center.Y), socketR, socketR);
            context.DrawEllipse(SocketBrush, null, new Point(rect.Right, rect.Center.Y), socketR, socketR);

            var title = node switch
            {
                ChunkViewModel cvm => cvm.RelativePath.GetResolvedText() ?? cvm.Name,
                ResourcePathWrapper wrapper => wrapper.Socket.File.GetResolvedText() ?? "(empty)",
                _ => node.ToString() ?? string.Empty,
            };

            var subtitle = node switch
            {
                ChunkViewModel cvm => cvm.Type,
                ResourcePathWrapper => "Load References",
                _ => string.Empty,
            };

            var displayTitle = title.Length > 34 ? "..." + title[^31..] : title;
            var titleText = new FormattedText(
                displayTitle,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                boldFace,
                Math.Max(9, 11.5 * _zoom),
                Brushes.White);
            context.DrawText(titleText, new Point(rect.X + (10 * _zoom), rect.Y + (6 * _zoom)));

            // Open button chip (top-right)
            var openRect = new Rect(rect.Right - (48 * _zoom), rect.Y + (4 * _zoom), 42 * _zoom, 18 * _zoom);
            _openBtnRects[node] = openRect;
            context.DrawRectangle(Brush.Parse("#203A40"), new Pen(CyanBrush, 0.8), openRect, 2, 2);
            var openTxt = new FormattedText("Open", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, Math.Max(8, 10 * _zoom), CyanBrush);
            context.DrawText(openTxt, new Point(openRect.X + (7 * _zoom), openRect.Y + (2 * _zoom)));

            if (node is ResourcePathWrapper)
            {
                var loadRect = new Rect(rect.X + (10 * _zoom), rect.Y + (38 * _zoom), 124 * _zoom, 24 * _zoom);
                _loadBtnRects[node] = loadRect;
                context.DrawRectangle(Brush.Parse("#2B2914"), new Pen(YellowBrush, 0.8), loadRect, 2, 2);
                var loadTxt = new FormattedText("Load References", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, Math.Max(8, 11 * _zoom), YellowBrush);
                context.DrawText(loadTxt, new Point(loadRect.X + (10 * _zoom), loadRect.Y + (4 * _zoom)));
            }
            else if (!string.IsNullOrEmpty(subtitle))
            {
                var subTxt = new FormattedText(subtitle, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, Math.Max(8, 11 * _zoom), TanBrush);
                context.DrawText(subTxt, new Point(rect.X + (10 * _zoom), rect.Y + (38 * _zoom)));
            }
        }
    }

    private Point WorldToScreen(Point p) => new((p.X * _zoom) + _pan.X, (p.Y * _zoom) + _pan.Y);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pt = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;
        _lastPointer = pt;

        if (!props.IsLeftButtonPressed && !props.IsMiddleButtonPressed)
        {
            return;
        }

        // Check button hits first
        foreach (var (node, btnRect) in _loadBtnRects)
        {
            if (btnRect.Contains(pt) && node is ResourcePathWrapper wrapper && wrapper.LoadRefCommand.CanExecute(null))
            {
                wrapper.LoadRefCommand.Execute(null);
                e.Handled = true;
                return;
            }
        }

        foreach (var (node, btnRect) in _openBtnRects)
        {
            if (btnRect.Contains(pt) && node is ResourcePathWrapper wrapper && wrapper.OpenRefCommand.CanExecute(null))
            {
                wrapper.OpenRefCommand.Execute(null);
                e.Handled = true;
                return;
            }
        }

        // Check node drag
        foreach (var (node, rect) in _hitRects.Reverse())
        {
            if (rect.Contains(pt))
            {
                _selectedNode = node;
                _draggedNode = node;
                e.Pointer.Capture(this);
                InvalidateVisual();
                e.Handled = true;
                return;
            }
        }

        _isPanning = true;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pt = e.GetPosition(this);
        var delta = pt - _lastPointer;
        _lastPointer = pt;

        if (_draggedNode is not null && _positions.TryGetValue(_draggedNode, out var cur))
        {
            var next = new Point(cur.X + (delta.X / _zoom), cur.Y + (delta.Y / _zoom));
            _positions[_draggedNode] = next;
            if (_draggedNode is INode inode)
            {
                inode.Location = next;
            }

            InvalidateVisual();
        }
        else if (_isPanning)
        {
            _pan = new Point(_pan.X + delta.X, _pan.Y + delta.Y);
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _draggedNode = null;
        _isPanning = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var pt = e.GetPosition(this);
        var oldZoom = _zoom;
        var factor = e.Delta.Y > 0 ? 1.12 : 0.89;
        _zoom = Math.Clamp(_zoom * factor, 0.35, 2.5);
        var scaleChange = _zoom / oldZoom;
        _pan = new Point(pt.X - ((pt.X - _pan.X) * scaleChange), pt.Y - ((pt.Y - _pan.Y) * scaleChange));
        InvalidateVisual();
        e.Handled = true;
    }
}
