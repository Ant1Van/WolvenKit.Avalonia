using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Splat;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Controls;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.GraphEditor;
using WolvenKit.App.ViewModels.GraphEditor.Nodes;
using WolvenKit.App.ViewModels.GraphEditor.Nodes.Behavior;
using WolvenKit.App.ViewModels.GraphEditor.Nodes.Quest;
using WolvenKit.App.ViewModels.GraphEditor.Nodes.Quest.Internal;
using WolvenKit.App.ViewModels.GraphEditor.Nodes.Scene;
using WolvenKit.App.ViewModels.GraphEditor.Nodes.Scene.Internal;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Common;
using WolvenKit.Common.Model;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.Desktop.Views.GraphEditor;
using WolvenKit.Desktop.Views.Templates;
using WolvenKit.RED4.Types;
using Point = Avalonia.Point;
using Rect = Avalonia.Rect;

namespace WolvenKit.Desktop;

/// <summary>
/// 1:1 Avalonia port of upstream WolvenKit/Views/GraphEditor/GraphEditorView.xaml(.cs).
/// Full-bleed Nodify-style 2D node-graph canvas with 20px/160px tiled vector grid,
/// colored GraphNodeStyling headers/bodies, floating Node ID & Notable/Player pills,
/// floating GraphActionPalette, comment groups, and upstream context menus.
/// </summary>
public sealed class GraphEditorView : UserControl
{
    private static readonly (string Name, string Color)[] s_commentColorPresets =
    [
        ("Yellow", "#FFFFD400"),
        ("Green", "#FF5BB85B"),
        ("Blue", "#FF3FA7FF"),
        ("Purple", "#FFB77AFF"),
        ("Pink", "#FFFF80C8"),
        ("Red", "#FFFF5C5C"),
        ("Gray", "#FFAAAAAA"),
        ("Orange", "#FFFF9F1C")
    ];

    private static readonly string[] s_commonBehaviorNodeTypeNames =
    [
        nameof(AIbehaviorSelectorTreeNodeDefinition),
        nameof(AIbehaviorSequenceTreeNodeDefinition),
        nameof(AIbehaviorParallelNodeDefinition),
        nameof(AIbehaviorIfElseNodeDefinition),
        nameof(AIbehaviorRepeatNodeDefinition),
        nameof(AIbehaviorInstantTaskNodeDefinition),
        nameof(AIbehaviorMonitorTaskNodeDefinition),
        nameof(AIbehaviorInstantConditionNodeDefinition),
        nameof(AIbehaviorMonitorConditionNodeDefinition),
        nameof(AIbehaviorSubtreeDefinition),
        nameof(AIbehaviorIncludedTreeDefinition),
        nameof(AIbehaviorIdleTreeNodeDefinition),
        nameof(AIbehaviorSucceederNodeDefinition),
        nameof(AIbehaviorFailerNodeDefinition)
    ];

    private RedGraph? _graph;
    private RedDocumentViewModel? _parentDocument;
    private bool _isReadOnly;
    private readonly RedTypeTemplateService? _redTypeTemplateService;
    private readonly ILoggerService? _loggerService;
    private readonly AppViewModel? _appViewModel;
    private RedTypeTemplateDropdownViewModel? _nodeTemplateOptions;

    private readonly Grid _rootGrid;
    private readonly GraphCanvasControl _canvas;
    private readonly Canvas _overlayCanvas;
    private readonly Border _paletteDismissBackdrop;
    private readonly GraphActionPalette _actionPalette;
    private readonly TextBox _commentInlineEditor;
    private GraphCommentViewModel? _editingComment;
    private Point _actionPaletteGraphPos;

    public event Action<NodeViewModel>? NodeDoubleClicked;
    public event EventHandler<RedGraph?>? SourceChanged;

    /// <summary>Kept for API compatibility with graph document hosts; upstream canvas is always full-bleed.</summary>
    public bool ShowSidePanel { get; set; }

    public RedGraph? Source
    {
        get => _graph;
        set => Attach(value);
    }

