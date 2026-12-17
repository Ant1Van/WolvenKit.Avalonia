using System;
using System.ComponentModel;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WolvenKit.App.ViewModels.Documents;

namespace WolvenKit.Desktop.Views.Documents;

/// <summary>
/// 1:1 Avalonia port of upstream WolvenKit/Views/Documents/RDTTextureView.xaml(.cs).
/// </summary>
public partial class RDTTextureView : UserControl
{
    private RDTTextureViewModel? _vm;

    public RDTTextureView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as RDTTextureViewModel);
    }

    public RDTTextureView(RDTTextureViewModel vm) : this()
    {
        DataContext = vm;
    }

    private void Attach(RDTTextureViewModel? vm)
    {
        if (_vm is not null)
            _vm.PropertyChanged -= OnVmPropertyChanged;

        _vm = vm;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            if (!_vm.IsRendered)
                _vm.Render?.Invoke();
        }

        RefreshVisuals();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RDTTextureViewModel.Image) or nameof(RDTTextureViewModel.IsRendered))
            Dispatcher.UIThread.Post(RefreshVisuals);
    }

    private void RefreshVisuals()
    {
        if (_vm is null)
        {
            ImageCanvasItem.Source = null;
            LoadingOverlay.IsVisible = false;
            MetadataText.Text = string.Empty;
            return;
        }

        LoadingOverlay.IsVisible = !_vm.IsRendered;
        ImageCanvasItem.Source = _vm.Image;

        ReplaceTextureMenuItem.IsEnabled = _vm.CanReplaceTexture;
        SaveAsCubeMenuItem.IsEnabled = _vm.CanExportLut;
        LoadFromCubeMenuItem.IsEnabled = _vm.CanImportLut;

        MetadataText.Text = _vm.Width > 0
            ? $"{_vm.Width} × {_vm.Height}  |  {_vm.FormatName}  |  Mips: {_vm.MipLevels}  |  Slices: {_vm.ArraySize}{(_vm.IsLut ? "  |  LUT" : string.Empty)}"
            : "No preview available";
    }

    private void OnResetZoomPanClick(object? sender, RoutedEventArgs e) => ImageCanvasItem.ResetZoomPan();

    private async void OnSaveImageClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var bytes = _vm.GetPngBytes();
        if (bytes is null || bytes.Length == 0) return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider is not { } sp) return;

        var defaultName = Path.GetFileNameWithoutExtension(_vm.FilePath) + ".png";
        var file = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Image",
            SuggestedFileName = defaultName,
            DefaultExtension = "png",
            FileTypeChoices = [new FilePickerFileType("PNG Image") { Patterns = ["*.png"] }]
        });
        if (file?.TryGetLocalPath() is { } savePath)
        {
            await File.WriteAllBytesAsync(savePath, bytes);
        }
    }

    private void OnReplaceTextureClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.ReplaceTextureCommand.CanExecute(null) == true)
            _vm.ReplaceTextureCommand.Execute(null);
    }

    private void OnSaveAsCubeClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.SaveAsCubeCommand.CanExecute(null) == true)
            _vm.SaveAsCubeCommand.Execute(null);
    }

    private void OnLoadFromCubeClick(object? sender, RoutedEventArgs e)
    {
        if (_vm?.LoadFromCubeCommand.CanExecute(null) == true)
            _vm.LoadFromCubeCommand.Execute(null);
    }
}
