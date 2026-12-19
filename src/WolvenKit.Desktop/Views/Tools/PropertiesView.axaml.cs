using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using WolvenKit.App.ViewModels.Tools;

namespace WolvenKit.Desktop.Views.Tools;

public sealed record FilePropertyEntry(string Name, string Value);

public partial class PropertiesView : UserControl
{
    private readonly ObservableCollection<FilePropertyEntry> _rows = [];
    private readonly ScaleTransform _imageScale = new(1.0, 1.0);
    private readonly TranslateTransform _imageTranslate = new(0.0, 0.0);

    private PropertiesViewModel? _vm;
    private bool _isPanning;
    private Point _panStart;
    private double _panOriginX;
    private double _panOriginY;

    public PropertiesView()
    {
        InitializeComponent();

        PropertyRowsList.ItemsSource = _rows;
        PreviewImage.RenderTransform = new TransformGroup
        {
            Children = { _imageScale, _imageTranslate },
        };

        DataContextChanged += OnDataContextChanged;
        DetachedFromVisualTree += (_, _) => AudioPlayer.StopPlayback();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _vm = DataContext as PropertiesViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnViewModelPropertyChanged;
            RefreshPropertyRows();
            RefreshAudioDisplay();
        }
        else
        {
            _rows.Clear();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(PropertiesViewModel.PE_SelectedItem):
            case nameof(PropertiesViewModel.AB_SelectedItem):
            case nameof(PropertiesViewModel.PE_FileInfoVisible):
            case nameof(PropertiesViewModel.AB_FileInfoVisible):
                Dispatcher.UIThread.Post(RefreshPropertyRows);
                break;

            case nameof(PropertiesViewModel.LoadedBitmapFrame):
                Dispatcher.UIThread.Post(ResetImageTransform);
                break;

            case nameof(PropertiesViewModel.AudioObject):
                Dispatcher.UIThread.Post(RefreshAudioDisplay);
                break;
        }
    }

    private void RefreshPropertyRows()
    {
        _rows.Clear();
        if (_vm is null)
        {
            return;
        }

        object? target = _vm.PE_FileInfoVisible
            ? _vm.PE_SelectedItem
            : _vm.AB_FileInfoVisible
                ? _vm.AB_SelectedItem
                : null;

        if (target is null)
        {
            return;
        }

        foreach (var entry in InspectObjectProperties(target))
        {
            _rows.Add(entry);
        }
    }

    public static IReadOnlyList<FilePropertyEntry> InspectObjectProperties(object target)
    {
        var result = new List<FilePropertyEntry>();
        var props = target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance);

        foreach (var prop in props)
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0)
            {
                continue;
            }

            if (prop.GetCustomAttribute<BrowsableAttribute>() is { Browsable: false })
            {
                continue;
            }

            if (prop.Name is "Changed" or "Changing" or "ThrownExceptions" or "IsChecked")
            {
                continue;
            }

            var displayName = prop.GetCustomAttribute<DisplayAttribute>()?.Name ?? prop.Name;
            string valueText;
            try
            {
                valueText = prop.GetValue(target)?.ToString() ?? string.Empty;
            }
            catch
            {
                valueText = string.Empty;
            }

            result.Add(new FilePropertyEntry(displayName, valueText));
        }

        return result;
    }

    private void RefreshAudioDisplay()
    {
        AudioPlayer.SetAudioObject(_vm?.AudioObject);
    }

    private void ResetImageTransform()
    {
        _imageScale.ScaleX = 1.0;
        _imageScale.ScaleY = 1.0;
        _imageTranslate.X = 0.0;
        _imageTranslate.Y = 0.0;
    }

    private void OnImageResetZoomClick(object? sender, RoutedEventArgs e) => ResetImageTransform();

    private void OnImagePointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        var factor = e.Delta.Y > 0 ? 1.15 : 1.0 / 1.15;
        var next = Math.Clamp(_imageScale.ScaleX * factor, 0.1, 16.0);
        _imageScale.ScaleX = next;
        _imageScale.ScaleY = next;
        e.Handled = true;
    }

    private void OnImagePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(ImageViewport).Properties.IsLeftButtonPressed)
        {
            _isPanning = true;
            _panStart = e.GetPosition(ImageViewport);
            _panOriginX = _imageTranslate.X;
            _panOriginY = _imageTranslate.Y;
            e.Pointer.Capture(ImageViewport);
            e.Handled = true;
        }
    }

    private void OnImagePointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isPanning)
        {
            return;
        }

        var pos = e.GetPosition(ImageViewport);
        _imageTranslate.X = _panOriginX + (pos.X - _panStart.X);
        _imageTranslate.Y = _panOriginY + (pos.Y - _panStart.Y);
    }

    private void OnImagePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_isPanning)
        {
            _isPanning = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }
}