    public GraphEditorView()
    {
        _redTypeTemplateService = Locator.Current.GetService<RedTypeTemplateService>();
        _loggerService = Locator.Current.GetService<ILoggerService>();
        _appViewModel = Locator.Current.GetService<AppViewModel>();

        Background = Brush.Parse("#161616");
        Focusable = true;

        _canvas = new GraphCanvasControl();

        _paletteDismissBackdrop = new Border
        {
            Background = Brushes.Transparent,
            IsVisible = false
        };
        _paletteDismissBackdrop.PointerPressed += (_, e) =>
        {
            CloseActionPalette();
            e.Handled = true;
        };

        _actionPalette = new GraphActionPalette { IsVisible = false };
        _actionPalette.DismissRequested += (_, _) => CloseActionPalette();
        _actionPalette.ActionExecuted += (_, _) =>
        {
            CloseActionPalette();
            MarkDirtyAndRefresh();
        };

        _commentInlineEditor = new TextBox
        {
            IsVisible = false,
            Background = Brush.Parse("#DD1F1F1F"),
            Foreground = Brushes.White,
            BorderBrush = Brush.Parse("#FFEA0A"),
            BorderThickness = new Thickness(1),
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(4, 2)
        };
        _commentInlineEditor.LostFocus += (_, _) => CommitCommentEdit();
        _commentInlineEditor.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                CommitCommentEdit();
                e.Handled = true;
            }
        };

        _overlayCanvas = new Canvas { IsHitTestVisible = true };
        _overlayCanvas.Children.Add(_actionPalette);
        _overlayCanvas.Children.Add(_commentInlineEditor);

        _rootGrid = new Grid
        {
            Background = Brush.Parse("#161616"),
            ClipToBounds = true
        };
        _rootGrid.Children.Add(_canvas);
        _rootGrid.Children.Add(_paletteDismissBackdrop);
        _rootGrid.Children.Add(_overlayCanvas);
        Content = _rootGrid;

        DataContextChanged += (_, _) =>
        {
            if (_graph is null && DataContext is not null)
                Attach(DataContext);
        };

        _canvas.NodeSelected += node =>
        {
            NodeSelectionService.Instance.SelectedNode = node;
        };
        _canvas.SelectionCleared += () =>
        {
            if (_graph is not null && NodeSelectionService.Instance.SelectedNode is { } sel && _graph.Nodes.Contains(sel))
                NodeSelectionService.Instance.SelectedNode = null;
        };
        _canvas.NodeDoubleClicked += node => NodeDoubleClicked?.Invoke(node);
        _canvas.CommentDoubleClicked += StartCommentEdit;
        _canvas.GraphMutated += MarkDirtyAndRefresh;
        _canvas.ContextRequested += OnCanvasContextRequested;

        KeyDown += OnEditorKeyDown;
    }

    public void OpenActionPaletteAtViewportCenter()
    {
        if (_graph?.GraphType is not (RedGraphType.Quest or RedGraphType.Scene))
            return;
        var screenPos = new Point(
            Math.Max(8, (Bounds.Width - GraphActionPalette.MainPanelWidth) / 2),
            Math.Max(8, (Bounds.Height - 500) / 2));
        OpenGraphActionPalette(_canvas.GetViewportCenterWorld(), screenPos);
    }

    public bool AddCommentFromCurrentCursor()
    {
        if (_graph is null || _isReadOnly || _graph.GraphType is not (RedGraphType.Quest or RedGraphType.Scene))
            return false;
        var sel = _canvas.GetSelectedNodesSnapshot().Cast<object>().ToList();
        var comment = _graph.AddComment(_canvas.GetViewportCenterWorld(), sel);
        _canvas.SelectComment(comment);
        MarkDirtyAndRefresh();
        return true;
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
        if (ReferenceEquals(_graph, next))
            return;

        UnsubscribeGraph(_graph);
        CloseActionPalette();
        CommitCommentEdit();

        _graph = next;
        _parentDocument = parent;
        _isReadOnly = parent?.IsReadOnly ?? false;
        _canvas.IsReadOnly = _isReadOnly;

        if (_graph is not null)
        {
            if (_graph.Nodes.Count > 1 && _graph.Nodes.All(n => n.Location.X == 0 && n.Location.Y == 0))
            {
                try { _graph.ArrangeNodes(); } catch { }
            }
            SubscribeGraph(_graph);
        }

        _canvas.SetGraph(_graph);
        SourceChanged?.Invoke(this, _graph);
    }

    private void SubscribeGraph(RedGraph graph)
    {
        graph.Nodes.CollectionChanged += OnGraphCollectionChanged;
        graph.Connections.CollectionChanged += OnGraphCollectionChanged;
        graph.Comments.CollectionChanged += OnGraphCollectionChanged;
    }

    private void UnsubscribeGraph(RedGraph? graph)
    {
        if (graph is null) return;
        graph.Nodes.CollectionChanged -= OnGraphCollectionChanged;
        graph.Connections.CollectionChanged -= OnGraphCollectionChanged;
        graph.Comments.CollectionChanged -= OnGraphCollectionChanged;
    }

    private void OnGraphCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() => _canvas.InvalidateVisual(), DispatcherPriority.Render);
    }

    private void MarkDirtyAndRefresh()
    {
        _parentDocument?.SetIsDirty(true);
        _canvas.InvalidateVisual();
    }

    private void SelectNodeById(uint nodeId)
    {
        if (_graph is null) return;
        var found = _graph.Nodes.FirstOrDefault(n => n.UniqueId == nodeId);
        if (found is not null)
        {
            _canvas.SelectNode(found);
            NodeSelectionService.Instance.SelectedNode = found;
        }
    }

    private void ArrangeNodes()
    {
        if (_graph is null) return;
        _graph.ArrangeNodes();
        _graph.GraphStateSave();
        _graph.GraphCommentStateSave();
        _canvas.FitToScreen();
        _canvas.InvalidateVisual();
    }

    private void ToggleAllSockets()
    {
        if (_graph?.Nodes is null || _graph.Nodes.Count == 0) return;
        var newState = !_graph.Nodes[0].ShowUnusedSockets;
        foreach (var node in _graph.Nodes)
            node.ShowUnusedSockets = newState;
        _graph.GraphStateSave();
        _canvas.InvalidateVisual();
    }

    private void StartCommentEdit(GraphCommentViewModel comment)
    {
        if (_isReadOnly) return;
        _editingComment = comment;
        comment.IsEditing = true;
        var screenTopLeft = _canvas.WorldToScreen(comment.Location);
        var width = Math.Max(140, comment.Width * _canvas.Zoom);
        Canvas.SetLeft(_commentInlineEditor, Math.Max(4, screenTopLeft.X));
        Canvas.SetTop(_commentInlineEditor, Math.Max(4, screenTopLeft.Y));
        _commentInlineEditor.Width = width;
        _commentInlineEditor.Text = comment.Text ?? string.Empty;
        _commentInlineEditor.IsVisible = true;
        Dispatcher.UIThread.Post(() =>
        {
            _commentInlineEditor.Focus();
            _commentInlineEditor.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void CommitCommentEdit()
    {
        if (_editingComment is null) return;
        _editingComment.Text = _commentInlineEditor.Text ?? string.Empty;
        _editingComment.IsEditing = false;
        _editingComment = null;
        _commentInlineEditor.IsVisible = false;
        _graph?.GraphCommentStateSave();
        MarkDirtyAndRefresh();
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (_graph is null || e.Source is TextBox) return;

        var ctrlOrCmd = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);

        if (e.Key == Key.Space && !_isReadOnly && _graph.GraphType is RedGraphType.Quest or RedGraphType.Scene)
        {
            OpenActionPaletteAtViewportCenter();
            e.Handled = true;
        }
        else if (e.Key == Key.C && ctrlOrCmd && _canvas.SelectedNode is { } copyNode)
        {
            GraphClipboardManager.CopyNode(copyNode, _graph.GraphType);
            e.Handled = true;
        }
        else if (e.Key == Key.V && ctrlOrCmd && !_isReadOnly && GraphClipboardManager.CanPaste(_graph.GraphType))
        {
            if (GraphClipboardManager.GetCopiedData() is { } copied)
            {
                _graph.PasteNode(copied, _canvas.GetViewportCenterWorld());
                MarkDirtyAndRefresh();
            }
            e.Handled = true;
        }
        else if (e.Key == Key.C && !ctrlOrCmd && e.KeyModifiers == KeyModifiers.None && !_isReadOnly)
        {
            if (AddCommentFromCurrentCursor())
                e.Handled = true;
        }
        else if (e.Key == Key.F && !ctrlOrCmd && e.KeyModifiers == KeyModifiers.None)
        {
            _canvas.FitToScreen();
            e.Handled = true;
        }
        else if (e.Key is Key.Delete or Key.Back && !_isReadOnly)
        {
            DeleteSelection();
            e.Handled = true;
        }
    }

    private void DeleteSelection()
    {
        if (_graph is null || _isReadOnly) return;
        if (_canvas.SelectedConnection is { } conn)
        {
            RemoveConnection(conn);
            _canvas.ClearSelection();
            MarkDirtyAndRefresh();
            return;
        }
        if (_canvas.SelectedComment is { } comment)
        {
            _graph.RemoveCommentCommand.Execute(comment);
            _canvas.ClearSelection();
            MarkDirtyAndRefresh();
            return;
        }
        var selected = _canvas.GetSelectedNodesSnapshot();
        if (selected.Count > 1)
        {
            _graph.RemoveNodes(selected.Cast<object>().ToList());
            _canvas.ClearSelection();
            MarkDirtyAndRefresh();
        }
        else if (selected.Count == 1)
        {
            _graph.RemoveNode(selected[0]);
            _canvas.ClearSelection();
            MarkDirtyAndRefresh();
        }
    }

    private void RemoveConnection(ConnectionViewModel conn)
    {
        if (_graph is null) return;
        if (conn is QuestConnectionViewModel qConn)
            _graph.RemoveQuestConnectionPublic(qConn);
        else if (conn is SceneConnectionViewModel sConn)
            _graph.RemoveSceneConnectionPublic(sConn);
        else if (_graph.GraphType == RedGraphType.Behavior && _graph.CanEditBehaviorChildConnection(conn))
            _graph.DeleteBehaviorChild(conn);
        else if (conn.Source is not null)
            _graph.DisconnectCommand.Execute(conn.Source);
    }

    #region Context Menus & GraphActionPalette (1:1 to upstream GraphEditorView.xaml.cs)

    private void OnCanvasContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_graph is null) return;

        var screenPos = e.TryGetPosition(_canvas, out var p)
            ? p
            : new Point(_canvas.Bounds.Width / 2, _canvas.Bounds.Height / 2);
        var worldPos = _canvas.ScreenToWorld(screenPos);

        // 1. Socket right-click -> disconnect
        if (!_isReadOnly && _canvas.HitTestSocketPublic(worldPos) is { } sock)
        {
            var menu = new ContextMenu();
            menu.ItemsSource = new object[]
            {
                CreateMenuItem($"Disconnect '{sock.Title}'", "LinkOff", "WolvenKitRed", () =>
                {
                    _graph.DisconnectCommand.Execute(sock);
                    MarkDirtyAndRefresh();
                })
            };
            menu.Open(_canvas);
            e.Handled = true;
            return;
        }

        // 2. Node right-click -> exact upstream Node_ContextMenuOpening
        if (_canvas.HitTestNodePublic(worldPos) is { } hitNode)
        {
            if (!_canvas.IsNodeSelected(hitNode))
            {
                _canvas.SelectNode(hitNode);
                NodeSelectionService.Instance.SelectedNode = hitNode;
            }
            OpenNodeContextMenu(hitNode);
            e.Handled = true;
            return;
        }

        // 3. Connection right-click -> disconnect / behavior child menu
        if (!_isReadOnly && _canvas.HitTestConnectionPublic(worldPos) is { } hitConn)
        {
            _canvas.SelectConnection(hitConn);
            OpenConnectionContextMenu(hitConn);
            e.Handled = true;
            return;
        }

        // 4. Comment right-click -> exact upstream Comment_ContextMenuOpening
        if (_canvas.HitTestCommentPublic(worldPos) is { } hitComment)
        {
            _canvas.SelectComment(hitComment);
            OpenCommentContextMenu(hitComment, worldPos, screenPos);
            e.Handled = true;
            return;
        }

        // 5. Empty canvas right-click: Quest/Scene -> floating GraphActionPalette; Behavior -> context menu
        if (_graph.GraphType is RedGraphType.Quest or RedGraphType.Scene && !_isReadOnly)
        {
            OpenGraphActionPalette(worldPos, screenPos);
            e.Handled = true;
            return;
        }

        OpenEmptyCanvasContextMenu(worldPos);
        e.Handled = true;
    }

    private void OpenEmptyCanvasContextMenu(Point worldPos)
    {
        if (_graph is null) return;
        var items = new List<object>();

        if (!_isReadOnly && _graph.GraphType == RedGraphType.Behavior && _graph.CanCreateBehaviorRoot())
        {
            var addMenu = CreateCategoryMenuItem("Add Node", "Plus");
            AddBehaviorNodeCreationItems(addMenu, type =>
            {
                var nodeId = _graph.CreateBehaviorRoot(type, worldPos);
                SelectNodeById(nodeId);
                MarkDirtyAndRefresh();
            });
            items.Add(addMenu);
        }

        items.Add(CreateMenuItem("Arrange Items", "ViewDashboard", null, ArrangeNodes));
        items.Add(CreateMenuItem("Hide/unhide sockets", "Eye", null, ToggleAllSockets));
        items.Add(CreateMenuItem("Fit to Screen", "FitToPageOutline", null, () => _canvas.FitToScreen()));

        if (!_isReadOnly && GraphClipboardManager.CanPaste(_graph.GraphType))
        {
            items.Add(new Separator());
            items.Add(CreateMenuItem("Paste Node", "ContentPaste", "WolvenKitGreen", () =>
            {
                if (GraphClipboardManager.GetCopiedData() is { } copiedData)
                {
                    _graph.PasteNode(copiedData, worldPos);
                    MarkDirtyAndRefresh();
                }
            }));
        }

        var menu = new ContextMenu { ItemsSource = items };
        menu.Open(_canvas);
    }

    private void OpenConnectionContextMenu(ConnectionViewModel conn)
    {
        if (_graph is null) return;
        var items = new List<object>();

        if (_graph.GraphType == RedGraphType.Behavior && _graph.CanEditBehaviorChildConnection(conn))
        {
            if (_graph.CanMoveBehaviorChild(conn, -1))
                items.Add(CreateMenuItem("Move Child Up", "ArrowUp", null, () => { _graph.MoveBehaviorChild(conn, -1); MarkDirtyAndRefresh(); }));
            if (_graph.CanMoveBehaviorChild(conn, 1))
                items.Add(CreateMenuItem("Move Child Down", "ArrowDown", null, () => { _graph.MoveBehaviorChild(conn, 1); MarkDirtyAndRefresh(); }));

            var replaceMenu = CreateCategoryMenuItem("Replace Child", "SwapHorizontal");
            AddBehaviorNodeCreationItems(replaceMenu, type => { _graph.ReplaceBehaviorChild(conn, type); MarkDirtyAndRefresh(); });
            items.Add(replaceMenu);

            var wrapMenu = CreateCategoryMenuItem("Wrap Child", "PackageVariant");
            AddBehaviorNodeCreationItems(wrapMenu, type => { _graph.WrapBehaviorChild(conn, type); MarkDirtyAndRefresh(); }, _graph.GetBehaviorWrapperNodeTypes());
            items.Add(wrapMenu);

            items.Add(new Separator());
            items.Add(CreateMenuItem("Delete Child", "Delete", "WolvenKitRed", () => { _graph.DeleteBehaviorChild(conn); MarkDirtyAndRefresh(); }));
        }
        else
        {
            items.Add(CreateMenuItem("Disconnect", "LinkOff", "WolvenKitRed", () =>
            {
                RemoveConnection(conn);
                MarkDirtyAndRefresh();
            }));
        }

        var menu = new ContextMenu { ItemsSource = items };
        menu.Open(_canvas);
    }

    private void OpenCommentContextMenu(GraphCommentViewModel comment, Point worldPos, Point screenPos)
    {
        if (_graph is null) return;
        var items = new List<object>();

        if (!_isReadOnly && _graph.GraphType is RedGraphType.Quest or RedGraphType.Scene)
        {
            items.Add(CreateMenuItem("Add Node ...", "Plus", null, () =>
                Dispatcher.UIThread.Post(() => OpenGraphActionPalette(worldPos, screenPos))));
            items.Add(new Separator());
        }

        if (!_isReadOnly)
        {
            var colorMenu = CreateCategoryMenuItem("Change Color", "Palette", "WolvenKitYellow");
            var colorItems = new List<object>();
            foreach (var (name, colorHex) in s_commentColorPresets)
            {
                var swatch = new Rectangle
                {
                    Width = 12,
                    Height = 12,
                    Fill = TryParseBrush(colorHex, Brushes.Gold),
                    Stroke = Brushes.White,
                    StrokeThickness = 0.5
                };
                var ci = new MenuItem { Header = name, Icon = swatch };
                ci.Click += (_, _) =>
                {
                    comment.AccentColor = colorHex;
                    _graph.GraphCommentStateSave();
                    MarkDirtyAndRefresh();
                };
                colorItems.Add(ci);
            }
            colorMenu.ItemsSource = colorItems;
            items.Add(colorMenu);

            items.Add(CreateMenuItem("Edit Comment Text", "Pencil", null, () => StartCommentEdit(comment)));
            items.Add(CreateMenuItem("Reset Comment Size", "Resize", "WolvenKitYellow", () =>
            {
                comment.ResetSize();
                _graph.GraphCommentStateSave();
                MarkDirtyAndRefresh();
            }));
            items.Add(new Separator());
            items.Add(CreateMenuItem("Delete Comment", "Delete", "WolvenKitRed", () =>
            {
                _graph.RemoveCommentCommand.Execute(comment);
                _canvas.ClearSelection();
                MarkDirtyAndRefresh();
            }));
        }

        var menu = new ContextMenu { ItemsSource = items };
        menu.Open(_canvas);
    }

    private void OpenNodeContextMenu(NodeViewModel nvm)
    {
        if (_graph is null) return;
        var items = new List<object>();

        if (_graph.GraphType == RedGraphType.Behavior)
        {
            if (!_isReadOnly && nvm is BehaviorNodeViewModel behaviorNode && _graph.CanAddBehaviorChild(behaviorNode))
            {
                var addChildMenu = CreateCategoryMenuItem("Add Child", "FolderOutline");
                AddBehaviorNodeCreationItems(addChildMenu, type =>
                {
                    var nodeId = _graph.AddBehaviorChild(behaviorNode, type);
                    SelectNodeById(nodeId);
                    MarkDirtyAndRefresh();
                });
                items.Add(addChildMenu);
                items.Add(new Separator());
            }

            var toggleBehaviorText = nvm.ShowUnusedSockets ? "Hide Structural Slots" : "Show Structural Slots";
            items.Add(CreateMenuItem(toggleBehaviorText, "Eye", "WolvenKitYellow", () =>
            {
                nvm.ShowUnusedSockets = !nvm.ShowUnusedSockets;
                _graph.GraphStateSave();
                _canvas.InvalidateVisual();
            }));

            new ContextMenu { ItemsSource = items }.Open(_canvas);
            return;
        }

        var selectedNodes = _canvas.GetSelectedNodesSnapshot();
        if (!_isReadOnly && selectedNodes.Count > 1)
        {
            items.Add(CreateMenuItem("Destroy Nodes", "CloseBoxOutline", "WolvenKitRed", () =>
            {
                _graph.RemoveNodes(selectedNodes.Cast<object>().ToList());
                _canvas.ClearSelection();
                MarkDirtyAndRefresh();
            }));
            if (_graph.GraphType == RedGraphType.Quest)
            {
                items.Add(CreateMenuItem("Convert to Phase", "FolderOutline", "WolvenKitRed", () =>
                {
                    _graph.CreatePhaseFromSelection(selectedNodes.Cast<object>().ToList());
                    MarkDirtyAndRefresh();
                }));
            }
            new ContextMenu { ItemsSource = items }.Open(_canvas);
            return;
        }

        if (!_isReadOnly)
        {
            if (nvm is IDynamicInputNode dynamicInput)
            {
                items.Add(CreateMenuItem("Add Input", "PlusCircle", null, () => { dynamicInput.AddInput(); MarkDirtyAndRefresh(); }));
                items.Add(new Separator());
            }
            if (nvm is IDynamicOutputNode dynamicOutput)
            {
                var label = dynamicOutput is scnSectionNodeWrapper ? "Add Event Socket" : "Add Output";
                items.Add(CreateMenuItem(label, "PlusCircle", null, () => { dynamicOutput.AddOutput(); MarkDirtyAndRefresh(); }));
                items.Add(new Separator());
            }
            if (nvm is scnChoiceNodeWrapper choice)
            {
                items.Add(CreateMenuItem("Add Choice", "PlusCircle", null, () => { choice.AddChoice(); MarkDirtyAndRefresh(); }));
                items.Add(new Separator());
            }
            if (nvm is questSwitchNodeDefinitionWrapper switchNode)
            {
                items.Add(CreateMenuItem("Add Case", "PlusCircle", null, () => { switchNode.AddCondition(); MarkDirtyAndRefresh(); }));
                items.Add(new Separator());
            }
            if (nvm is IGraphProvider graphProvider)
            {
                items.Add(CreateMenuItem("Recalculate sockets", "Play", "WolvenKitGreen", () => { _graph.RecalculateSockets(graphProvider); MarkDirtyAndRefresh(); }));
                items.Add(new Separator());
            }
            if (nvm is questPhaseNodeDefinitionWrapper phaseNode)
            {
                items.Add(CreateMenuItem("Unpack phase", "PackageUp", "WolvenKitRed", () => { _graph.UnpackPhase(phaseNode); MarkDirtyAndRefresh(); }));
                items.Add(new Separator());
            }
        }

        var toggleSocketsText = nvm.ShowUnusedSockets ? "Hide Unused Sockets" : "Show Unused Sockets";
        items.Add(CreateMenuItem(toggleSocketsText, "Eye", "WolvenKitYellow", () =>
        {
            nvm.ShowUnusedSockets = !nvm.ShowUnusedSockets;
            _graph.GraphStateSave();
            _canvas.InvalidateVisual();
        }));

        if (nvm is questSceneNodeDefinitionWrapper sceneNode)
        {
            items.Add(CreateMenuItem("Add Scene To Project", "ArrowLeftCircle", "WolvenKitYellow", () => sceneNode.AddSceneToProject()));
            items.Add(new Separator());
        }

        if (!_isReadOnly)
        {
            items.Add(CreateMenuItem("Duplicate Node", "ContentDuplicate", "WolvenKitYellow", () => { _graph.DuplicateNode(nvm); MarkDirtyAndRefresh(); }));
        }
        items.Add(CreateMenuItem("Copy Node", "ContentCopy", "WolvenKitYellow", () => GraphClipboardManager.CopyNode(nvm, _graph.GraphType)));

        var templateData = nvm.Data is scnQuestNode sqn ? (IRedType?)sqn.QuestNode?.Chunk : nvm.Data;
        if (templateData is not null && _redTypeTemplateService is not null && _appViewModel is not null && RedTypeTemplateService.IsTypeTemplatable(templateData.GetType()))
        {
            items.Add(CreateMenuItem("Create Template from Node", "ContentSaveOutline", "WolvenKitPurple", async () =>
                await _appViewModel.SetActiveDialog(new CreateTemplateFromChunkDialogViewModel(templateData, _redTypeTemplateService, _appViewModel))));
        }

        if (!_isReadOnly)
        {
            if (_graph.GraphType == RedGraphType.Scene && nvm is BaseSceneViewModel sceneVm)
            {
                items.Add(CreateMenuItem("Detach Node", "LinkOff", "WolvenKitYellow", () => DetachNode(nvm)));
                if (sceneVm is not (scnStartNodeWrapper or scnEndNodeWrapper))
                {
                    if (sceneVm is scnDeletionMarkerNodeWrapper)
                    {
                        items.Add(CreateMenuItem("Destroy Deletion Marker", "CloseBoxOutline", "WolvenKitRed", () => { _graph.RemoveNode(sceneVm); MarkDirtyAndRefresh(); }));
                    }
                    else
                    {
                        items.Add(CreateMenuItem("Delete Node", "Delete", "WolvenKitRed", () => { _graph.ReplaceNodeWithDeletionMarker(sceneVm); MarkDirtyAndRefresh(); }));
                        items.Add(CreateMenuItem("Destroy Node", "CloseBoxOutline", "WolvenKitRed", () => { _graph.RemoveNode(sceneVm); MarkDirtyAndRefresh(); }));
                    }
                }
            }
            else if (_graph.GraphType == RedGraphType.Quest && nvm is BaseQuestViewModel questVm)
            {
                items.Add(CreateMenuItem("Detach Node", "LinkOff", "WolvenKitYellow", () => DetachNode(nvm)));
                if (questVm is not (questStartNodeDefinitionWrapper or questEndNodeDefinitionWrapper))
                {
                    var useMarker = questVm.Data is questSignalStoppingNodeDefinition
                        || questVm.Data.GetType() == typeof(questSwitchNodeDefinition)
                        || questVm.Data.GetType() == typeof(questFlowControlNodeDefinition);
                    if (questVm is questDeletionMarkerNodeDefinitionWrapper)
                    {
                        items.Add(CreateMenuItem("Destroy Deletion Marker", "CloseBoxOutline", "WolvenKitRed", () => { _graph.RemoveNode(questVm); MarkDirtyAndRefresh(); }));
                    }
                    else if (useMarker)
                    {
                        items.Add(CreateMenuItem("Delete Node", "Delete", "WolvenKitRed", () => { _graph.ReplaceNodeWithQuestDeletionMarker(questVm); MarkDirtyAndRefresh(); }));
                        items.Add(CreateMenuItem("Destroy Node", "CloseBoxOutline", "WolvenKitRed", () => { _graph.RemoveNode(questVm); MarkDirtyAndRefresh(); }));
                    }
                    else
                    {
                        items.Add(CreateMenuItem("Destroy Node", "CloseBoxOutline", "WolvenKitRed", () => { _graph.RemoveNode(questVm); MarkDirtyAndRefresh(); }));
                    }
                }
            }
            else
            {
                items.Add(CreateMenuItem("Destroy Node", "CloseBoxOutline", "WolvenKitRed", () => { _graph.RemoveNode(nvm); MarkDirtyAndRefresh(); }));
            }
        }

        if (_graph.GraphType == RedGraphType.Scene)
        {
            items.Add(new Separator());
            items.Add(CreateMenuItem("What do these mean?", "Information", "WolvenKitYellow", () =>
            {
                try { Process.Start(new ProcessStartInfo("https://wiki.redmodding.org/wolvenkit/wolvenkit-app/editor/scene-editor") { UseShellExecute = true }); }
                catch { }
            }));
        }

        new ContextMenu { ItemsSource = items }.Open(_canvas);
    }

    private void DetachNode(NodeViewModel node)
    {
        if (_graph is null) return;
        foreach (var inp in node.Input.ToList())
            _graph.DisconnectCommand.Execute(inp);
        foreach (var outp in node.Output.ToList())
            _graph.DisconnectCommand.Execute(outp);
        MarkDirtyAndRefresh();
    }

    private void OpenGraphActionPalette(Point graphPos, Point screenPos)
    {
        if (_graph?.GraphType is not (RedGraphType.Quest or RedGraphType.Scene))
            return;

        EnsureNodeTemplateOptions();
        _nodeTemplateOptions?.RefreshFromRegistry();
        _actionPaletteGraphPos = graphPos;

        var left = Math.Clamp(screenPos.X, 4, Math.Max(4, Bounds.Width - GraphActionPalette.MainPanelWidth - 8));
        var top = Math.Clamp(screenPos.Y, 4, Math.Max(4, Bounds.Height - 524));
        Canvas.SetLeft(_actionPalette, left);
        Canvas.SetTop(_actionPalette, top);

        _paletteDismissBackdrop.IsVisible = true;
        _actionPalette.IsVisible = true;
        _actionPalette.Open(
            _graph.GraphType == RedGraphType.Quest ? "All Actions for Quest Graph" : "All Actions for Scene Graph",
            CreateGraphActionPaletteItems(_graph, graphPos));
    }

    private void CloseActionPalette()
    {
        _actionPalette.Close();
        _actionPalette.IsVisible = false;
        _paletteDismissBackdrop.IsVisible = false;
    }

    private void EnsureNodeTemplateOptions()
    {
        if (_nodeTemplateOptions is not null || _redTypeTemplateService is null || _loggerService is null)
            return;
        _nodeTemplateOptions = new RedTypeTemplateDropdownViewModel(_redTypeTemplateService, _loggerService);
    }

    private IReadOnlyList<GraphActionPaletteItem> CreateGraphActionPaletteItems(RedGraph graph, Point position)
    {
        var items = new List<GraphActionPaletteItem>();
        var selected = _canvas.GetSelectedNodesSnapshot();
        var hasSelection = selected.Count > 0;

        items.Add(new GraphActionPaletteItem
        {
            Title = hasSelection ? "Add Comment Around Selection" : "Add Comment",
            Category = "Graph",
            IconKind = "CommentTextOutline",
            SearchText = "comment annotation note",
            Execute = () =>
            {
                var c = graph.AddComment(position, selected.Cast<object>().ToList());
                _canvas.SelectComment(c);
            }
        });
        items.Add(new GraphActionPaletteItem
        {
            Title = "Arrange Items",
            Category = "Graph",
            IconKind = "ViewDashboard",
            SearchText = "layout arrange nodes",
            Execute = ArrangeNodes
        });
        items.Add(new GraphActionPaletteItem
        {
            Title = "Hide/unhide sockets",
            Category = "Graph",
            IconKind = "Eye",
            SearchText = "toggle sockets connectors",
            Execute = ToggleAllSockets
        });

        if (GraphClipboardManager.CanPaste(graph.GraphType))
        {
            items.Add(new GraphActionPaletteItem
            {
                Title = "Paste Node",
                Category = "Graph",
                IconKind = "ContentPaste",
                SearchText = "clipboard paste",
                Execute = () =>
                {
                    if (GraphClipboardManager.GetCopiedData() is { } copied)
                        graph.PasteNode(copied, position);
                }
            });
        }

        var availableTypes = GetNodeCreationTypes(graph);
        var typeMap = availableTypes
            .GroupBy(e => e.Type.Name)
            .ToDictionary(g => g.Key, g => g.First());
        var added = new HashSet<Type>();

        void AddType(string typeName, string category)
        {
            if (typeMap.TryGetValue(typeName, out var entry) && added.Add(entry.Type))
            {
                items.Add(CreateNodePaletteItem(graph, entry.Type, category, position, GraphNodeCreationCatalog.IsSearchOnly(entry.Type)));
            }
        }

        foreach (var typeName in GraphNodeCreationCatalog.CommonTypeNames)
            AddType(typeName, "Common");

        foreach (var category in GraphNodeCreationCatalog.Categories)
        {
            if (category.Name == "Debug" && graph.GraphType == RedGraphType.Scene)
            {
                const string title = "UIManager (Debug Warning)";
                items.Add(new GraphActionPaletteItem
                {
                    Title = title,
                    Subtitle = "Preset scene node",
                    Category = category.Name,
                    SearchText = "debug warning ui manager",
                    Glyph = GraphNodeStyling.GetIconForNodeTitle(title),
                    Execute = () =>
                    {
                        var nodeId = graph.CreateCompositeSceneNode("DebugWarning", typeof(questUIManagerNodeDefinition), position);
                        SelectNodeById(nodeId);
                    }
                });
            }

            foreach (var typeName in category.TypeNames.Where(t => t is not null))
                AddType(typeName!, category.Name);
        }

        foreach (var entry in availableTypes
                     .Where(e => !added.Contains(e.Type))
                     .OrderBy(e => e.Category)
                     .ThenBy(e => GraphNodeStyling.GetTitleForNodeType(e.Type)))
        {
            var cat = entry.Category == "Scene" ? "Other Scene Nodes" : "Other Quest Nodes";
            items.Add(CreateNodePaletteItem(graph, entry.Type, cat, position, GraphNodeCreationCatalog.IsSearchOnly(entry.Type)));
        }

        return items;
    }

    private GraphActionPaletteItem CreateNodePaletteItem(RedGraph graph, Type type, string category, Point position, bool isSearchOnly)
    {
        var title = GraphNodeStyling.GetTitleForNodeType(type);
        var glyph = GraphNodeStyling.GetIconForNodeTitle(title);
        var templateOptions = GetTemplateOptions(type);
        var defaultTemplate = templateOptions.FirstOrDefault(o => o is { Name: "default", Source: RedTypeTemplateSelectionOptionSource.User })
            ?? templateOptions.FirstOrDefault(o => o is { Name: "default", Source: RedTypeTemplateSelectionOptionSource.System })
            ?? templateOptions.First(o => o.Source == RedTypeTemplateSelectionOptionSource.Raw);

        IReadOnlyList<GraphActionPaletteItem> variants = [];
        if (templateOptions.Any(o => o.Source != RedTypeTemplateSelectionOptionSource.Raw))
        {
            variants = templateOptions
                .OrderBy(o => o.Name == "default" ? 0 : o.Source == RedTypeTemplateSelectionOptionSource.Raw ? 2 : 1)
                .ThenBy(o => o.Name)
                .Select(option => new GraphActionPaletteItem
                {
                    Title = option.Name,
                    Subtitle = option.Source switch
                    {
                        RedTypeTemplateSelectionOptionSource.User => "User template",
                        RedTypeTemplateSelectionOptionSource.System => "System template",
                        _ => "No template"
                    },
                    Category = category,
                    SearchText = $"{type.Name} {title} {option.Name} template",
                    Glyph = glyph,
                    ParentTitle = title,
                    IsVariant = true,
                    Execute = () => CreateAndSelectNode(graph, type, position, option)
                })
                .ToList();
        }

        return new GraphActionPaletteItem
        {
            Title = title,
            Subtitle = type.Name,
            Category = category,
            SearchText = type.FullName ?? type.Name,
            Glyph = glyph,
            IsSearchOnly = isSearchOnly,
            Variants = variants,
            Execute = () => CreateAndSelectNode(graph, type, position, defaultTemplate)
        };
    }

    private IReadOnlyList<RedTypeTemplateSelectionOption> GetTemplateOptions(Type type)
    {
        if (_nodeTemplateOptions is not null && _nodeTemplateOptions.TemplatesByType.TryGetValue(type, out var templates))
            return templates;
        return [new RedTypeTemplateSelectionOption("No Template", type, "", RedTypeTemplateSelectionOptionSource.Raw)];
    }

    private void CreateAndSelectNode(RedGraph graph, Type type, Point position, RedTypeTemplateSelectionOption template)
    {
        var nodeId = graph.GraphType switch
        {
            RedGraphType.Quest => graph.CreateQuestNode(type, position, template),
            RedGraphType.Scene => graph.CreateSceneNode(type, position, template),
            _ => 0u
        };
        if (nodeId != 0 && ReferenceEquals(_graph, graph))
            SelectNodeById(nodeId);
    }

    private static List<(Type Type, string Category)> GetNodeCreationTypes(RedGraph graph)
    {
        if (graph.GraphType == RedGraphType.Quest)
            return graph.GetQuestNodeTypes().Select(t => (t, "Quest")).ToList();
        if (graph.GraphType == RedGraphType.Scene)
            return graph.GetSceneNodeTypes().Select(t => (t, "Scene"))
                .Concat(graph.GetQuestNodeTypesForScene().Select(t => (t, "Quest"))).ToList();
        return [];
    }

    private void AddBehaviorNodeCreationItems(MenuItem parentMenu, Action<Type> onCreate, IEnumerable<Type>? typesOverride = null)
    {
        if (_graph is null) return;
        var allTypes = (typesOverride ?? _graph.GetBehaviorNodeTypes()).OrderBy(t => t.Name).ToList();
        var commonSet = new HashSet<string>(s_commonBehaviorNodeTypeNames);
        var items = new List<object>();

        var common = allTypes.Where(t => commonSet.Contains(t.Name)).ToList();
        foreach (var t in common)
            items.Add(CreateMenuItem(FormatBehaviorMenuName(t.Name), "Plus", null, () => onCreate(t)));

        var others = allTypes.Where(t => !commonSet.Contains(t.Name)).ToList();
        if (others.Count > 0)
        {
            items.Add(new Separator());
            var otherMenu = CreateCategoryMenuItem("All Behavior Nodes", "FolderOutline");
            otherMenu.ItemsSource = others.Select(t => CreateMenuItem(FormatBehaviorMenuName(t.Name), "Plus", null, () => onCreate(t))).ToList();
            items.Add(otherMenu);
        }

        parentMenu.ItemsSource = items;
    }

    private static string FormatBehaviorMenuName(string name)
    {
        if (name.StartsWith("AIbehavior", StringComparison.Ordinal))
            name = name["AIbehavior".Length..];
        if (name.EndsWith("Definition", StringComparison.Ordinal))
            name = name[..^"Definition".Length];
        return name;
    }

    private static MenuItem CreateMenuItem(string header, string? iconKind, string? colorResourceKey, Action onClick)
    {
        var item = new MenuItem { Header = header };
        if (!string.IsNullOrEmpty(iconKind))
        {
            IBrush fg = Brushes.White;
            if (!string.IsNullOrEmpty(colorResourceKey)
                && Avalonia.Application.Current?.TryFindResource(colorResourceKey, out var res) == true
                && res is IBrush b)
            {
                fg = b;
            }
            item.Icon = new IconBox
            {
                IconPack = IconPackType.Material,
                Kind = iconKind,
                Size = 14,
                Foreground = fg
            };
        }
        item.Click += (_, _) => onClick();
        return item;
    }

    private static MenuItem CreateCategoryMenuItem(string header, string iconKind, string? colorResourceKey = null)
    {
        IBrush fg = Brushes.White;
        if (!string.IsNullOrEmpty(colorResourceKey)
            && Avalonia.Application.Current?.TryFindResource(colorResourceKey, out var res) == true
            && res is IBrush b)
        {
            fg = b;
        }
        return new MenuItem
        {
            Header = header,
            Icon = new IconBox
            {
                IconPack = IconPackType.Material,
                Kind = iconKind,
                Size = 14,
                Foreground = fg
            }
        };
    }

    private static IBrush TryParseBrush(string hex, IBrush fallback)
    {
        try { return Brush.Parse(hex); }
        catch { return fallback; }
    }

    #endregion
}

