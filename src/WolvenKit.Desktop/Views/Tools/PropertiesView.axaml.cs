using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using WolvenKit.App.Models;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Core.Wwise;
using WolvenKit.Modkit.RED4;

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
    private Process? _audioProcess;
    private string? _tempWavPath;

    public PropertiesView()
    {
        InitializeComponent();

        PropertyRowsList.ItemsSource = _rows;
        PreviewImage.RenderTransform = new TransformGroup
        {
            Children = { _imageScale, _imageTranslate },
        };

        DataContextChanged += OnDataContextChanged;
        DetachedFromVisualTree += (_, _) => StopAudioPlayback();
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
                Dispatcher.UIThread.Post(() =>
                {
                    StopAudioPlayback();
                    RefreshAudioDisplay();
                });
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
        var audio = _vm?.AudioObject;
        if (audio is null)
        {
            AudioTitleText.Text = string.Empty;
            AudioInfoText.Text = "Select a .wem audio file to preview";
            return;
        }

        AudioTitleText.Text = audio.Title;
        AudioInfoText.Text = $"{FileSystemModel.GetFileSizeStr(audio.Data.Length)} Wwise audio";
    }

    private void OnAudioPlayClick(object? sender, RoutedEventArgs e)
    {
        var audio = _vm?.AudioObject;
        if (audio is null || audio.Data.Length == 0)
        {
            return;
        }

        StopAudioPlayback();

        try
        {
            if (!Wem.TryConvert(audio.Data, out var oggBuffer) || oggBuffer.Length == 0)
            {
                AudioInfoText.Text = "Unable to decode WEM audio (native wwtools unavailable)";
                return;
            }

            _tempWavPath = Path.Combine(Path.GetTempPath(), $"wk_preview_{Guid.NewGuid():N}.wav");
            ModTools.WriteOggBufferToWav(oggBuffer, _tempWavPath);
            var wavLength = new FileInfo(_tempWavPath).Length;

            ProcessStartInfo? psi = null;
            if (OperatingSystem.IsMacOS())
            {
                psi = new ProcessStartInfo("afplay", $"\"{_tempWavPath}\"") { UseShellExecute = false, CreateNoWindow = true };
            }
            else if (OperatingSystem.IsLinux())
            {
                psi = new ProcessStartInfo("aplay", $"\"{_tempWavPath}\"") { UseShellExecute = false, CreateNoWindow = true };
            }
            else if (OperatingSystem.IsWindows())
            {
                psi = new ProcessStartInfo("powershell", $"-NoProfile -Command \"(New-Object Media.SoundPlayer '{_tempWavPath}').PlaySync()\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
            }

            if (psi is not null)
            {
                _audioProcess = Process.Start(psi);
                AudioInfoText.Text = $"Playing ({FileSystemModel.GetFileSizeStr(wavLength)} WAV)";
            }
        }
        catch (Exception ex)
        {
            AudioInfoText.Text = $"Playback failed: {ex.Message}";
        }
    }

    private void OnAudioStopClick(object? sender, RoutedEventArgs e)
    {
        StopAudioPlayback();
        RefreshAudioDisplay();
    }

    private void StopAudioPlayback()
    {
        try
        {
            if (_audioProcess is { HasExited: false })
            {
                _audioProcess.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Ignore shutdown errors
        }
        finally
        {
            _audioProcess?.Dispose();
            _audioProcess = null;
        }

        if (_tempWavPath is not null)
        {
            try
            {
                if (File.Exists(_tempWavPath))
                {
                    File.Delete(_tempWavPath);
                }
            }
            catch
            {
                // Ignore temp cleanup errors
            }

            _tempWavPath = null;
        }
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
