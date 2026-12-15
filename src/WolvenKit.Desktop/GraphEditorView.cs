using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.GraphEditor;
using WolvenKit.App.ViewModels.GraphEditor.Nodes;
using WolvenKit.App.ViewModels.GraphEditor.Nodes.Behavior;

namespace WolvenKit.Desktop;

/// <summary>
/// Interactive Avalonia 2D node-graph editor bound directly to upstream RedGraph
/// (SceneGraphViewModel, QuestPhaseGraphViewModel, BehaviorGraphViewModel, RDTGraphViewModel2).
/// Supports pan/zoom, node creation/duplication/deletion, socket drag-to-connect & disconnect,
/// comments, auto-layout (MSAGL), and search.
/// </summary>
public sealed class GraphEditorView : UserControl
{
    private RedGraph? graph;
    private RedDocumentViewModel? parentDocument;
    private bool isReadOnly = true;

    private readonly TextBlock summaryText;
    private readonly TextBox searchBox;
    private readonly Button addNodeBtn;
    private readonly Button duplicateBtn;
    private readonly Button deleteBtn;
    private readonly Button addCommentBtn;
    private readonly Button arrangeBtn;
    private readonly Button fitBtn;
    private readonly Button zoomOutBtn;
    private readonly Button zoomResetBtn;
    private readonly Button zoomInBtn;
    private readonly ListBox nodesList;
    private readonly StackPanel detailsHost;
    private readonly GraphCanvasControl canvas;