/// <summary>
/// High-performance Nodify-styled 2D vector canvas rendering upstream WolvenKit graph aesthetics:
/// - 20x20 minor (#1C1C1C) + 160x160 major (#222222) tiled grid over #161616
/// - Floating monospace NodeIdText + Notable Point (gold) & Player Involved (green) pills above cards
/// - GraphNodeStyling colored header + subtle ContentBackground details + crisp Nodify input/output connectors
/// - Hover-yellow / selected-green connections with Quest PathType variable thickness
/// - Multi-node selection, comment groups with resize grip & inline rename, and drag-to-connect
/// </summary>
internal sealed class GraphCanvasControl : Control
{
    private const double MinNodeWidth = 220;
    private const double MaxNodeWidth = 420;
    private const double HeaderHeight = 32;
    private const double DetailRowHeight = 16;
    private const double SocketRowHeight = 20;
    private const double SocketHitRadius = 11;
    private const double CommentHeaderHeight = 28;
    private const double ResizeGripSize = 14;

    private static readonly IBrush CanvasBg = new ImmutableSolidColorBrush(Color.Parse("#161616"));
    private static readonly IPen MinorGridPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#1C1C1C")), 0.5);
    private static readonly IPen MajorGridPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#222222")), 1.0);
    private static readonly IBrush CardSurfaceBrush = new ImmutableSolidColorBrush(Color.Parse("#252525"));
    private static readonly IBrush DefaultHeaderBrush = new ImmutableSolidColorBrush(Color.Parse("#33666666"));
    private static readonly IBrush DefaultContentBrush = new ImmutableSolidColorBrush(Color.Parse("#11666666"));
    private static readonly IPen DefaultCardBorderPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#3A3A3A")), 1.0);
    private static readonly IPen SelectedCardBorderPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#FFEA0A")), 2.0);
    private static readonly IBrush NodeIdBrush = new ImmutableSolidColorBrush(Color.Parse("#888888"));
    private static readonly IBrush NotableBgBrush = new ImmutableSolidColorBrush(Color.Parse("#CCCC9900"));
    private static readonly IPen NotableBorderPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#DDDD9933")), 1.0);
    private static readonly IBrush PlayerBgBrush = new ImmutableSolidColorBrush(Color.Parse("#CC00AA55"));
    private static readonly IPen PlayerBorderPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#DD44CC77")), 1.0);
    private static readonly IBrush DetailKeyBrush = new ImmutableSolidColorBrush(Color.Parse("#999999"));
    private static readonly IBrush SocketTitleBrush = new ImmutableSolidColorBrush(Color.Parse("#EBEBEB"));
    private static readonly IBrush SocketSubBrush = new ImmutableSolidColorBrush(Color.Parse("#777777"));
    private static readonly IBrush ConnectorConnectedFill = new ImmutableSolidColorBrush(Color.Parse("#52F1FF"));
    private static readonly IPen ConnectorRingPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#EBEBEB")), 1.5);
    private static readonly IImmutableBrush WireNormalBrush = new ImmutableSolidColorBrush(Color.Parse("#7F7F7F"));
    private static readonly IImmutableBrush WireHoverBrush = new ImmutableSolidColorBrush(Color.Parse("#FFEA0A"));
    private static readonly IImmutableBrush WireSelectedBrush = new ImmutableSolidColorBrush(Color.Parse("#28DE55"));
    private static readonly IPen PreviewWirePen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#FFEA0A")), 2.2, new ImmutableDashStyle([4, 3], 0));

