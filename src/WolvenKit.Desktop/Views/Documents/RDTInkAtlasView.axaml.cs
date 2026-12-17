using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WolvenKit.App.ViewModels.Documents;

namespace WolvenKit.Desktop.Views.Documents;

/// <summary>
/// 1:1 Avalonia port of upstream WolvenKit/Views/Documents/RDTInkAtlasView.xaml(.cs).
/// </summary>
public partial class RDTInkAtlasView : UserControl
{
    private RDTInkTextureAtlasViewModel? _vm;
    private bool _updatingPartName;
    private readonly Dictionary<RDTInkTextureAtlasViewModel.InkTextureAtlasMapperViewModel, Border> _overlayBorders = new();

    public RDTInkAtlasView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as RDTInkTextureAtlasViewModel);

        SlotSelection.SelectionChanged += (_, _) =>
        {
            if (_vm is null) return;
            if (SlotSelection.SelectedItem is string label && label.StartsWith("Slot ", StringComparison.Ordinal)
                && int.TryParse(label["Slot ".Length..], out var slotIdx)
                && slotIdx != _vm.CurrentSlot)
            {
                _vm.RenderAtlas(slotIdx);
                RebuildCanvasOverlay();
                RefreshSelectedPart();
            }
        };

        PartNameBox.LostFocus += (_, _) => CommitPartNameEdit();
        PartNameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                CommitPartNameEdit();
                e.Handled = true;
            }
        };
    }

    public RDTInkAtlasView(RDTInkTextureAtlasViewModel vm) : this()
    {
        DataContext = vm;
    }

    private void Attach(RDTInkTextureAtlasViewModel? vm)
    {
        if (_vm is not null)
            _vm.PropertyChanged -= OnVmPropertyChanged;

        _vm = vm;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            var slots = _vm.GetUsedSlotNames();
            SlotSelection.ItemsSource = slots;
            if (slots.Count > 0)
                SlotSelection.SelectedIndex = 0;
        }
        else
        {
            SlotSelection.ItemsSource = null;
        }

        RebuildCanvasOverlay();
        RefreshSelectedPart();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (e.PropertyName is nameof(RDTInkTextureAtlasViewModel.Image)
                or nameof(RDTInkTextureAtlasViewModel.OverlayItems)
                or nameof(RDTInkTextureAtlasViewModel.IsLoaded))
            {
                RebuildCanvasOverlay();
            }
            if (e.PropertyName == nameof(RDTInkTextureAtlasViewModel.SelectedItem))
            {
                RefreshSelectedPart();
            }
        });
    }

    private void RebuildCanvasOverlay()
    {
        _overlayBorders.Clear();
        if (_vm is null)
        {
            ImageCanvasItem.Source = null;
            ImageCanvasItem.Overlay = null;
            LoadingOverlay.IsVisible = false;
            return;
        }

        LoadingOverlay.IsVisible = !_vm.IsLoaded;
        ImageCanvasItem.Source = _vm.Image;

        if (_vm.Image is null)
        {
            ImageCanvasItem.Overlay = null;
            return;
        }

        var overlayCanvas = new Canvas
        {
            Width = _vm.Image.Size.Width,
            Height = _vm.Image.Size.Height,
            Background = Brushes.Transparent
        };

        var cyan50 = Brush.Parse("#8052F1FF");
        var cyanFull = Brush.Parse("#52F1FF");

        foreach (var part in _vm.OverlayItems)
        {
            var border = new Border
            {
                Width = Math.Max(1, part.Width),
                Height = Math.Max(1, part.Height),
                Background = Brushes.Transparent,
                BorderBrush = cyan50,
                BorderThickness = new Thickness(1),
                Opacity = 0.5,
                Child = new TextBlock
                {
                    Text = part.Name,
                    Margin = new Thickness(2, 0, 0, 1),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Foreground = cyan50,
                    FontSize = 10
                }
            };
            ToolTip.SetTip(border, part.Name);
            Canvas.SetLeft(border, part.Left);
            Canvas.SetTop(border, part.Top);

            border.PointerEntered += (_, _) =>
            {
                border.Opacity = 1.0;
                border.BorderBrush = cyanFull;
            };
            border.PointerExited += (_, _) =>
            {
                var isSelected = ReferenceEquals(_vm.SelectedItem, part);
                border.Opacity = isSelected ? 1.0 : 0.5;
                border.BorderBrush = isSelected ? cyanFull : cyan50;
            };
            border.PointerPressed += (_, e) =>
            {
                _vm.SelectedItem = part;
                RefreshSelectedPart();
                e.Handled = true;
            };

            _overlayBorders[part] = border;
            overlayCanvas.Children.Add(border);
        }

        ImageCanvasItem.Overlay = overlayCanvas;

        if (_vm.SelectedItem is null && _vm.OverlayItems.Count > 0)
            _vm.SelectedItem = _vm.OverlayItems[0];
    }

    private void RefreshSelectedPart()
    {
        var selected = _vm?.SelectedItem as RDTInkTextureAtlasViewModel.InkTextureAtlasMapperViewModel;
        var cyan50 = Brush.Parse("#8052F1FF");
        var cyanFull = Brush.Parse("#52F1FF");

        foreach (var (part, border) in _overlayBorders)
        {
            var isSel = ReferenceEquals(part, selected);
            border.Opacity = isSel ? 1.0 : 0.5;
            border.BorderBrush = isSel ? cyanFull : cyan50;
            border.BorderThickness = new Thickness(isSel ? 2 : 1);
        }

        _updatingPartName = true;
        try
        {
            AtlasPathBox.Text = selected?.AtlasPath ?? string.Empty;
            DepotPathBox.Text = selected?.DepotPath ?? string.Empty;
            PartNameBox.Text = selected?.PartName ?? string.Empty;
            TopBox.Text = selected is not null ? selected.Top.ToString("0") : string.Empty;
            LeftBox.Text = selected is not null ? selected.Left.ToString("0") : string.Empty;
            WidthBox.Text = selected is not null ? selected.Width.ToString("0") : string.Empty;
            HeightBox.Text = selected is not null ? selected.Height.ToString("0") : string.Empty;
            RedscriptEditor.Text = selected?.RedscriptExample ?? string.Empty;
            SelectedSpriteImage.Source = selected?.Image;
        }
        finally
        {
            _updatingPartName = false;
        }
    }

    private void CommitPartNameEdit()
    {
        if (_updatingPartName || _vm?.SelectedItem is not RDTInkTextureAtlasViewModel.InkTextureAtlasMapperViewModel selected)
            return;

        var next = PartNameBox.Text?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(next) && next != selected.PartName)
        {
            selected.PartName = next;
            RedscriptEditor.Text = selected.RedscriptExample;
            _vm.Parent.SetIsDirty(true);
        }
    }

    private void OnResetZoomPanClick(object? sender, RoutedEventArgs e) => ImageCanvasItem.ResetZoomPan();

    private async void OnSaveSpritePngClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.SelectedItem is not RDTInkTextureAtlasViewModel.InkTextureAtlasMapperViewModel selected)
            return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider is not { } sp) return;

        var file = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Sprite as PNG",
            SuggestedFileName = $"{selected.PartName}.png",
            DefaultExtension = "png",
            FileTypeChoices = [new FilePickerFileType("PNG Image") { Patterns = ["*.png"] }]
        });
        if (file?.TryGetLocalPath() is { } savePath)
        {
            selected.SaveImageToFile(savePath);
        }
    }
}
