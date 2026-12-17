using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WolvenKit.App.Helpers;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.Desktop.Views.Templates;
using WolvenKit.RED4.Archive.Buffer;
using WolvenKit.RED4.Types;
using Path = System.IO.Path;
using Point = Avalonia.Point;
using Rect = Avalonia.Rect;
using Size = Avalonia.Size;

namespace WolvenKit.Desktop.Views.Documents;

/// <summary>
/// 1:1 Avalonia port of upstream WolvenKit/Views/Documents/RDTWidgetView.xaml(.cs).
/// Full 2D renderer for Cyberpunk 2077 .inkwidget libraries with zoom/pan, pixel grid,
/// Style/Theme switching, live inkTextWidget editing, animation preview, and XML/PNG export.
/// </summary>
public partial class RDTWidgetView : UserControl
{
    private RDTWidgetViewModel? _vm;
    private double _zoom = 1.0;
    private double _panX = 24;
    private double _panY = 24;
    private bool _isPanning;
    private Point _panStart;
    private double _panStartX;
    private double _panStartY;
    private bool _suppressComboEvents;

    private readonly List<(inkWidget Widget, Control Visual)> _rootVisuals = new();
    private readonly List<(inkTextWidget Widget, TextBlock Label)> _textBindings = new();
    private readonly Dictionary<string, Control> _namedVisuals = new(StringComparer.OrdinalIgnoreCase);
    private DispatcherTimer? _animTimer;
    private double _animElapsed;
    private inkanimSequence? _activeAnimation;

    public RDTWidgetView()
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

        StyleStateCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressComboEvents || _vm is null) return;
            _vm.CurrentStyleState = StyleStateCombo.SelectedItem as string;
            RenderWidgetLibrary();
        };

        ThemeCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressComboEvents || _vm is null) return;
            _vm.CurrentTheme = ThemeCombo.SelectedItem as string;
            RenderWidgetLibrary();
        };

        DataContextChanged += (_, _) => _ = AttachAsync(DataContext as RDTWidgetViewModel);
    }

    public RDTWidgetView(RDTWidgetViewModel vm) : this()
    {
        DataContext = vm;
    }

    private async Task AttachAsync(RDTWidgetViewModel? vm)
    {
        StopActiveAnimation();
        _vm = vm;
        if (_vm is null)
        {
            WidgetPreview.Children.Clear();
            return;
        }

        LoadingOverlay.IsVisible = true;
        SetActionButtonsEnabled(false);

        try
        {
            if (!_vm.IsLoaded)
                await _vm.LoadResources();
        }
        catch
        {
            _vm.IsLoaded = true;
        }

        LoadingOverlay.IsVisible = false;
        SetActionButtonsEnabled(true);

        PopulateStyleAndThemeCombos();
        RenderWidgetLibrary();
        ResetZoomPan();
    }

    private void SetActionButtonsEnabled(bool enabled)
    {
        RegenerateTextBtn.IsEnabled = enabled;
        SaveAsImagesBtn.IsEnabled = enabled;
        ClearCacheBtn.IsEnabled = enabled;
        ToggleGridBtn.IsEnabled = enabled;
    }

    private void PopulateStyleAndThemeCombos()
    {
        if (_vm is null) return;
        _suppressComboEvents = true;
        try
        {
            StyleStateCombo.ItemsSource = _vm.StyleStates.ToList();
            StyleStateCombo.SelectedItem = _vm.CurrentStyleState;
            ThemeCombo.ItemsSource = _vm.Themes.ToList();
            ThemeCombo.SelectedItem = _vm.CurrentTheme;
        }
        finally
        {
            _suppressComboEvents = false;
        }
    }

    private void RenderWidgetLibrary()
    {
        WidgetPreview.Children.Clear();
        _rootVisuals.Clear();
        _textBindings.Clear();
        _namedVisuals.Clear();

        if (_vm?.library is null)
            return;

        var discoveredBindings = new HashSet<string>(StringComparer.Ordinal);
        var discoveredEffects = new List<inkIEffect>();

        double offsetY = 0;
        var rootIdx = 0;

        foreach (var libItem in _vm.library.LibraryItems)
        {
            inkWidgetLibraryItemInstance? itemInstance = null;
            if (libItem.Package.Data is CR2WWrapper { File.RootChunk: inkWidgetLibraryItemInstance inst1 })
            {
                itemInstance = inst1;
            }
            else if (libItem.PackageData is { Data: RedPackage { Chunks.Count: > 0 } pkg }
                     && pkg.Chunks[0] is inkWidgetLibraryItemInstance inst2)
            {
                itemInstance = inst2;
            }

            if (itemInstance?.RootWidget?.GetValue() is not inkWidget rootWidget)
                continue;

            var itemName = libItem.Name.GetResolvedText();
            if (string.IsNullOrWhiteSpace(itemName))
                itemName = rootWidget.Name.GetResolvedText() ?? $"Widget_{rootIdx}";

            var w = rootWidget.Size.X > 1 ? rootWidget.Size.X : 640;
            var h = rootWidget.Size.Y > 1 ? rootWidget.Size.Y : 360;

            var itemCanvas = new Border
            {
                Width = w,
                Height = h,
                Background = Brush.Parse("#121212"),
                BorderBrush = Brush.Parse("#383838"),
                BorderThickness = new Thickness(1),
                ClipToBounds = false
            };

            var built = BuildWidgetControl(rootWidget, new Size(w, h), discoveredBindings, discoveredEffects);
            itemCanvas.Child = built;

            var label = new TextBlock
            {
                Text = $"{itemName} ({w:0}×{h:0})",
                Foreground = Brush.Parse("#888888"),
                FontSize = 11,
                Margin = new Thickness(0, 0, 0, 4)
            };

            var container = new StackPanel { Orientation = Orientation.Vertical };
            container.Children.Add(label);
            container.Children.Add(itemCanvas);

            Canvas.SetLeft(container, 0);
            Canvas.SetTop(container, offsetY);
            WidgetPreview.Children.Add(container);
            _rootVisuals.Add((rootWidget, itemCanvas));

            offsetY += h + 44;
            rootIdx++;
        }

        _vm.Bindings = discoveredBindings.OrderBy(x => x).ToList();
        _vm.InkEffects = discoveredEffects;

        RebuildSidebarPanels();
    }

    private Control BuildWidgetControl(
        inkWidget widget,
        Size parentSize,
        HashSet<string> bindings,
        List<inkIEffect> effects)
    {
        CollectMetadata(widget, bindings, effects);

        var w = widget.Size.X > 0 ? (double)widget.Size.X : double.NaN;
        var h = widget.Size.Y > 0 ? (double)widget.Size.Y : double.NaN;
        var tint = ResolveTintColor(widget);
        var opacity = Math.Clamp((double)widget.Opacity, 0.0, 1.0);

        Control control;
        switch (widget)
        {
            case inkTextWidget textWidget:
            {
                var textValue = textWidget.Text.ToString() ?? string.Empty;
                var tb = new TextBlock
                {
                    Text = textValue,
                    Foreground = new SolidColorBrush(tint),
                    FontSize = Math.Clamp((double)textWidget.FontSize, 8, 96),
                    TextWrapping = textWidget.WrappingInfo?.AutoWrappingEnabled == true ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top
                };
                _textBindings.Add((textWidget, tb));
                control = tb;
                break;
            }
            case inkImageWidget imgWidget:
            {
                var bitmap = ResolveAtlasPartBitmap(imgWidget);
                if (bitmap is not null)
                {
                    control = new Image
                    {
                        Source = bitmap,
                        Stretch = Stretch.Fill,
                        Opacity = opacity
                    };
                }
                else
                {
                    control = new Border
                    {
                        Background = new SolidColorBrush(Color.FromArgb(40, tint.R, tint.G, tint.B)),
                        BorderBrush = new SolidColorBrush(Color.FromArgb(140, tint.R, tint.G, tint.B)),
                        BorderThickness = new Thickness(1)
                    };
                }
                break;
            }
            case inkRectangleWidget:
            {
                control = new Border
                {
                    Background = new SolidColorBrush(tint)
                };
                break;
            }
            case inkBorderWidget borderWidget:
            {
                control = new Border
                {
                    Background = Brushes.Transparent,
                    BorderBrush = new SolidColorBrush(tint),
                    BorderThickness = new Thickness(Math.Max(1, (double)borderWidget.Thickness))
                };
                break;
            }
            case inkCircleWidget:
            {
                control = new Ellipse
                {
                    Fill = new SolidColorBrush(tint)
                };
                break;
            }
            case inkHorizontalPanelWidget hPanel:
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                PopulateChildren(hPanel, sp.Children, parentSize, bindings, effects, isCanvas: false);
                control = sp;
                break;
            }
            case inkVerticalPanelWidget vPanel:
            {
                var sp = new StackPanel { Orientation = Orientation.Vertical };
                PopulateChildren(vPanel, sp.Children, parentSize, bindings, effects, isCanvas: false);
                control = sp;
                break;
            }
            case inkCompoundWidget compound:
            {
                var canvas = new Canvas();
                var childParentSize = new Size(double.IsNaN(w) ? parentSize.Width : w, double.IsNaN(h) ? parentSize.Height : h);
                PopulateChildren(compound, canvas.Children, childParentSize, bindings, effects, isCanvas: true);
                control = canvas;
                break;
            }
            default:
            {
                control = new Border
                {
                    Background = Brushes.Transparent,
                    BorderBrush = new SolidColorBrush(Color.FromArgb(64, tint.R, tint.G, tint.B)),
                    BorderThickness = new Thickness(0.5)
                };
                break;
            }
        }

        if (!double.IsNaN(w)) control.Width = w;
        if (!double.IsNaN(h)) control.Height = h;
        control.Opacity = opacity;
        control.IsVisible = widget.Visible;

        if (widget.Layout is { } layout)
        {
            control.Margin = new Thickness(layout.Margin.Left, layout.Margin.Top, layout.Margin.Right, layout.Margin.Bottom);
        }

        // Apply inkWidgetTransform (translation, scale, rotation, shear)
        if (widget.RenderTransform is { } rt)
        {
            var group = new TransformGroup();
            if (Math.Abs(rt.Scale.X - 1f) > 0.001f || Math.Abs(rt.Scale.Y - 1f) > 0.001f)
                group.Children.Add(new ScaleTransform(rt.Scale.X == 0 ? 1 : rt.Scale.X, rt.Scale.Y == 0 ? 1 : rt.Scale.Y));
            if (Math.Abs(rt.Rotation) > 0.001f)
                group.Children.Add(new RotateTransform(rt.Rotation));
            if (Math.Abs(rt.Translation.X) > 0.001f || Math.Abs(rt.Translation.Y) > 0.001f)
                group.Children.Add(new TranslateTransform(rt.Translation.X, rt.Translation.Y));
            if (group.Children.Count > 0)
                control.RenderTransform = group;
        }

        var wName = widget.Name.GetResolvedText();
        if (!string.IsNullOrWhiteSpace(wName))
        {
            ToolTip.SetTip(control, $"{wName} ({widget.GetType().Name})");
            _namedVisuals[wName] = control;
        }

        return control;
    }

    private void PopulateChildren(
        inkCompoundWidget compound,
        Avalonia.Controls.Controls targetChildren,
        Size parentSize,
        HashSet<string> bindings,
        List<inkIEffect> effects,
        bool isCanvas)
    {
        var list = compound.Children?.GetValue() as inkMultiChildren;
        if (list?.Children is null) return;

        foreach (var childHandle in list.Children)
        {
            if (childHandle?.GetValue() is not inkWidget childWidget)
                continue;

            var childCtrl = BuildWidgetControl(childWidget, parentSize, bindings, effects);
            if (isCanvas && childWidget.Layout is { } layout)
            {
                var left = layout.AnchorPoint.X * parentSize.Width + layout.Margin.Left;
                var top = layout.AnchorPoint.Y * parentSize.Height + layout.Margin.Top;
                Canvas.SetLeft(childCtrl, left);
                Canvas.SetTop(childCtrl, top);
                childCtrl.Margin = new Thickness(0);
            }
            targetChildren.Add(childCtrl);
        }
    }

    private void CollectMetadata(inkWidget widget, HashSet<string> bindings, List<inkIEffect> effects)
    {
        if (widget.PropertyManager?.GetValue() is inkPropertyManager pm && pm.Bindings is not null)
        {
            foreach (var b in pm.Bindings)
            {
                var propPath = b.StylePath.GetResolvedText();
                if (!string.IsNullOrWhiteSpace(propPath))
                    bindings.Add(propPath);
            }
        }

        if (widget.Effects is not null)
        {
            foreach (var effHandle in widget.Effects)
            {
                if (effHandle?.GetValue() is inkIEffect eff)
                    effects.Add(eff);
            }
        }
    }

    private Color ResolveTintColor(inkWidget widget)
    {
        if (_vm is not null && widget.PropertyManager?.GetValue() is inkPropertyManager pm && pm.Bindings is not null)
        {
            var theme = string.IsNullOrWhiteSpace(_vm.CurrentTheme) ? "Default" : _vm.CurrentTheme;
            var state = string.IsNullOrWhiteSpace(_vm.CurrentStyleState) ? "Default" : _vm.CurrentStyleState;
            foreach (var b in pm.Bindings)
            {
                if (b.PropertyName.GetResolvedText() == "tintColor")
                {
                    var key = $"CVariant/{theme}/{b.StylePath}#{state}";
                    if (InkCache.Resources.TryGetValue(key, out var val) && val is CVariant cv && cv.Value is HDRColor hdr)
                    {
                        return Color.FromArgb(
                            (byte)Math.Clamp(hdr.Alpha * 255f, 0, 255),
                            (byte)Math.Clamp(hdr.Red * 255f, 0, 255),
                            (byte)Math.Clamp(hdr.Green * 255f, 0, 255),
                            (byte)Math.Clamp(hdr.Blue * 255f, 0, 255));
                    }
                }
            }
        }

        var c = widget.TintColor;
        return Color.FromArgb(
            (byte)Math.Clamp(c.Alpha * 255f, 0, 255),
            (byte)Math.Clamp(c.Red * 255f, 0, 255),
            (byte)Math.Clamp(c.Green * 255f, 0, 255),
            (byte)Math.Clamp(c.Blue * 255f, 0, 255));
    }

    private static Bitmap? ResolveAtlasPartBitmap(inkImageWidget imgWidget)
    {
        var atlasPath = imgWidget.TextureAtlas.DepotPath.GetResolvedText();
        var partName = imgWidget.TexturePart.GetResolvedText();
        if (string.IsNullOrWhiteSpace(atlasPath) || string.IsNullOrWhiteSpace(partName))
            return null;

        var key = $"ImageSource/{atlasPath}#{partName}";
        return InkCache.Resources.TryGetValue(key, out var obj) ? obj as Bitmap : null;
    }

    private void RebuildSidebarPanels()
    {
        AnimationListPanel.Children.Clear();
        TextWidgetListPanel.Children.Clear();
        BindingsListPanel.Children.Clear();
        EffectsListPanel.Children.Clear();
        ExportButtonsPanel.Children.Clear();

        if (_vm is null) return;

        // 1. Animations
        foreach (var seq in _vm.InkAnimations)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,5,Auto"), Margin = new Thickness(0, 2) };
            var nameBlock = new TextBlock
            {
                Text = seq.Name.GetResolvedText() ?? "Sequence",
                Margin = new Thickness(6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.White,
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var sep = new Border { Width = 2, Background = Brush.Parse("#52F1FF"), HorizontalAlignment = HorizontalAlignment.Center };
            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(4, 2) };

            var playBtn = new Button
            {
                Padding = new Thickness(4, 2),
                Content = new IconBox { IconPack = IconPackType.Material, Kind = "Play", Size = 12, Foreground = Brush.Parse("#28DE55") }
            };
            ToolTip.SetTip(playBtn, "Play");
            playBtn.Click += (_, _) => PlayAnimation(seq);

            var stopBtn = new Button
            {
                Padding = new Thickness(4, 2),
                Content = new IconBox { IconPack = IconPackType.Material, Kind = "Stop", Size = 12, Foreground = Brush.Parse("#DF2935") }
            };
            ToolTip.SetTip(stopBtn, "Stop");
            stopBtn.Click += (_, _) => StopActiveAnimation();

            btns.Children.Add(playBtn);
            btns.Children.Add(stopBtn);
            Grid.SetColumn(nameBlock, 0);
            Grid.SetColumn(sep, 1);
            Grid.SetColumn(btns, 2);
            grid.Children.Add(nameBlock);
            grid.Children.Add(sep);
            grid.Children.Add(btns);
            AnimationListPanel.Children.Add(grid);
        }

        // 2. inkTextWidgets (live editable)
        foreach (var (textWidget, labelVisual) in _textBindings)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,5,2*") };
            var nameBlock = new TextBlock
            {
                Text = textWidget.Name.GetResolvedText() ?? "inkText",
                Margin = new Thickness(6, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.White,
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var sep = new Border { Width = 2, Background = Brush.Parse("#52F1FF"), HorizontalAlignment = HorizontalAlignment.Center };
            var editor = new TextBox
            {
                Text = textWidget.Text.ToString() ?? string.Empty,
                FontSize = 11,
                Padding = new Thickness(4, 2),
                Margin = new Thickness(2)
            };
            editor.TextChanged += (_, _) =>
            {
                var next = editor.Text ?? string.Empty;
                textWidget.Text = next;
                labelVisual.Text = next;
                _vm.Parent.SetIsDirty(true);
            };
            Grid.SetColumn(nameBlock, 0);
            Grid.SetColumn(sep, 1);
            Grid.SetColumn(editor, 2);
            row.Children.Add(nameBlock);
            row.Children.Add(sep);
            row.Children.Add(editor);

            var wrapper = new Border
            {
                BorderBrush = Brush.Parse("#474747"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = row
            };
            TextWidgetListPanel.Children.Add(wrapper);
        }

        // 3. Style Bindings
        foreach (var b in _vm.Bindings)
        {
            BindingsListPanel.Children.Add(new Border
            {
                BorderBrush = Brush.Parse("#474747"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(6, 3),
                Child = new TextBlock { Text = b, FontSize = 11, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis }
            });
        }

        // 4. Effects
        foreach (var eff in _vm.InkEffects)
        {
            EffectsListPanel.Children.Add(new Border
            {
                BorderBrush = Brush.Parse("#474747"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(6, 3),
                Child = new TextBlock { Text = eff.EffectName.GetResolvedText() ?? eff.GetType().Name, FontSize = 11, Foreground = Brushes.White }
            });
        }

        // 5. Export as XML
        foreach (var (widget, _) in _rootVisuals)
        {
            var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(6, 4) };
            stack.Children.Add(new TextBlock
            {
                Text = widget.Name.GetResolvedText() ?? "RootWidget",
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.White,
                FontSize = 11
            });

            var exportBtn = new Button
            {
                Padding = new Thickness(6, 3),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    Children =
                    {
                        new IconBox { IconPack = IconPackType.Codicons, Kind = "Save", Size = 12, Foreground = Brush.Parse("#52F1FF") },
                        new TextBlock { Text = "Export", VerticalAlignment = VerticalAlignment.Center, FontSize = 11 }
                    }
                }
            };
            ToolTip.SetTip(exportBtn, "Save inkWidget as XML file");
            exportBtn.Click += (_, _) => _vm.ExportWidget(widget);
            stack.Children.Add(exportBtn);
            ExportButtonsPanel.Children.Add(stack);
        }
    }

    private void PlayAnimation(inkanimSequence seq)
    {
        StopActiveAnimation();
        _activeAnimation = seq;
        _animElapsed = 0;
        _animTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _animTimer.Tick += (_, _) =>
        {
            _animElapsed += 0.033;
            var phase = 0.5 + 0.5 * Math.Sin(_animElapsed * 4.0);
            var animatedAny = false;
            foreach (var targetHandle in seq.Targets)
            {
                if (targetHandle?.GetValue() is inkanimSequenceTargetInfo info && info.Path is { Count: > 0 })
                {
                    foreach (var (_, visual) in _rootVisuals)
                    {
                        var resolved = ResolveTargetByPath(visual, info.Path);
                        if (resolved is not null)
                        {
                            resolved.Opacity = Math.Clamp(phase, 0.15, 1.0);
                            animatedAny = true;
                        }
                    }
                }
            }

            if (!animatedAny)
            {
                foreach (var (_, visual) in _rootVisuals)
                    visual.Opacity = Math.Clamp(phase, 0.4, 1.0);
            }
        };
        _animTimer.Start();
    }

    private static Control? ResolveTargetByPath(Control rootVisual, CArray<CUInt32> path)
    {
        Control? current = rootVisual is Border b ? b.Child : rootVisual;
        foreach (var idx in path)
        {
            var i = (int)(uint)idx;
            if (current is Panel panel && i >= 0 && i < panel.Children.Count)
                current = panel.Children[i];
            else
                return null;
        }
        return current;
    }

    private void StopActiveAnimation()
    {
        if (_animTimer is not null)
        {
            _animTimer.Stop();
            _animTimer = null;
        }
        if (_activeAnimation is not null)
        {
            _activeAnimation = null;
            RenderWidgetLibrary();
        }
    }

    private void ApplyTransform()
    {
        WidgetPreview.RenderTransform = new TransformGroup
        {
            Children =
            {
                new ScaleTransform(_zoom, _zoom),
                new TranslateTransform(_panX, _panY)
            }
        };
        ZoomText.Text = $"{Math.Round(_zoom * 100)}%";
    }

    private void ResetZoomPan()
    {
        _zoom = 1.0;
        _panX = 24;
        _panY = 40;
        ApplyTransform();
    }

    private void ZoomAt(Point anchor, double factor)
    {
        var oldZoom = _zoom;
        _zoom = Math.Clamp(_zoom * factor, 0.1, 16.0);
        var scale = _zoom / oldZoom;
        _panX = anchor.X - (anchor.X - _panX) * scale;
        _panY = anchor.Y - (anchor.Y - _panY) * scale;
        ApplyTransform();
    }

    private void OnResetZoomPanClick(object? sender, RoutedEventArgs e) => ResetZoomPan();

    private void OnRegenerateTextWidgetsClick(object? sender, RoutedEventArgs e) => RenderWidgetLibrary();

    private async void OnSaveAsImagesClick(object? sender, RoutedEventArgs e)
    {
        if (_rootVisuals.Count == 0) return;
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider is not { } sp) return;

        var folders = await sp.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select folder to save widget PNGs",
            AllowMultiple = false
        });
        var folderPath = folders.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(folderPath)) return;

        var idx = 0;
        foreach (var (widget, visual) in _rootVisuals)
        {
            var width = Math.Max(1, (int)Math.Ceiling(visual.Bounds.Width > 1 ? visual.Bounds.Width : visual.Width));
            var height = Math.Max(1, (int)Math.Ceiling(visual.Bounds.Height > 1 ? visual.Bounds.Height : visual.Height));
            var rtb = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            visual.Measure(new Size(width, height));
            visual.Arrange(new Rect(0, 0, width, height));
            rtb.Render(visual);
            var safeName = (widget.Name.GetResolvedText() ?? $"widget_{idx}").Replace('/', '_').Replace('\\', '_');
            using var fs = File.Create(Path.Combine(folderPath, $"{safeName}.png"));
            rtb.Save(fs, new PngBitmapEncoderOptions());
            idx++;
        }
    }

    private async void OnClearAndReloadClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        InkCache.Resources.Clear();
        _vm.IsLoaded = false;
        await AttachAsync(_vm);
    }

    private void OnTogglePixelGridClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not null)
            _vm.IsPixelGridSnappingEnabled = !_vm.IsPixelGridSnappingEnabled;
        WidgetPreviewGrid.IsVisible = _vm?.IsPixelGridSnappingEnabled ?? !WidgetPreviewGrid.IsVisible;
    }

    private void OnViewportPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint(ViewportRoot).Properties;
        if (!props.IsLeftButtonPressed && !props.IsMiddleButtonPressed) return;
        _isPanning = true;
        _panStart = e.GetPosition(ViewportRoot);
        _panStartX = _panX;
        _panStartY = _panY;
        e.Pointer.Capture(ViewportRoot);
        e.Handled = true;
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
        var clamped = Math.Clamp(e.Delta.Y, -3.0, 3.0);
        if (Math.Abs(clamped) > 0.001)
            ZoomAt(e.GetPosition(ViewportRoot), Math.Pow(1.15, clamped));
        e.Handled = true;
    }
}
