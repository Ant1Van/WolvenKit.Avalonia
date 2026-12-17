using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using WolvenKit.App.ViewModels.Documents;

namespace WolvenKit.Desktop.Views.Documents;

/// <summary>
/// 1:1 Avalonia port of upstream WolvenKit/Views/Documents/RDTLayeredTextureView.xaml(.cs).
/// </summary>
public partial class RDTLayeredTextureView : UserControl
{
    private RDTLayeredPreviewViewModel? _vm;

    public RDTLayeredTextureView()
    {
        InitializeComponent();

        LayerListBox.ItemTemplate = new FuncDataTemplate<RDTLayeredPreviewViewModel.ImageEntry>((entry, _) =>
        {
            if (entry is null) return new Panel();
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(4)
            };
            row.Children.Add(new TextBlock
            {
                Text = entry.Name,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.White,
                FontSize = 12,
                Width = 64
            });
            row.Children.Add(new Image
            {
                Width = 140,
                Height = 140,
                Source = entry.Source,
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly
            });
            return row;
        });

        DataContextChanged += (_, _) => Attach(DataContext as RDTLayeredPreviewViewModel);
    }

    public RDTLayeredTextureView(RDTLayeredPreviewViewModel vm) : this()
    {
        DataContext = vm;
    }

    private void Attach(RDTLayeredPreviewViewModel? vm)
    {
        _vm = vm;
        LayerListBox.ItemsSource = _vm?.Images;
        if (_vm is not null && _vm.Images.Count > 0)
        {
            LayerListBox.SelectedIndex = 0;
            ImageCanvasItem.Source = _vm.Images[0].Source;
        }
        else
        {
            ImageCanvasItem.Source = null;
        }
    }

    private void OnLayerSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (LayerListBox.SelectedItem is RDTLayeredPreviewViewModel.ImageEntry entry)
            ImageCanvasItem.Source = entry.Source;
    }

    private void OnResetZoomPanClick(object? sender, RoutedEventArgs e) => ImageCanvasItem.ResetZoomPan();
}