    private static readonly Typeface HeaderTypeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
    private static readonly Typeface BodyTypeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);
    private static readonly Typeface PillTypeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
    private static readonly Typeface MonoTypeface = new("Consolas, Menlo, Monaco, monospace", FontStyle.Normal, FontWeight.Normal);

    private RedGraph? _graph;
    private readonly HashSet<NodeViewModel> _selectedNodes = new();
    private NodeViewModel? _primarySelectedNode;
    private GraphCommentViewModel? _selectedComment;
    private ConnectionViewModel? _selectedConnection;
    private ConnectionViewModel? _hoveredConnection;
    private readonly Dictionary<uint, Rect> _nodeRectCache = new();

    private double _zoom = 1.0;
    private Point _pan = new(40, 40);
    private bool _panning;
    private Point _panStart;
    private Point _panOrigin;

    private bool _draggingSelection;
    private readonly Dictionary<NodeViewModel, Point> _dragNodeOrigins = new();
    private GraphCommentViewModel? _draggingComment;
    private GraphCommentViewModel? _resizingComment;
    private Size _resizeOrigin;
    private Point _dragStartPointer;
    private Point _dragOrigin;

    private BaseConnectorViewModel? _wiringSource;
    private Point _wiringSourceWorld;
    private Point _wiringCurrentWorld;

    public bool IsReadOnly { get; set; }
    public double Zoom => _zoom;
    public NodeViewModel? SelectedNode => _primarySelectedNode;
    public GraphCommentViewModel? SelectedComment => _selectedComment;
    public ConnectionViewModel? SelectedConnection => _selectedConnection;

    public event Action<NodeViewModel>? NodeSelected;
    public event Action? SelectionCleared;
    public event Action<NodeViewModel>? NodeDoubleClicked;
    public event Action<GraphCommentViewModel>? CommentDoubleClicked;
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

    public bool IsNodeSelected(NodeViewModel node) => _selectedNodes.Contains(node);

    public IReadOnlyList<NodeViewModel> GetSelectedNodesSnapshot() => _selectedNodes.ToList();

    public void ClearSelection()
    {
        _selectedNodes.Clear();
        _primarySelectedNode = null;
        _selectedComment = null;
        _selectedConnection = null;
        SelectionCleared?.Invoke();
        InvalidateVisual();
    }

    public void SelectNode(NodeViewModel node, bool additive = false)
    {
        if (!additive)
            _selectedNodes.Clear();
        _selectedNodes.Add(node);
        _primarySelectedNode = node;
        _selectedComment = null;
        _selectedConnection = null;
        InvalidateVisual();
    }

    public void SelectComment(GraphCommentViewModel comment)
    {
        _selectedNodes.Clear();
        _primarySelectedNode = null;
        _selectedConnection = null;
        _selectedComment = comment;
        InvalidateVisual();
    }

    public void SelectConnection(ConnectionViewModel conn)
    {
        _selectedNodes.Clear();
        _primarySelectedNode = null;
        _selectedComment = null;
        _selectedConnection = conn;
        InvalidateVisual();
    }

    public Point ScreenToWorld(Point screen) => new((screen.X - _pan.X) / _zoom, (screen.Y - _pan.Y) / _zoom);
    public Point WorldToScreen(Point world) => new(world.X * _zoom + _pan.X, world.Y * _zoom + _pan.Y);

    public Point GetViewportCenterWorld()
    {
        var cx = Bounds.Width > 10 ? Bounds.Width / 2 : 350;
        var cy = Bounds.Height > 10 ? Bounds.Height / 2 : 225;
        return ScreenToWorld(new Point(cx, cy));
    }

    public BaseConnectorViewModel? HitTestSocketPublic(Point world) => HitTestSocket(world)?.Connector;

    public NodeViewModel? HitTestNodePublic(Point world)
    {
        if (_graph is null) return null;
        for (var i = _graph.Nodes.Count - 1; i >= 0; i--)
        {
            if (GetNodeRect(_graph.Nodes[i]).Contains(world))
                return _graph.Nodes[i];
        }
        return null;
    }

    public GraphCommentViewModel? HitTestCommentPublic(Point world)
    {
        if (_graph is null) return null;
        for (var i = _graph.Comments.Count - 1; i >= 0; i--)
        {
            var c = _graph.Comments[i];
            if (new Rect(c.Location, new Size(c.Width, c.Height)).Contains(world))
                return c;
        }
        return null;
    }

    public ConnectionViewModel? HitTestConnectionPublic(Point world)
    {
        if (_graph is null) return null;
        var nodeById = BuildNodeLookup();
        var threshold = 8.0 / Math.Max(0.25, _zoom);
        var thresholdSq = threshold * threshold;

        for (var i = _graph.Connections.Count - 1; i >= 0; i--)
        {
            var conn = _graph.Connections[i];
            if (conn.Source is null || conn.Target is null) continue;
            if (!nodeById.TryGetValue(conn.Source.OwnerId, out var src) || !nodeById.TryGetValue(conn.Target.OwnerId, out var dst))
                continue;

            var p0 = GetSocketWorldPos(src, conn.Source);
            var p3 = GetSocketWorldPos(dst, conn.Target);
            var dx = Math.Max(45, Math.Abs(p3.X - p0.X) * 0.45);
            var p1 = new Point(p0.X + dx, p0.Y);
            var p2 = new Point(p3.X - dx, p3.Y);

            for (var s = 0; s <= 16; s++)
            {
                var t = s / 16.0;
                var pt = EvalBezier(p0, p1, p2, p3, t);
                var ddx = world.X - pt.X;
                var ddy = world.Y - pt.Y;
                if (ddx * ddx + ddy * ddy <= thresholdSq)
                    return conn;
            }
        }
        return null;
    }

    public void SetGraph(RedGraph? next)
    {
        _graph = next;
        _selectedNodes.Clear();
        _primarySelectedNode = null;
        _selectedComment = null;
        _selectedConnection = null;
        _hoveredConnection = null;
        _nodeRectCache.Clear();
        FitToScreen();
        InvalidateVisual();
    }

    public void FitToScreen()
    {
        if (_graph is null || _graph.Nodes.Count == 0)
        {
            _zoom = 1.0;
            _pan = new Point(40, 40);
            InvalidateVisual();
            return;
        }

        var minX = double.MaxValue;
        var minY = double.MaxValue;
        var maxX = double.MinValue;
        var maxY = double.MinValue;
        foreach (var n in _graph.Nodes)
        {
            var r = GetNodeRect(n);
            minX = Math.Min(minX, r.Left);
            minY = Math.Min(minY, r.Top - 24);
            maxX = Math.Max(maxX, r.Right);
            maxY = Math.Max(maxY, r.Bottom);
        }

        var w = Math.Max(1, maxX - minX);
        var h = Math.Max(1, maxY - minY);
        var viewW = Bounds.Width > 50 ? Bounds.Width : 700;
        var viewH = Bounds.Height > 50 ? Bounds.Height : 450;
        _zoom = Math.Clamp(Math.Min((viewW - 64) / w, (viewH - 64) / h), 0.12, 1.25);
        _pan = new Point((viewW - w * _zoom) / 2 - minX * _zoom, (viewH - h * _zoom) / 2 - minY * _zoom);
        InvalidateVisual();
    }

    private void ZoomAt(Point screenAnchor, double factor)
    {
        var oldZoom = _zoom;
        _zoom = Math.Clamp(_zoom * factor, 0.08, 3.0);
        var scale = _zoom / oldZoom;
        _pan = new Point(
            screenAnchor.X - (screenAnchor.X - _pan.X) * scale,
            screenAnchor.Y - (screenAnchor.Y - _pan.Y) * scale);
        InvalidateVisual();
    }

    private Rect GetNodeRect(NodeViewModel node)
    {
        var detailsCount = Math.Min(node.Details.Count, 8);
        var detailsHeight = detailsCount > 0 ? detailsCount * DetailRowHeight + 10 : 0;
        var visibleIn = node.Input.Count(c => c.IsVisible);
        var visibleOut = node.Output.Count(c => c.IsVisible);
        var socketRows = Math.Max(1, Math.Max(visibleIn, visibleOut));
        var computedH = HeaderHeight + detailsHeight + socketRows * SocketRowHeight + 10;

        var titleLen = (node.Title?.Length ?? 0) * 8.5 + 48;
        var detailLen = detailsCount > 0
            ? node.Details.Take(8).Max(kv => (kv.Key.Length + (kv.Value?.Length ?? 0)) * 6.2 + 34)
            : 0;
        var computedW = Math.Clamp(Math.Max(MinNodeWidth, Math.Max(titleLen, detailLen)), MinNodeWidth, MaxNodeWidth);

        var w = node.Size.Width > 40 ? Math.Max(node.Size.Width, computedW) : computedW;
        var h = node.Size.Height > 20 ? Math.Max(node.Size.Height, computedH) : computedH;
        var rect = new Rect(node.Location.X, node.Location.Y, w, h);
        _nodeRectCache[node.UniqueId] = rect;
        return rect;
    }

    private Point GetSocketWorldPos(NodeViewModel node, BaseConnectorViewModel connector)
    {
        var rect = GetNodeRect(node);
        var detailsCount = Math.Min(node.Details.Count, 8);
        var socketsTop = rect.Top + HeaderHeight + (detailsCount > 0 ? detailsCount * DetailRowHeight + 10 : 0) + 4;

        if (connector is InputConnectorViewModel inp)
        {
            var visible = node.Input.Where(c => c.IsVisible).ToList();
            var idx = Math.Max(0, visible.IndexOf(inp));
            return new Point(rect.Left, socketsTop + idx * SocketRowHeight + SocketRowHeight / 2);
        }

        var visibleOut = node.Output.Where(c => c.IsVisible).ToList();
        var outIdx = Math.Max(0, visibleOut.IndexOf((OutputConnectorViewModel)connector));
        return new Point(rect.Right, socketsTop + outIdx * SocketRowHeight + SocketRowHeight / 2);
    }

    private (BaseConnectorViewModel Connector, Point WorldPos)? HitTestSocket(Point world)
    {
        if (_graph is null) return null;
        var r = SocketHitRadius / Math.Max(0.25, _zoom);
        var maxDistSq = r * r;
        for (var i = _graph.Nodes.Count - 1; i >= 0; i--)
        {
            var node = _graph.Nodes[i];
            foreach (var inp in node.Input.Where(c => c.IsVisible))
            {
                var p = GetSocketWorldPos(node, inp);
                var dx = world.X - p.X;
                var dy = world.Y - p.Y;
                if (dx * dx + dy * dy <= maxDistSq) return (inp, p);
            }
            foreach (var outp in node.Output.Where(c => c.IsVisible))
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
        var world = ScreenToWorld(pos);

        if (props.IsMiddleButtonPressed)
        {
            _panning = true;
            _panStart = pos;
            _panOrigin = _pan;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (props.IsRightButtonPressed)
            return;

        if (!IsReadOnly && _graph is not null && HitTestSocket(world) is { } socketHit)
        {
            _wiringSource = socketHit.Connector;
            _wiringSourceWorld = socketHit.WorldPos;
            _wiringCurrentWorld = world;
            e.Pointer.Capture(this);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (_graph is not null)
        {
            // Hit-test nodes top-most first
            for (var i = _graph.Nodes.Count - 1; i >= 0; i--)
            {
                var node = _graph.Nodes[i];
                if (GetNodeRect(node).Contains(world))
                {
                    var additive = e.KeyModifiers.HasFlag(KeyModifiers.Shift)
                        || e.KeyModifiers.HasFlag(KeyModifiers.Control)
                        || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
                    if (!_selectedNodes.Contains(node) || additive)
                        SelectNode(node, additive);
                    else
                        _primarySelectedNode = node;

                    _draggingSelection = true;
                    _dragStartPointer = pos;
                    _dragNodeOrigins.Clear();
                    foreach (var sel in _selectedNodes)
                        _dragNodeOrigins[sel] = sel.Location;

                    NodeSelected?.Invoke(node);
                    if (e.ClickCount >= 2)
                        NodeDoubleClicked?.Invoke(node);

                    e.Pointer.Capture(this);
                    InvalidateVisual();
                    e.Handled = true;
                    return;
                }
            }

            // Hit-test connections
            if (HitTestConnectionPublic(world) is { } conn)
            {
                SelectConnection(conn);
                e.Handled = true;
                return;
            }

            // Hit-test comments (resize grip first, then header/body)
            for (var i = _graph.Comments.Count - 1; i >= 0; i--)
            {
                var comment = _graph.Comments[i];
                var crect = new Rect(comment.Location, new Size(comment.Width, comment.Height));
                if (!crect.Contains(world)) continue;

                SelectComment(comment);

                var grip = new Rect(crect.Right - ResizeGripSize, crect.Bottom - ResizeGripSize, ResizeGripSize, ResizeGripSize);
                if (!IsReadOnly && grip.Contains(world))
                {
                    _resizingComment = comment;
                    _dragStartPointer = pos;
                    _resizeOrigin = new Size(comment.Width, comment.Height);
                }
                else if (e.ClickCount >= 2 && world.Y <= crect.Top + CommentHeaderHeight)
                {
                    CommentDoubleClicked?.Invoke(comment);
                }
                else if (!IsReadOnly)
                {
                    _draggingComment = comment;
                    _dragStartPointer = pos;
                    _dragOrigin = comment.Location;
                }

                e.Pointer.Capture(this);
                InvalidateVisual();
                e.Handled = true;
                return;
            }
        }

        ClearSelection();
        _panning = true;
        _panStart = pos;
        _panOrigin = _pan;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);

        if (_wiringSource is not null)
        {
            _wiringCurrentWorld = ScreenToWorld(pos);
            InvalidateVisual();
            return;
        }

        if (_draggingSelection && _dragNodeOrigins.Count > 0)
        {
            var delta = pos - _dragStartPointer;
            foreach (var (node, origin) in _dragNodeOrigins)
                node.Location = new Point(origin.X + delta.X / _zoom, origin.Y + delta.Y / _zoom);
            InvalidateVisual();
            return;
        }

        if (_resizingComment is not null)
        {
            var delta = pos - _dragStartPointer;
            _resizingComment.Width = Math.Clamp(_resizeOrigin.Width + delta.X / _zoom, 180, _resizingComment.MaximumWidth);
            _resizingComment.Height = Math.Clamp(_resizeOrigin.Height + delta.Y / _zoom, 120, _resizingComment.MaximumHeight);
            InvalidateVisual();
            return;
        }

        if (_draggingComment is not null)
        {
            var delta = pos - _dragStartPointer;
            _draggingComment.Location = new Point(_dragOrigin.X + delta.X / _zoom, _dragOrigin.Y + delta.Y / _zoom);
            InvalidateVisual();
            return;
        }

        if (_panning)
        {
            var panDelta = pos - _panStart;
            _pan = new Point(_panOrigin.X + panDelta.X, _panOrigin.Y + panDelta.Y);
            InvalidateVisual();
            return;
        }

        // Hover connection highlight
        if (_graph is not null && _zoom > 0.2)
        {
            var hovered = HitTestConnectionPublic(ScreenToWorld(pos));
            if (!ReferenceEquals(hovered, _hoveredConnection))
            {
                _hoveredConnection = hovered;
                Cursor = hovered is not null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
                InvalidateVisual();
            }
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_wiringSource is not null && _graph is not null && !IsReadOnly)
        {
            var world = ScreenToWorld(e.GetPosition(this));
            if (HitTestSocket(world) is { } targetHit
                && targetHit.Connector != _wiringSource
                && targetHit.Connector.OwnerId != _wiringSource.OwnerId)
            {
                _graph.PendingConnection.Source = _wiringSource;
                _graph.PendingConnection.Target = targetHit.Connector;
                _graph.Connect();
                GraphMutated?.Invoke();
            }
        }

        if (_draggingSelection && _graph is not null)
            _graph.GraphStateSave();
        if ((_draggingComment is not null || _resizingComment is not null) && _graph is not null)
            _graph.GraphCommentStateSave();

        _wiringSource = null;
        _panning = false;
        _draggingSelection = false;
        _dragNodeOrigins.Clear();
        _draggingComment = null;
        _resizingComment = null;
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
                ZoomAt(pos, Math.Pow(1.10, clamped));
        }
        else
        {
            const double panSpeed = 36.0;
            _pan = new Point(_pan.X + e.Delta.X * panSpeed, _pan.Y + e.Delta.Y * panSpeed);
            InvalidateVisual();
        }
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var viewRect = new Rect(Bounds.Size);
        context.FillRectangle(CanvasBg, viewRect);

        // 1. Upstream 20x20 minor (#1C1C1C) + 160x160 major (#222222) tiled grid
        DrawGrid(context, viewRect);

        if (_graph is null)
            return;

        using var _ = context.PushTransform(Matrix.CreateScale(_zoom, _zoom) * Matrix.CreateTranslation(_pan.X, _pan.Y));

        var worldViewport = new Rect(
            -_pan.X / _zoom - 200,
            -_pan.Y / _zoom - 200,
            Bounds.Width / _zoom + 400,
            Bounds.Height / _zoom + 400);

        // 2. Grouping comments behind nodes
        foreach (var comment in _graph.Comments)
            DrawComment(context, comment);

        var nodeById = BuildNodeLookup();

        // 3. Draw nodes
        foreach (var node in _graph.Nodes)
        {
            var rect = GetNodeRect(node);
            if (!rect.Intersects(worldViewport))
                continue;
            DrawNode(context, node, rect);
        }

        // 4. Upstream DisplayConnectionsOnTop="True": draw connections cleanly over cards
        foreach (var conn in _graph.Connections)
        {
            if (conn.Source is null || conn.Target is null) continue;
            if (!nodeById.TryGetValue(conn.Source.OwnerId, out var src) || !nodeById.TryGetValue(conn.Target.OwnerId, out var dst))
                continue;

            var p0 = GetSocketWorldPos(src, conn.Source);
            var p3 = GetSocketWorldPos(dst, conn.Target);
            var isSelected = ReferenceEquals(conn, _selectedConnection);
            var isHovered = ReferenceEquals(conn, _hoveredConnection);

            var thickness = conn is QuestConnectionViewModel qConn
                ? qConn.PathType switch { 1 => 1.25, 3 => 3.5, _ => 2.5 }
                : 2.5;
            var stroke = isSelected ? WireSelectedBrush : isHovered ? WireHoverBrush : WireNormalBrush;
            DrawWire(context, new ImmutablePen(stroke, thickness), p0, p3);
        }

        // 5. Pending drag-to-connect wire
        if (_wiringSource is not null)
            DrawWire(context, PreviewWirePen, _wiringSourceWorld, _wiringCurrentWorld);
    }

    private void DrawGrid(DrawingContext context, Rect viewRect)
    {
        var minorStep = 20.0 * _zoom;
        if (minorStep >= 6.0)
        {
            var startX = ((_pan.X % minorStep) + minorStep) % minorStep;
            var startY = ((_pan.Y % minorStep) + minorStep) % minorStep;
            for (var x = startX; x < viewRect.Width; x += minorStep)
                context.DrawLine(MinorGridPen, new Point(x, 0), new Point(x, viewRect.Height));
            for (var y = startY; y < viewRect.Height; y += minorStep)
                context.DrawLine(MinorGridPen, new Point(0, y), new Point(viewRect.Width, y));
        }

        var majorStep = 160.0 * _zoom;
        if (majorStep >= 16.0)
        {
            var startX = ((_pan.X % majorStep) + majorStep) % majorStep;
            var startY = ((_pan.Y % majorStep) + majorStep) % majorStep;
            for (var x = startX; x < viewRect.Width; x += majorStep)
                context.DrawLine(MajorGridPen, new Point(x, 0), new Point(x, viewRect.Height));
            for (var y = startY; y < viewRect.Height; y += majorStep)
                context.DrawLine(MajorGridPen, new Point(0, y), new Point(viewRect.Width, y));
        }
    }

    private void DrawComment(DrawingContext context, GraphCommentViewModel comment)
    {
        var crect = new Rect(comment.Location, new Size(comment.Width, comment.Height));
        var borderBrush = ReferenceEquals(comment, _selectedComment)
            ? WireHoverBrush
            : (comment.BorderBrush as IImmutableBrush ?? WireHoverBrush);
        context.DrawRectangle(comment.BackgroundBrush, new ImmutablePen(borderBrush, 3.0), crect, 4, 4);
        context.DrawRectangle(comment.HeaderBrush, null, new Rect(crect.X, crect.Y, crect.Width, CommentHeaderHeight), 4, 4);

        if (!comment.IsEditing)
        {
            var label = new FormattedText(
                comment.Text ?? "Comment",
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                HeaderTypeface,
                13,
                Brushes.White)
            {
                MaxTextWidth = Math.Max(20, crect.Width - 14),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis
            };
            context.DrawText(label, new Point(crect.X + 7, crect.Y + 6));
        }

        // Resize corner indicator
        var gripPen = new ImmutablePen(borderBrush, 1.4);
        context.DrawLine(gripPen, new Point(crect.Right - 10, crect.Bottom - 3), new Point(crect.Right - 3, crect.Bottom - 10));
        context.DrawLine(gripPen, new Point(crect.Right - 6, crect.Bottom - 3), new Point(crect.Right - 3, crect.Bottom - 6));
    }

    private void DrawNode(DrawingContext context, NodeViewModel node, Rect rect)
    {
        var (headerBrush, contentBrush, hasNotable, notableName, isPlayer) = GetNodeVisualMeta(node);
        var isSelected = _selectedNodes.Contains(node);
        var drawDetailsText = _zoom >= 0.22;

        // 1. Floating NodeIdText + Notable Point & Player pills ABOVE the card (upstream negative margin)
        if (drawDetailsText)
        {
            var xCursor = rect.X;
            var pillY = rect.Y - 22;

            var idText = new FormattedText(node.NodeIdText, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, MonoTypeface, 12, NodeIdBrush);
            context.DrawText(idText, new Point(xCursor, pillY + 2));
            xCursor += idText.Width + 6;

            if (hasNotable)
            {
                var text = $"⭐ {(string.IsNullOrEmpty(notableName) ? "Notable Point" : notableName)}";
                var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, PillTypeface, 9.5, Brushes.White);
                var pillRect = new Rect(xCursor, pillY, ft.Width + 12, 16);
                context.DrawRectangle(NotableBgBrush, NotableBorderPen, pillRect, 8, 8);
                context.DrawText(ft, new Point(xCursor + 6, pillY + 2));
                xCursor += pillRect.Width + 6;
            }

            if (isPlayer)
            {
                var ft = new FormattedText("👤 Player Involved", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, PillTypeface, 9.5, Brushes.White);
                var pillRect = new Rect(xCursor, pillY, ft.Width + 12, 16);
                context.DrawRectangle(PlayerBgBrush, PlayerBorderPen, pillRect, 8, 8);
                context.DrawText(ft, new Point(xCursor + 6, pillY + 2));
            }
        }

        // 2. Card base + colored header + subtle content details band
        context.DrawRectangle(CardSurfaceBrush, null, rect, 3, 3);
        context.DrawRectangle(headerBrush, null, new Rect(rect.X, rect.Y, rect.Width, HeaderHeight), 3, 3);

        var details = node.Details;
        var detailsCount = Math.Min(details.Count, 8);
        var detailsHeight = detailsCount > 0 ? detailsCount * DetailRowHeight + 10 : 0;
        if (detailsHeight > 0)
        {
            context.DrawRectangle(contentBrush, null, new Rect(rect.X, rect.Y + HeaderHeight, rect.Width, detailsHeight));
        }

        // Header emoji icon + bold title
        var iconGlyph = GraphNodeStyling.GetIconForNodeTitle(node.Title ?? string.Empty);
        var headerText = new FormattedText(
            $"{iconGlyph} {node.Title}",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            HeaderTypeface,
            14,
            Brushes.White)
        {
            MaxTextWidth = Math.Max(20, rect.Width - 18),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };
        context.DrawText(headerText, new Point(rect.X + 9, rect.Y + 7));

        // Details key/value rows
        if (drawDetailsText && detailsCount > 0)
        {
            var dy = rect.Y + HeaderHeight + 5;
            foreach (var kv in details.Take(8))
            {
                var keyFt = new FormattedText(kv.Key, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, BodyTypeface, 10.5, DetailKeyBrush)
                {
                    MaxTextWidth = rect.Width * 0.48,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis
                };
                context.DrawText(keyFt, new Point(rect.X + 10, dy));

                var valFt = new FormattedText(kv.Value ?? string.Empty, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, BodyTypeface, 10.5, Brushes.White)
                {
                    MaxTextWidth = Math.Max(20, rect.Width - keyFt.Width - 26),
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis
                };
                context.DrawText(valFt, new Point(rect.Right - valFt.Width - 10, dy));
                dy += DetailRowHeight;
            }
        }

        // Sockets
        var socketsTop = rect.Y + HeaderHeight + detailsHeight + 4;
        var visibleIn = node.Input.Where(c => c.IsVisible).ToList();
        for (var i = 0; i < visibleIn.Count; i++)
        {
            var inp = visibleIn[i];
            var cy = socketsTop + i * SocketRowHeight + SocketRowHeight / 2;
            DrawConnectorDot(context, new Point(rect.Left, cy), inp.IsConnected);
            if (drawDetailsText)
            {
                var lbl = new FormattedText(inp.Title ?? string.Empty, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, BodyTypeface, 11.5, SocketTitleBrush)
                {
                    MaxTextWidth = rect.Width * 0.45,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis
                };
                context.DrawText(lbl, new Point(rect.Left + 10, cy - lbl.Height / 2));
                if (!string.IsNullOrEmpty(inp.Subtitle))
                {
                    var sub = new FormattedText(inp.Subtitle, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, MonoTypeface, 9.5, SocketSubBrush);
                    context.DrawText(sub, new Point(rect.Left + 14 + lbl.Width, cy - sub.Height / 2));
                }
            }
        }

        var visibleOut = node.Output.Where(c => c.IsVisible).ToList();
        for (var i = 0; i < visibleOut.Count; i++)
        {
            var outp = visibleOut[i];
            var cy = socketsTop + i * SocketRowHeight + SocketRowHeight / 2;
            DrawConnectorDot(context, new Point(rect.Right, cy), outp.IsConnected);
            if (drawDetailsText)
            {
                // Upstream GraphEditorView.xaml lines 483-562: Scene outputs show Subtitle (socket name) on right, Title (coords) left of it; Quest shows Title only
                var primaryText = !string.IsNullOrEmpty(outp.Subtitle) ? outp.Subtitle : (outp.Title ?? string.Empty);
                var lbl = new FormattedText(primaryText, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, BodyTypeface, 11.5, SocketTitleBrush)
                {
                    MaxTextWidth = rect.Width * 0.45,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis
                };
                context.DrawText(lbl, new Point(rect.Right - lbl.Width - 10, cy - lbl.Height / 2));

                if (!string.IsNullOrEmpty(outp.Subtitle) && !string.IsNullOrEmpty(outp.Title))
                {
                    var coord = new FormattedText(outp.Title, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, MonoTypeface, 9.5, SocketSubBrush);
                    context.DrawText(coord, new Point(rect.Right - lbl.Width - coord.Width - 15, cy - coord.Height / 2));
                }
            }
        }

        // Card border (yellow 2px when selected matching upstream)
        context.DrawRectangle(null, isSelected ? SelectedCardBorderPen : DefaultCardBorderPen, rect, 3, 3);
    }

    private static void DrawConnectorDot(DrawingContext context, Point center, bool isConnected)
    {
        context.DrawEllipse(
            isConnected ? ConnectorConnectedFill : CardSurfaceBrush,
            ConnectorRingPen,
            center,
            4.5,
            4.5);
    }

    private static (IBrush Header, IBrush Content, bool HasNotable, string NotableName, bool IsPlayer) GetNodeVisualMeta(NodeViewModel node) =>
        node switch
        {
            BaseSceneViewModel s => (s.Background ?? DefaultHeaderBrush, s.ContentBackground ?? DefaultContentBrush, s.HasNotablePoint, s.NotablePointName, s.IsPlayerNode),
            BaseQuestViewModel q => (q.Background ?? DefaultHeaderBrush, q.ContentBackground ?? DefaultContentBrush, false, string.Empty, q.IsPlayerNode),
            BehaviorNodeViewModel b => (b.Background ?? DefaultHeaderBrush, b.ContentBackground ?? DefaultContentBrush, false, string.Empty, false),
            _ => (DefaultHeaderBrush, DefaultContentBrush, false, string.Empty, false)
        };

    private Dictionary<uint, NodeViewModel> BuildNodeLookup()
    {
        var map = new Dictionary<uint, NodeViewModel>(_graph?.Nodes.Count ?? 0);
        if (_graph is not null)
        {
            foreach (var n in _graph.Nodes)
                map[n.UniqueId] = n;
        }
        return map;
    }

    private static void DrawWire(DrawingContext context, IPen pen, Point p0, Point p3)
    {
        var dx = Math.Max(45, Math.Abs(p3.X - p0.X) * 0.45);
        var geo = new StreamGeometry();
        using (var gc = geo.Open())
        {
            gc.BeginFigure(p0, false);
            gc.CubicBezierTo(new Point(p0.X + dx, p0.Y), new Point(p3.X - dx, p3.Y), p3);
            gc.EndFigure(false);
        }
        context.DrawGeometry(null, pen, geo);
    }

    private static Point EvalBezier(Point p0, Point p1, Point p2, Point p3, double t)
    {
        var u = 1.0 - t;
        var tt = t * t;
        var uu = u * u;
        var uuu = uu * u;
        var ttt = tt * t;
        return new Point(
            uuu * p0.X + 3 * uu * t * p1.X + 3 * u * tt * p2.X + ttt * p3.X,
            uuu * p0.Y + 3 * uu * t * p1.Y + 3 * u * tt * p2.Y + ttt * p3.Y);
    }
}
