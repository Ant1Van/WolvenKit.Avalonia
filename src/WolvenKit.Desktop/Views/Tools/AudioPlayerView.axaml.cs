using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using WolvenKit.App.Models;
using WolvenKit.Core.Wwise;
using WolvenKit.Modkit.RED4;

namespace WolvenKit.Desktop.Views.Tools;

public partial class AudioPlayerView : UserControl
{
    private static readonly string[] s_visualizationNames =
    [
        "Spectrum Analyzer",
        "Polygon WaveForm",
        "Polyline WaveForm",
    ];

    private readonly DispatcherTimer _progressTimer;
    private AudioObject? _audioObject;
    private AudioWaveformData? _waveformData;
    private Process? _audioProcess;
    private string? _preparedWavPath;
    private string? _segmentWavPath;
    private bool _isPaused;
    private DateTimeOffset _playStartedUtc;
    private TimeSpan _elapsedBeforePause;
    private int _decodeGeneration;

    public AudioPlayerView()
    {
        InitializeComponent();

        VisualizationComboBox.ItemsSource = s_visualizationNames;
        VisualizationComboBox.SelectedIndex = 0;

        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _progressTimer.Tick += ProgressTimer_OnTick;

        DetachedFromVisualTree += (_, _) => StopPlaybackAndCleanup(deletePreparedWav: true);
    }