    public GraphEditorView()
    {
        summaryText = new TextBlock { FontSize = 12, Foreground = Brush.Parse("#AEB5C0"), VerticalAlignment = VerticalAlignment.Center };
        searchBox = new TextBox { PlaceholderText = "Search nodes by title, ID, or detail…", MinWidth = 200 };
        addNodeBtn = new Button { Content = "+ Add Node…", Background = Brush.Parse("#3C78C7"), Foreground = Brushes.White };
        duplicateBtn = new Button { Content = "Duplicate" };
        deleteBtn = new Button { Content = "Delete" };
        addCommentBtn = new Button { Content = "+ Comment" };
        arrangeBtn = new Button { Content = "Auto Layout" };
        fitBtn = new Button { Content = "Fit" };
        zoomOutBtn = new Button { Content = "−" };
        zoomResetBtn = new Button { Content = "100%" };
        zoomInBtn = new Button { Content = "+" };

        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 8) };
        foreach (var ctrl in new Control[]
        {
            addNodeBtn, duplicateBtn, deleteBtn, addCommentBtn,
            arrangeBtn, fitBtn, zoomOutBtn, zoomResetBtn, zoomInBtn,
            searchBox, summaryText
        })
        {
            ctrl.Margin = new Thickness(0, 0, 6, 4);
            toolbar.Children.Add(ctrl);
        }

        canvas = new GraphCanvasControl();
        var canvasFrame = new Border
        {
            Background = Brush.Parse("#15171C"),
            BorderBrush = Brush.Parse("#3B3E45"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            ClipToBounds = true,
            Child = canvas
        };

        nodesList = new ListBox
        {
            Background = Brushes.Transparent,
            ItemTemplate = new FuncDataTemplate<NodeViewModel>((node, _) =>
            {
                var row = new StackPanel { Margin = new Thickness(2) };
                row.Children.Add(new TextBlock
                {
                    Text = node is null ? "" : $"[{node.UniqueId}] {node.Title}",
                    FontWeight = FontWeight.Medium,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                row.Children.Add(new TextBlock
                {
                    Text = node is null ? "" : $"In: {node.Input.Count} · Out: {node.Output.Count}",
                    FontSize = 11,
                    Foreground = Brush.Parse("#AEB5C0")
                });
                return row;
            })
        };

        detailsHost = new StackPanel { Spacing = 4, Margin = new Thickness(6) };
        var detailsScroll = new ScrollViewer { Content = detailsHost };

        var sidePanel = new Grid { RowDefinitions = new RowDefinitions("*,6,*") };
        Grid.SetRow(nodesList, 0);
        var sideSplitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = Brush.Parse("#3B3E45") };
        Grid.SetRow(sideSplitter, 1);
        Grid.SetRow(detailsScroll, 2);
        sidePanel.Children.Add(nodesList);
        sidePanel.Children.Add(sideSplitter);
        sidePanel.Children.Add(detailsScroll);

        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,280") };
        Grid.SetColumn(canvasFrame, 0);
        var mainSplitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = Brush.Parse("#3B3E45") };
        Grid.SetColumn(mainSplitter, 1);
        Grid.SetColumn(sidePanel, 2);
        split.Children.Add(canvasFrame);
        split.Children.Add(mainSplitter);
        split.Children.Add(sidePanel);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(toolbar, 0);
        Grid.SetRow(split, 1);
        root.Children.Add(toolbar);
        root.Children.Add(split);
        Content = root;

        DataContextChanged += (_, _) => Attach(DataContext);
        addNodeBtn.Click += async (_, _) => await AddNodeAsync();
        duplicateBtn.Click += (_, _) => DuplicateSelectedNode();
        deleteBtn.Click += (_, _) => DeleteSelected();
        addCommentBtn.Click += (_, _) => AddCommentAtCenter();
        arrangeBtn.Click += (_, _) =>
        {
            if (graph is null) return;
            graph.ArrangeNodes();
            canvas.FitToScreen();
        };
        fitBtn.Click += (_, _) => canvas.FitToScreen();
        zoomOutBtn.Click += (_, _) => canvas.AdjustZoom(1.0 / 1.2);
        zoomResetBtn.Click += (_, _) => canvas.ResetZoom();
        zoomInBtn.Click += (_, _) => canvas.AdjustZoom(1.2);
        searchBox.TextChanged += (_, _) => ApplyFilter();

        nodesList.SelectionChanged += (_, _) =>
        {
            if (nodesList.SelectedItem is NodeViewModel node)
            {
                canvas.SelectAndCenter(node);
                ShowNodeDetails(node);
                UpdateToolbarState();
            }
        };
        canvas.NodeSelected += node =>
        {
            nodesList.SelectedItem = node;
            ShowNodeDetails(node);
            UpdateToolbarState();
        };
        canvas.CommentSelected += comment =>
        {
            ShowCommentDetails(comment);
            UpdateToolbarState();
        };
        canvas.GraphMutated += () =>
        {
            MarkDirtyAndRefresh();
        };
        canvas.ContextRequested += (_, e) =>
        {
            if (graph is null) return;
            var screenPos = e.TryGetPosition(canvas, out var p) ? p : new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2);
            var worldPos = canvas.ScreenToWorld(screenPos);
            var menu = new ContextMenu();
            var items = new List<object>();

            if (!isReadOnly && canvas.HitTestSocketPublic(worldPos) is { } sock)
            {
                var disc = new MenuItem { Header = $"Disconnect '{sock.Title}'" };
                disc.Click += (_, _) => { graph.DisconnectCommand.Execute(sock); MarkDirtyAndRefresh(); };
                items.Add(disc);
                items.Add(new Separator());
            }

            if (!isReadOnly)
            {
                var hitNode = canvas.HitTestNodePublic(worldPos);
                if (hitNode is not null)
                {
                    canvas.SelectNode(hitNode);
                    nodesList.SelectedItem = hitNode;
                    ShowNodeDetails(hitNode);
                    UpdateToolbarState();

                    if (graph.GraphType is RedGraphType.Quest or RedGraphType.Scene)
                    {
                        var dup = new MenuItem { Header = $"Duplicate [{hitNode.UniqueId}] {hitNode.Title}" };
                        dup.Click += (_, _) => DuplicateSelectedNode();
                        items.Add(dup);
                    }
                    var del = new MenuItem { Header = $"Delete [{hitNode.UniqueId}] {hitNode.Title}" };
                    del.Click += (_, _) => DeleteSelected();
                    items.Add(del);
                    items.Add(new Separator());
                }

                if (graph.GraphType != RedGraphType.Behavior || canvas.SelectedNode is BehaviorNodeViewModel)
                {
                    var addHere = new MenuItem { Header = "Add Node Here…" };
                    addHere.Click += async (_, _) => await AddNodeAtAsync(worldPos);
                    items.Add(addHere);
                }

                var addCommentHere = new MenuItem { Header = "Add Comment Here" };
                addCommentHere.Click += (_, _) =>
                {
                    var sel = canvas.SelectedNode is { } n ? new object[] { n } : null;
                    var c = graph.AddComment(worldPos, sel);
                    canvas.SelectComment(c);
                    ShowCommentDetails(c);
                    MarkDirtyAndRefresh();
                };
                items.Add(addCommentHere);
                items.Add(new Separator());
            }

            var layoutItem = new MenuItem { Header = "Auto Layout" };
            layoutItem.Click += (_, _) => { graph.ArrangeNodes(); canvas.FitToScreen(); };
            var fitItem = new MenuItem { Header = "Fit to Screen" };
            fitItem.Click += (_, _) => canvas.FitToScreen();
            items.Add(layoutItem);
            items.Add(fitItem);

            menu.ItemsSource = items;
            menu.Open(canvas);
            e.Handled = true;
        };
        KeyDown += (_, e) =>
        {
            if (!isReadOnly && (e.Key == Key.Delete || e.Key == Key.Back) && e.Source is not TextBox)
            {
                DeleteSelected();
                e.Handled = true;
            }
        };
    }

    private static (RedGraph? Graph, RedDocumentViewModel? Parent) ExtractContext(object? dc) => dc switch
    {
        RedGraph g => (g, g.DocumentViewModel),
        SceneGraphViewModel s => (s.MainGraph, s.Parent),
        QuestPhaseGraphViewModel q => (q.MainGraph, q.Parent),
        BehaviorGraphViewModel b => (b.MainGraph, b.Parent),
        RDTGraphViewModel2 r => (r.MainGraph, r.Parent),
        _ => (null, null)
    };

    private void Attach(object? dc)
    {
        var (next, parent) = ExtractContext(dc);
        graph = next;
        parentDocument = parent;
        isReadOnly = parent?.IsReadOnly ?? false;
        canvas.IsReadOnly = isReadOnly;

        if (graph is null)
        {
            canvas.SetGraph(null);
            nodesList.ItemsSource = null;
            summaryText.Text = "No graph loaded.";
            ShowNodeDetails(null);
            UpdateToolbarState();
            return;
        }

        if (graph.Nodes.Count > 1 && graph.Nodes.All(n => n.Location.X == 0 && n.Location.Y == 0))
        {
            try { graph.ArrangeNodes(); } catch { }
        }

        canvas.SetGraph(graph);
        UpdateSummary();
        ApplyFilter();
        ShowNodeDetails(graph.Nodes.FirstOrDefault());
        UpdateToolbarState();
    }

    private void UpdateSummary()
    {
        if (graph is null) return;
        var ro = isReadOnly ? " · read-only (add file to mod to edit)" : " · editable";
        summaryText.Text = $"{graph.GraphType} · {graph.Nodes.Count} nodes · {graph.Connections.Count} connections{ro}";
    }

    private void UpdateToolbarState()
    {
        var canEdit = graph is not null && !isReadOnly;
        var hasNode = canvas.SelectedNode is not null;
        var hasComment = canvas.SelectedComment is not null;
        addNodeBtn.IsEnabled = canEdit && (graph!.GraphType != RedGraphType.Behavior || canvas.SelectedNode is BehaviorNodeViewModel);
        duplicateBtn.IsEnabled = canEdit && hasNode && graph!.GraphType is RedGraphType.Quest or RedGraphType.Scene;
        deleteBtn.IsEnabled = canEdit && (hasNode || hasComment);
        addCommentBtn.IsEnabled = canEdit;
    }

    private void MarkDirtyAndRefresh()
    {
        parentDocument?.SetIsDirty(true);
        UpdateSummary();
        ApplyFilter();
        canvas.InvalidateVisual();
        if (canvas.SelectedNode is { } n && graph?.Nodes.Contains(n) == true)
            ShowNodeDetails(n);
        else if (canvas.SelectedComment is { } c && graph?.Comments.Contains(c) == true)
            ShowCommentDetails(c);
        else
            ShowNodeDetails(graph?.Nodes.FirstOrDefault());
        UpdateToolbarState();
    }

    private Task AddNodeAsync() => AddNodeAtAsync(canvas.GetViewportCenterWorld());

    private async Task AddNodeAtAsync(Point worldPos)
    {
        if (graph is null || isReadOnly) return;
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner is null) return;

        List<Type> types = graph.GraphType switch
        {
            RedGraphType.Quest => graph.GetQuestNodeTypes(),
            RedGraphType.Scene => graph.GetSceneNodeTypes(),
            RedGraphType.Behavior => graph.GetBehaviorNodeTypes(),
            _ => []
        };
        if (types.Count == 0) return;

        var chosen = await PickNodeTypeAsync(owner, $"Add {graph.GraphType} Node", types);
        if (chosen is null) return;

        uint newId = 0;
        if (graph.GraphType == RedGraphType.Quest)
        {
            newId = graph.CreateQuestNode(chosen, worldPos);
        }
        else if (graph.GraphType == RedGraphType.Scene)
        {
            newId = graph.CreateSceneNode(chosen, worldPos);
        }
        else if (graph.GraphType == RedGraphType.Behavior && canvas.SelectedNode is BehaviorNodeViewModel parentNode)
        {
            newId = graph.AddBehaviorChild(parentNode, chosen);
        }

        if (graph.Nodes.FirstOrDefault(n => n.UniqueId == newId) is { } created)
        {
            canvas.SelectAndCenter(created);
            nodesList.SelectedItem = created;
        }
        MarkDirtyAndRefresh();
    }

    private void DuplicateSelectedNode()
    {
        if (graph is null || isReadOnly || canvas.SelectedNode is not { } node) return;
        var before = new HashSet<uint>(graph.Nodes.Select(n => n.UniqueId));
        graph.DuplicateNode(node);
        var added = graph.Nodes.FirstOrDefault(n => !before.Contains(n.UniqueId));
        if (added is not null)
        {
            canvas.SelectAndCenter(added);
            nodesList.SelectedItem = added;
        }
        MarkDirtyAndRefresh();
    }

    private void DeleteSelected()
    {
        if (graph is null || isReadOnly) return;
        if (canvas.SelectedComment is { } comment)
        {
            graph.RemoveCommentCommand.Execute(comment);
            canvas.ClearSelection();
            MarkDirtyAndRefresh();
            return;
        }
        if (canvas.SelectedNode is { } node)
        {
            graph.RemoveNode(node);
            canvas.ClearSelection();
            MarkDirtyAndRefresh();
        }
    }

    private void AddCommentAtCenter()
    {
        if (graph is null || isReadOnly) return;
        var selected = canvas.SelectedNode is { } n ? new object[] { n } : null;
        var comment = graph.AddComment(canvas.GetViewportCenterWorld(), selected);
        canvas.SelectComment(comment);
        ShowCommentDetails(comment);
        MarkDirtyAndRefresh();
    }

    private static async Task<Type?> PickNodeTypeAsync(Window owner, string title, List<Type> types)
    {
        var sorted = types.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var search = new TextBox { PlaceholderText = "Filter node type…" };
        var list = new ListBox
        {
            ItemsSource = sorted,
            ItemTemplate = new FuncDataTemplate<Type>((t, _) => new TextBlock { Text = t?.Name ?? "" })
        };
        var ok = new Button { Content = "Add", Background = Brush.Parse("#3C78C7"), Foreground = Brushes.White, IsEnabled = false };
        var cancel = new Button { Content = "Cancel" };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(12), RowSpacing = 8 };
        Grid.SetRow(search, 0);
        Grid.SetRow(list, 1);
        Grid.SetRow(buttons, 2);
        grid.Children.Add(search);
        grid.Children.Add(list);
        grid.Children.Add(buttons);

        var dlg = new Window
        {
            Title = title,
            Width = 420,
            Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = grid
        };

        Type? picked = null;
        search.TextChanged += (_, _) =>
        {
            var q = search.Text?.Trim();
            list.ItemsSource = string.IsNullOrEmpty(q)
                ? sorted
                : sorted.Where(t => t.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        };
        list.SelectionChanged += (_, _) => ok.IsEnabled = list.SelectedItem is Type;
        list.DoubleTapped += (_, _) =>
        {
            if (list.SelectedItem is Type t) { picked = t; dlg.Close(); }
        };
        ok.Click += (_, _) => { picked = list.SelectedItem as Type; dlg.Close(); };
        cancel.Click += (_, _) => dlg.Close();

        await dlg.ShowDialog(owner);
        return picked;
    }

    private void ApplyFilter()
    {
        if (graph is null) return;
        var q = searchBox.Text?.Trim();
        nodesList.ItemsSource = string.IsNullOrEmpty(q)
            ? graph.Nodes.ToList()
            : graph.Nodes.Where(n =>
                (n.Title?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                n.UniqueId.ToString().Contains(q, StringComparison.OrdinalIgnoreCase) ||
                n.Details.Any(d => d.Key.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                   (d.Value?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)))
              .ToList();
    }

    private void ShowCommentDetails(GraphCommentViewModel comment)
    {
        detailsHost.Children.Clear();
        detailsHost.Children.Add(new TextBlock { Text = "Comment", FontWeight = FontWeight.SemiBold });
        var tb = new TextBox { Text = comment.Text, AcceptsReturn = true, MinHeight = 80, IsReadOnly = isReadOnly };
        tb.TextChanged += (_, _) =>
        {
            if (!isReadOnly)
            {
                comment.Text = tb.Text ?? "";
                canvas.InvalidateVisual();
                parentDocument?.SetIsDirty(true);
            }
        };
        detailsHost.Children.Add(tb);
        if (!isReadOnly)
        {
            var del = new Button { Content = "Delete Comment", Margin = new Thickness(0, 6, 0, 0) };
            del.Click += (_, _) => DeleteSelected();
            detailsHost.Children.Add(del);
        }
    }

    private void ShowNodeDetails(NodeViewModel? node)
    {
        detailsHost.Children.Clear();
        if (node is null)
        {
            detailsHost.Children.Add(new TextBlock { Text = "Select a node or comment to inspect.", Foreground = Brush.Parse("#AEB5C0"), FontSize = 12 });
            return;
        }

        detailsHost.Children.Add(new TextBlock { Text = $"[{node.UniqueId}] {node.Title}", FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        detailsHost.Children.Add(new TextBlock { Text = node.Data?.GetType().Name ?? "", FontSize = 11, Foreground = Brush.Parse("#AEB5C0") });

        if (!isReadOnly)
        {
            detailsHost.Children.Add(new TextBlock
            {
                Text = "Tip: Drag from an Output dot to an Input dot to connect; right-click a dot to disconnect.",
                FontSize = 11,
                Foreground = Brush.Parse("#8E98A8"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 4)
            });
        }

        if (node.Details.Count > 0)
        {
            detailsHost.Children.Add(new TextBlock { Text = "Details", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 2) });
            foreach (var kv in node.Details)
            {
                detailsHost.Children.Add(new TextBlock { Text = $"{kv.Key}: {kv.Value}", FontSize = 12, TextWrapping = TextWrapping.Wrap });
            }
        }

        if (node.Input.Count > 0)
        {
            detailsHost.Children.Add(new TextBlock { Text = $"Inputs ({node.Input.Count})", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 2) });
            foreach (var input in node.Input)
                detailsHost.Children.Add(BuildSocketRow(input, "#9CDCFE"));
        }

        if (node.Output.Count > 0)
        {
            detailsHost.Children.Add(new TextBlock { Text = $"Outputs ({node.Output.Count})", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 2) });
            foreach (var output in node.Output)
                detailsHost.Children.Add(BuildSocketRow(output, "#CE9178"));
        }
    }

    private Control BuildSocketRow(BaseConnectorViewModel connector, string colorHex)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(new TextBlock
        {
            Text = $"• {connector.Title}",
            FontSize = 12,
            Foreground = Brush.Parse(colorHex),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (!isReadOnly && graph is not null && graph.Connections.Any(c => c.Source == connector || c.Target == connector))
        {
            var disconnect = new Button { Content = "×", Padding = new Thickness(6, 1), FontSize = 11 };
            disconnect.Click += (_, _) =>
            {
                graph.DisconnectCommand.Execute(connector);
                MarkDirtyAndRefresh();
            };
            Grid.SetColumn(disconnect, 1);
            row.Children.Add(disconnect);
        }
        return row;
    }
}

internal sealed class GraphCanvasControl : Control
{
    private const double NodeWidth = 200;
    private const double NodeHeaderHeight = 26;
    private const double SocketRowHeight = 18;
    private const double SocketHitRadius = 11;

    private RedGraph? graph;
    private NodeViewModel? selectedNode;
    private GraphCommentViewModel? selectedComment;
    private double zoom = 1.0;
    private Point pan = new(40, 40);
    private bool panning;
    private Point panStart;
    private Point panOrigin;
    private NodeViewModel? draggingNode;
    private GraphCommentViewModel? draggingComment;
    private Point dragStartPointer;
    private Point dragOrigin;
    private BaseConnectorViewModel? wiringSource;
    private Point wiringSourceWorld;
    private Point wiringCurrentWorld;

    public bool IsReadOnly { get; set; } = true;
    public NodeViewModel? SelectedNode => selectedNode;
    public GraphCommentViewModel? SelectedComment => selectedComment;

    public event Action<NodeViewModel>? NodeSelected;
    public event Action<GraphCommentViewModel>? CommentSelected;
    public event Action? GraphMutated;

    public GraphCanvasControl()
    {
        ClipToBounds = true;
        AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) =>
        {
            var factor = 1.0 + Math.Clamp(e.Delta.X, -0.5, 0.5);
            if (factor > 0.1)
                ZoomAt(e.GetPosition(this), factor);
            e.Handled = true;
        });
    }

    public void ClearSelection()
    {
        selectedNode = null;
        selectedComment = null;
        InvalidateVisual();
    }

    public void SelectComment(GraphCommentViewModel comment)
    {
        selectedNode = null;
        selectedComment = comment;
        InvalidateVisual();
    }

    public void SelectNode(NodeViewModel node)
    {
        selectedNode = node;
        selectedComment = null;
        InvalidateVisual();
    }

    public Point ScreenToWorld(Point screen) => new((screen.X - pan.X) / zoom, (screen.Y - pan.Y) / zoom);

    public BaseConnectorViewModel? HitTestSocketPublic(Point world) => HitTestSocket(world)?.Connector;

    public NodeViewModel? HitTestNodePublic(Point world)
    {
        if (graph is null) return null;
        for (var i = graph.Nodes.Count - 1; i >= 0; i--)
        {
            if (GetNodeRect(graph.Nodes[i]).Contains(world))
                return graph.Nodes[i];
        }
        return null;
    }

    public Point GetViewportCenterWorld()
    {
        var cx = Bounds.Width > 10 ? Bounds.Width / 2 : 350;
        var cy = Bounds.Height > 10 ? Bounds.Height / 2 : 225;
        return new Point((cx - pan.X) / zoom, (cy - pan.Y) / zoom);
    }

    public void AdjustZoom(double factor)
    {
        var center = new Point(Bounds.Width > 10 ? Bounds.Width / 2 : 350, Bounds.Height > 10 ? Bounds.Height / 2 : 225);
        ZoomAt(center, factor);
    }

    public void ResetZoom()
    {
        var center = new Point(Bounds.Width > 10 ? Bounds.Width / 2 : 350, Bounds.Height > 10 ? Bounds.Height / 2 : 225);
        ZoomAt(center, 1.0 / zoom);
    }

    private void ZoomAt(Point screenAnchor, double factor)
    {
        var oldZoom = zoom;
        zoom = Math.Clamp(zoom * factor, 0.1, 3.0);
        var scale = zoom / oldZoom;
        pan = new Point(screenAnchor.X - (screenAnchor.X - pan.X) * scale, screenAnchor.Y - (screenAnchor.Y - pan.Y) * scale);
        InvalidateVisual();
    }

    public void SetGraph(RedGraph? next)
    {
        graph = next;
        selectedNode = next?.Nodes.FirstOrDefault();
        selectedComment = null;
        FitToScreen();
        InvalidateVisual();
    }

    public void SelectAndCenter(NodeViewModel node)
    {
        selectedNode = node;
        selectedComment = null;
        var rect = GetNodeRect(node);
        var cx = Bounds.Width > 10 ? Bounds.Width / 2 : 400;
        var cy = Bounds.Height > 10 ? Bounds.Height / 2 : 250;
        pan = new Point(cx - rect.Center.X * zoom, cy - rect.Center.Y * zoom);
        InvalidateVisual();
    }

    public void FitToScreen()
    {
        if (graph is null || graph.Nodes.Count == 0)
        {
            zoom = 1.0;
            pan = new Point(40, 40);
            InvalidateVisual();
            return;
        }

        var minX = double.MaxValue;
        var minY = double.MaxValue;
        var maxX = double.MinValue;
        var maxY = double.MinValue;
        foreach (var n in graph.Nodes)
        {
            var r = GetNodeRect(n);
            minX = Math.Min(minX, r.Left);
            minY = Math.Min(minY, r.Top);
            maxX = Math.Max(maxX, r.Right);
            maxY = Math.Max(maxY, r.Bottom);
        }

        var w = Math.Max(1, maxX - minX);
        var h = Math.Max(1, maxY - minY);
        var viewW = Bounds.Width > 50 ? Bounds.Width : 700;
        var viewH = Bounds.Height > 50 ? Bounds.Height : 450;
        zoom = Math.Clamp(Math.Min((viewW - 60) / w, (viewH - 60) / h), 0.15, 1.25);
        pan = new Point((viewW - w * zoom) / 2 - minX * zoom, (viewH - h * zoom) / 2 - minY * zoom);
        InvalidateVisual();
    }

    private static Rect GetNodeRect(NodeViewModel node)
    {
        var rows = Math.Max(1, Math.Max(node.Input.Count, node.Output.Count));
        var h = Math.Max(node.Size.Height > 10 ? node.Size.Height : 0, NodeHeaderHeight + rows * SocketRowHeight + 10);
        var w = node.Size.Width > 40 ? node.Size.Width : NodeWidth;
        return new Rect(node.Location.X, node.Location.Y, w, h);
    }

    private static Point GetSocketWorldPos(NodeViewModel node, BaseConnectorViewModel connector)
    {
        var rect = GetNodeRect(node);
        if (connector is InputConnectorViewModel inp)
        {
            var idx = Math.Max(0, node.Input.IndexOf(inp));
            return new Point(rect.Left, rect.Top + NodeHeaderHeight + idx * SocketRowHeight + 10);
        }
        var outIdx = Math.Max(0, node.Output.IndexOf((OutputConnectorViewModel)connector));
        return new Point(rect.Right, rect.Top + NodeHeaderHeight + outIdx * SocketRowHeight + 10);
    }

    private (BaseConnectorViewModel Connector, Point WorldPos)? HitTestSocket(Point world)
    {
        if (graph is null) return null;
        var maxDistSq = (SocketHitRadius / Math.Max(0.25, zoom)) * (SocketHitRadius / Math.Max(0.25, zoom));
        for (var i = graph.Nodes.Count - 1; i >= 0; i--)
        {
            var node = graph.Nodes[i];
            var rect = GetNodeRect(node);
            foreach (var inp in node.Input)
            {
                var p = GetSocketWorldPos(node, inp);
                var dx = world.X - p.X;
                var dy = world.Y - p.Y;
                if (dx * dx + dy * dy <= maxDistSq) return (inp, p);
            }
            foreach (var outp in node.Output)
            {
                var p = GetSocketWorldPos(node, outp);
                var dx = world.X - p.X;
                var dy = world.Y - p.Y;
                if (dx * dx + dy * dy <= maxDistSq) return (outp, p);
            }
        }
        return null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pos = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;
        var world = new Point((pos.X - pan.X) / zoom, (pos.Y - pan.Y) / zoom);

        // Middle button always pans; right button lets Avalonia ContextRequested fire on two-finger tap / right-click!
        if (props.IsMiddleButtonPressed)
        {
            panning = true;
            panStart = pos;
            panOrigin = pan;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (props.IsRightButtonPressed)
        {
            return;
        }

        // Left-click on a socket starts drag-to-connect when editable
        if (!IsReadOnly && graph is not null && HitTestSocket(world) is { } socketHit)
        {
            wiringSource = socketHit.Connector;
            wiringSourceWorld = socketHit.WorldPos;
            wiringCurrentWorld = world;
            e.Pointer.Capture(this);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (graph is not null)
        {
            // Hit-test nodes (top-most first)
            for (var i = graph.Nodes.Count - 1; i >= 0; i--)
            {
                var node = graph.Nodes[i];
                if (GetNodeRect(node).Contains(world))
                {
                    selectedNode = node;
                    selectedComment = null;
                    draggingNode = node;
                    dragStartPointer = pos;
                    dragOrigin = node.Location;
                    NodeSelected?.Invoke(node);
                    e.Pointer.Capture(this);
                    InvalidateVisual();
                    e.Handled = true;
                    return;
                }
            }

            // Hit-test comments
            for (var i = graph.Comments.Count - 1; i >= 0; i--)
            {
                var comment = graph.Comments[i];
                var crect = new Rect(comment.Location, new Size(comment.Width, comment.Height));
                if (crect.Contains(world))
                {
                    selectedNode = null;
                    selectedComment = comment;
                    if (!IsReadOnly)
                    {
                        draggingComment = comment;
                        dragStartPointer = pos;
                        dragOrigin = comment.Location;
                    }
                    CommentSelected?.Invoke(comment);
                    e.Pointer.Capture(this);
                    InvalidateVisual();
                    e.Handled = true;
                    return;
                }
            }
        }

        panning = true;
        panStart = pos;
        panOrigin = pan;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);

        if (wiringSource is not null)
        {
            wiringCurrentWorld = new Point((pos.X - pan.X) / zoom, (pos.Y - pan.Y) / zoom);
            InvalidateVisual();
            return;
        }

        if (draggingNode is not null)
        {
            var delta = pos - dragStartPointer;
            draggingNode.Location = new Point(dragOrigin.X + delta.X / zoom, dragOrigin.Y + delta.Y / zoom);
            InvalidateVisual();
            return;
        }

        if (draggingComment is not null)
        {
            var delta = pos - dragStartPointer;
            draggingComment.Location = new Point(dragOrigin.X + delta.X / zoom, dragOrigin.Y + delta.Y / zoom);
            InvalidateVisual();
            return;
        }

        if (!panning) return;
        var panDelta = pos - panStart;
        pan = new Point(panOrigin.X + panDelta.X, panOrigin.Y + panDelta.Y);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (wiringSource is not null && graph is not null && !IsReadOnly)
        {
            var pos = e.GetPosition(this);
            var world = new Point((pos.X - pan.X) / zoom, (pos.Y - pan.Y) / zoom);
            if (HitTestSocket(world) is { } targetHit && targetHit.Connector != wiringSource &&
                targetHit.Connector.OwnerId != wiringSource.OwnerId)
            {
                graph.PendingConnection.Source = wiringSource;
                graph.PendingConnection.Target = targetHit.Connector;
                graph.Connect();
                GraphMutated?.Invoke();
            }
        }

        wiringSource = null;
        panning = false;
        draggingNode = null;
        draggingComment = null;
        e.Pointer.Capture(null);
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var mods = e.KeyModifiers;
        var pos = e.GetPosition(this);

        var zoomGesture = OperatingSystem.IsMacOS()
            ? mods.HasFlag(KeyModifiers.Meta) || mods.HasFlag(KeyModifiers.Control)
            : !mods.HasFlag(KeyModifiers.Shift);

        if (zoomGesture)
        {
            var clamped = Math.Clamp(e.Delta.Y, -3.0, 3.0);
            if (Math.Abs(clamped) > 0.001)
                ZoomAt(pos, Math.Pow(1.08, clamped));
        }
        else
        {
            const double panSpeed = 32.0;
            pan = new Point(pan.X + e.Delta.X * panSpeed, pan.Y + e.Delta.Y * panSpeed);
            InvalidateVisual();
        }

        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Brush.Parse("#15171C"), new Rect(Bounds.Size));

        if (graph is null)
            return;

        using var _ = context.PushTransform(Matrix.CreateScale(zoom, zoom) * Matrix.CreateTranslation(pan.X, pan.Y));

        var typeface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var smallType = new Typeface(FontFamily.Default);

        // 1. Draw comments behind nodes
        foreach (var comment in graph.Comments)
        {
            var crect = new Rect(comment.Location, new Size(comment.Width, comment.Height));
            var pen = new Pen(ReferenceEquals(comment, selectedComment) ? Brush.Parse("#4FA3FF") : comment.BorderBrush, 1.5);
            context.DrawRectangle(comment.BackgroundBrush, pen, crect, 6, 6);
            context.DrawRectangle(comment.HeaderBrush, null, new Rect(crect.X, crect.Y, crect.Width, 24), 6, 6);
            var label = new FormattedText(comment.Text ?? "Comment", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 11, Brushes.Black)
            {
                MaxTextWidth = Math.Max(20, crect.Width - 12),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis
            };
            context.DrawText(label, new Point(crect.X + 6, crect.Y + 5));
        }

        var nodeById = new Dictionary<uint, NodeViewModel>(graph.Nodes.Count);
        foreach (var n in graph.Nodes)
            nodeById[n.UniqueId] = n;

        // 2. Draw connections
        var edgePen = new Pen(Brush.Parse("#6C7A89"), 1.6);
        foreach (var conn in graph.Connections)
        {
            if (conn.Source is null || conn.Target is null) continue;
            if (!nodeById.TryGetValue(conn.Source.OwnerId, out var srcNode)) continue;
            if (!nodeById.TryGetValue(conn.Target.OwnerId, out var dstNode)) continue;

            var p0 = GetSocketWorldPos(srcNode, conn.Source);
            var p3 = GetSocketWorldPos(dstNode, conn.Target);
            DrawWire(context, edgePen, p0, p3);
        }

        // 3. Draw active drag-to-connect preview wire
        if (wiringSource is not null)
        {
            var previewPen = new Pen(Brush.Parse("#4FA3FF"), 2.0, DashStyle.Dash);
            DrawWire(context, previewPen, wiringSourceWorld, wiringCurrentWorld);
        }

        // 4. Draw nodes
        var bodyBrush = Brush.Parse("#232730");
        var headerBrush = Brush.Parse("#2E384A");
        var borderPen = new Pen(Brush.Parse("#454B59"), 1.2);
        var selectedPen = new Pen(Brush.Parse("#4FA3FF"), 2.2);

        foreach (var node in graph.Nodes)
        {
            var rect = GetNodeRect(node);
            var pen = ReferenceEquals(node, selectedNode) ? selectedPen : borderPen;
            context.DrawRectangle(bodyBrush, pen, rect, 5, 5);
            context.DrawRectangle(headerBrush, null, new Rect(rect.X, rect.Y, rect.Width, NodeHeaderHeight), 5, 5);

            var title = new FormattedText(
                $"[{node.UniqueId}] {node.Title}",
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                11,
                Brushes.White)
            {
                MaxTextWidth = Math.Max(20, rect.Width - 12),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis
            };
            context.DrawText(title, new Point(rect.X + 6, rect.Y + 6));

            for (var i = 0; i < node.Input.Count; i++)
            {
                var y = rect.Y + NodeHeaderHeight + i * SocketRowHeight + 4;
                context.DrawEllipse(Brush.Parse("#9CDCFE"), null, new Point(rect.X, y + 6), 4.0, 4.0);
                var lbl = new FormattedText(node.Input[i].Title ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, smallType, 10, Brush.Parse("#CBD5E1"))
                {
                    MaxTextWidth = rect.Width / 2 - 10,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis
                };
                context.DrawText(lbl, new Point(rect.X + 8, y));
            }

            for (var i = 0; i < node.Output.Count; i++)
            {
                var y = rect.Y + NodeHeaderHeight + i * SocketRowHeight + 4;
                context.DrawEllipse(Brush.Parse("#CE9178"), null, new Point(rect.Right, y + 6), 4.0, 4.0);
                var lbl = new FormattedText(node.Output[i].Title ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, smallType, 10, Brush.Parse("#CBD5E1"))
                {
                    MaxTextWidth = rect.Width / 2 - 10,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis
                };
                context.DrawText(lbl, new Point(rect.Right - lbl.Width - 8, y));
            }
        }
    }

    private static void DrawWire(DrawingContext context, Pen pen, Point p0, Point p3)
    {
        var dx = Math.Max(40, Math.Abs(p3.X - p0.X) * 0.45);
        var geo = new StreamGeometry();
        using (var gc = geo.Open())
        {
            gc.BeginFigure(p0, false);
            gc.CubicBezierTo(new Point(p0.X + dx, p0.Y), new Point(p3.X - dx, p3.Y), p3);
            gc.EndFigure(false);
        }
        context.DrawGeometry(null, pen, geo);
    }
}