    public void SetAudioObject(AudioObject? audioObject)
    {
        StopPlaybackAndCleanup(deletePreparedWav: true);
        _audioObject = audioObject;
        _waveformData = null;
        WaveformCanvas.WaveformData = null;
        WaveformCanvas.PlaybackProgress = 0;
        WaveformCanvas.IsPlaying = false;

        var gen = Interlocked.Increment(ref _decodeGeneration);

        if (audioObject is null || audioObject.Data.Length == 0)
        {
            FileNameText.Text = string.Empty;
            StatusText.Text = "Select a .wem audio file to preview";
            EmptyStatePanel.IsVisible = true;
            EmptyStateText.Text = "No audio loaded";
            return;
        }

        FileNameText.Text = audioObject.Title;
        StatusText.Text = $"{FileSystemModel.GetFileSizeStr(audioObject.Data.Length)} Wwise audio — decoding...";
        EmptyStatePanel.IsVisible = true;
        EmptyStateText.Text = "Decoding waveform...";

        var rawData = audioObject.Data;
        _ = Task.Run(() =>
        {
            string? tempWav = null;
            AudioWaveformData? waveform = null;
            string status;

            try
            {
                if (!Wem.TryConvert(rawData, out var oggBuffer) || oggBuffer.Length == 0)
                {
                    status = $"{FileSystemModel.GetFileSizeStr(rawData.Length)} Wwise audio (decoder unavailable)";
                }
                else
                {
                    tempWav = Path.Combine(Path.GetTempPath(), $"wk_preview_{Guid.NewGuid():N}.wav");
                    ModTools.WriteOggBufferToWav(oggBuffer, tempWav);
                    waveform = AudioWaveformAnalyzer.ExtractFromWavFile(tempWav);
                    status = waveform is not null
                        ? $"{FormatDuration(waveform.Duration)} · {waveform.SampleRate / 1000.0:0.#} kHz · {waveform.Channels}ch"
                        : $"{FileSystemModel.GetFileSizeStr(rawData.Length)} WAV ready";
                }
            }
            catch (Exception ex)
            {
                TryDeleteFile(tempWav);
                tempWav = null;
                status = $"Decode error: {ex.Message}";
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (Volatile.Read(ref _decodeGeneration) != gen)
                {
                    TryDeleteFile(tempWav);
                    return;
                }

                _preparedWavPath = tempWav;
                _waveformData = waveform;
                WaveformCanvas.WaveformData = waveform;
                EmptyStatePanel.IsVisible = waveform is null;
                EmptyStateText.Text = waveform is null ? "Waveform unavailable" : string.Empty;
                StatusText.Text = status;
            });
        });
    }

    public void StopPlayback() => StopPlaybackAndCleanup(deletePreparedWav: false);

    private void PlayButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_audioObject is null || _audioObject.Data.Length == 0)
        {
            return;
        }

        if (string.IsNullOrEmpty(_preparedWavPath) || !File.Exists(_preparedWavPath))
        {
            StatusText.Text = "Audio is still decoding or could not be decoded.";
            return;
        }

        if (_isPaused)
        {
            StartPlaybackFrom(_elapsedBeforePause);
            return;
        }

        StartPlaybackFrom(TimeSpan.Zero);
    }

    private void PauseButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_isPaused)
        {
            StartPlaybackFrom(_elapsedBeforePause);
            return;
        }

        if (_audioProcess is not { HasExited: false })
        {
            return;
        }

        // Never send SIGSTOP to a managed child Process on Unix/macOS: .NET's SIGCHLD reaper spins
        // on stopped children and deadlocks the process lock. Instead record elapsed time, stop cleanly,
        // and resume from a sliced PCM WAV segment.
        var elapsed = _elapsedBeforePause + (DateTimeOffset.UtcNow - _playStartedUtc);
        if (_waveformData is { Duration.TotalSeconds: > 0 } && elapsed >= _waveformData.Duration)
        {
            StopPlaybackAndCleanup(deletePreparedWav: false);
            StatusText.Text = $"{FormatDuration(_waveformData.Duration)} · {_waveformData.SampleRate / 1000.0:0.#} kHz · {_waveformData.Channels}ch";
            return;
        }

        StopProcessOnly();
        _progressTimer.Stop();
        _elapsedBeforePause = elapsed;
        _isPaused = true;
        WaveformCanvas.IsPlaying = false;
        if (_waveformData is { Duration.TotalSeconds: > 0 })
        {
            WaveformCanvas.PlaybackProgress = Math.Clamp(elapsed.TotalSeconds / _waveformData.Duration.TotalSeconds, 0.0, 1.0);
        }

        StatusText.Text = $"Paused ({FormatDuration(_elapsedBeforePause)})";
    }

    private void StartPlaybackFrom(TimeSpan startOffset)
    {
        if (string.IsNullOrEmpty(_preparedWavPath) || !File.Exists(_preparedWavPath))
        {
            return;
        }

        StopProcessOnly();
        TryDeleteFile(_segmentWavPath);
        _segmentWavPath = null;

        try
        {
            var playPath = _preparedWavPath;
            var effectiveOffset = TimeSpan.Zero;
            if (startOffset > TimeSpan.FromMilliseconds(50))
            {
                var segmentPath = Path.Combine(Path.GetTempPath(), $"wk_preview_seg_{Guid.NewGuid():N}.wav");
                if (TryWriteOffsetWav(_preparedWavPath, segmentPath, startOffset))
                {
                    _segmentWavPath = segmentPath;
                    playPath = segmentPath;
                    effectiveOffset = startOffset;
                }
            }

            ProcessStartInfo? psi = null;
            if (OperatingSystem.IsMacOS())
            {
                psi = new ProcessStartInfo("afplay", $"\"{playPath}\"") { UseShellExecute = false, CreateNoWindow = true };
            }
            else if (OperatingSystem.IsLinux())
            {
                psi = new ProcessStartInfo("aplay", $"\"{playPath}\"") { UseShellExecute = false, CreateNoWindow = true };
            }
            else if (OperatingSystem.IsWindows())
            {
                psi = new ProcessStartInfo("powershell", $"-NoProfile -Command \"(New-Object Media.SoundPlayer '{playPath}').PlaySync()\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
            }

            if (psi is null)
            {
                return;
            }

            _audioProcess = Process.Start(psi);
            _isPaused = false;
            _elapsedBeforePause = effectiveOffset;
            _playStartedUtc = DateTimeOffset.UtcNow;
            if (_waveformData is { Duration.TotalSeconds: > 0 })
            {
                WaveformCanvas.PlaybackProgress = Math.Clamp(effectiveOffset.TotalSeconds / _waveformData.Duration.TotalSeconds, 0.0, 1.0);
            }
            else
            {
                WaveformCanvas.PlaybackProgress = 0;
            }

            WaveformCanvas.IsPlaying = true;
            _progressTimer.Start();
            UpdatePlayingStatus();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Playback failed: {ex.Message}";
        }
    }

    public static bool TryWriteOffsetWav(string sourceWavPath, string destinationWavPath, TimeSpan offset)
    {
        if (offset <= TimeSpan.Zero || !File.Exists(sourceWavPath))
        {
            return false;
        }

        try
        {
            var bytes = File.ReadAllBytes(sourceWavPath);
            if (bytes.Length < 44 ||
                Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF" ||
                Encoding.ASCII.GetString(bytes, 8, 4) != "WAVE")
            {
                return false;
            }

            short audioFormat = 0;
            short channels = 0;
            int sampleRate = 0;
            short bitsPerSample = 0;
            int dataOffset = -1;
            int dataSize = 0;

            var pos = 12;
            while (pos + 8 <= bytes.Length)
            {
                var chunkId = Encoding.ASCII.GetString(bytes, pos, 4);
                var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(pos + 4, 4));
                var chunkDataStart = pos + 8;
                if (chunkSize < 0 || chunkDataStart > bytes.Length)
                {
                    break;
                }

                if (chunkId == "fmt " && chunkSize >= 16 && chunkDataStart + 16 <= bytes.Length)
                {
                    audioFormat = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(chunkDataStart, 2));
                    channels = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(chunkDataStart + 2, 2));
                    sampleRate = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(chunkDataStart + 4, 4));
                    bitsPerSample = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(chunkDataStart + 14, 2));
                }
                else if (chunkId == "data")
                {
                    dataOffset = chunkDataStart;
                    dataSize = Math.Min(chunkSize, bytes.Length - chunkDataStart);
                }

                var padded = chunkSize + (chunkSize & 1);
                if (padded <= 0 || chunkDataStart + padded <= pos)
                {
                    break;
                }

                pos = chunkDataStart + padded;
            }

            if (audioFormat != 1 || channels <= 0 || sampleRate <= 0 || bitsPerSample <= 0 || dataOffset < 0 || dataSize <= 0)
            {
                return false;
            }

            var blockAlign = channels * (bitsPerSample / 8);
            if (blockAlign <= 0)
            {
                return false;
            }

            var skipFrames = (long)Math.Floor(offset.TotalSeconds * sampleRate);
            var skipBytes = skipFrames * blockAlign;
            if (skipBytes <= 0 || skipBytes >= dataSize)
            {
                return false;
            }

            var remainingBytes = (int)(dataSize - skipBytes);
            var outWav = new byte[44 + remainingBytes];
            Encoding.ASCII.GetBytes("RIFF", outWav.AsSpan(0, 4));
            BinaryPrimitives.WriteInt32LittleEndian(outWav.AsSpan(4, 4), 36 + remainingBytes);
            Encoding.ASCII.GetBytes("WAVE", outWav.AsSpan(8, 4));
            Encoding.ASCII.GetBytes("fmt ", outWav.AsSpan(12, 4));
            BinaryPrimitives.WriteInt32LittleEndian(outWav.AsSpan(16, 4), 16);
            BinaryPrimitives.WriteInt16LittleEndian(outWav.AsSpan(20, 2), 1);
            BinaryPrimitives.WriteInt16LittleEndian(outWav.AsSpan(22, 2), channels);
            BinaryPrimitives.WriteInt32LittleEndian(outWav.AsSpan(24, 4), sampleRate);
            BinaryPrimitives.WriteInt32LittleEndian(outWav.AsSpan(28, 4), sampleRate * blockAlign);
            BinaryPrimitives.WriteInt16LittleEndian(outWav.AsSpan(32, 2), (short)blockAlign);
            BinaryPrimitives.WriteInt16LittleEndian(outWav.AsSpan(34, 2), bitsPerSample);
            Encoding.ASCII.GetBytes("data", outWav.AsSpan(36, 4));
            BinaryPrimitives.WriteInt32LittleEndian(outWav.AsSpan(40, 4), remainingBytes);
            Buffer.BlockCopy(bytes, dataOffset + (int)skipBytes, outWav, 44, remainingBytes);
            File.WriteAllBytes(destinationWavPath, outWav);
            return true;
        }
        catch
        {
            TryDeleteFile(destinationWavPath);
            return false;
        }
    }

    private void StopButton_OnClick(object? sender, RoutedEventArgs e)
    {
        StopPlaybackAndCleanup(deletePreparedWav: false);
        if (_waveformData is not null)
        {
            StatusText.Text = $"{FormatDuration(_waveformData.Duration)} · {_waveformData.SampleRate / 1000.0:0.#} kHz · {_waveformData.Channels}ch";
        }
    }

    private void VisualizationComboBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        WaveformCanvas.Mode = VisualizationComboBox.SelectedIndex switch
        {
            1 => AudioVisualizationMode.PolygonWaveForm,
            2 => AudioVisualizationMode.PolylineWaveForm,
            _ => AudioVisualizationMode.SpectrumAnalyzer,
        };
    }

    private void ProgressTimer_OnTick(object? sender, EventArgs e)
    {
        if (_audioProcess is null || _audioProcess.HasExited)
        {
            StopPlaybackAndCleanup(deletePreparedWav: false);
            if (_waveformData is not null)
            {
                StatusText.Text = $"{FormatDuration(_waveformData.Duration)} · {_waveformData.SampleRate / 1000.0:0.#} kHz · {_waveformData.Channels}ch";
            }

            return;
        }

        var elapsed = _elapsedBeforePause + (DateTimeOffset.UtcNow - _playStartedUtc);
        if (_waveformData is { Duration.TotalSeconds: > 0 })
        {
            WaveformCanvas.PlaybackProgress = Math.Clamp(elapsed.TotalSeconds / _waveformData.Duration.TotalSeconds, 0.0, 1.0);
        }

        UpdatePlayingStatus();
    }

    private void UpdatePlayingStatus()
    {
        var elapsed = _elapsedBeforePause + (DateTimeOffset.UtcNow - _playStartedUtc);
        if (_waveformData is not null)
        {
            StatusText.Text = $"Playing {FormatDuration(elapsed)} / {FormatDuration(_waveformData.Duration)}";
        }
        else
        {
            StatusText.Text = $"Playing {FormatDuration(elapsed)}";
        }
    }

    private void StopPlaybackAndCleanup(bool deletePreparedWav)
    {
        StopProcessOnly();
        _progressTimer.Stop();
        _isPaused = false;
        _elapsedBeforePause = TimeSpan.Zero;
        WaveformCanvas.PlaybackProgress = 0;
        WaveformCanvas.IsPlaying = false;

        TryDeleteFile(_segmentWavPath);
        _segmentWavPath = null;

        if (deletePreparedWav)
        {
            TryDeleteFile(_preparedWavPath);
            _preparedWavPath = null;
        }
    }

    private void StopProcessOnly()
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
            // Ignore process shutdown errors.
        }
        finally
        {
            _audioProcess?.Dispose();
            _audioProcess = null;
        }
    }

    private static void TryDeleteFile(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore temp cleanup errors.
        }
    }

    private static string FormatDuration(TimeSpan duration) =>
        duration.TotalHours >= 1
            ? duration.ToString(@"h\:mm\:ss")
            : duration.ToString(@"m\:ss");
}
