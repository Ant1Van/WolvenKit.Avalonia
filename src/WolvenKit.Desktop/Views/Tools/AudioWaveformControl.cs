using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WolvenKit.Desktop.Views.Tools;

public enum AudioVisualizationMode
{
    SpectrumAnalyzer,
    PolygonWaveForm,
    PolylineWaveForm,
}

public sealed record AudioWaveformData(
    float[] MinPeaks,
    float[] MaxPeaks,
    float[] SpectrumBands,
    TimeSpan Duration,
    int SampleRate,
    int Channels);

public static class AudioWaveformAnalyzer
{
    public static AudioWaveformData? ExtractFromWavFile(string wavPath, int bucketCount = 128, int spectrumBins = 32)
    {
        if (string.IsNullOrWhiteSpace(wavPath) || !File.Exists(wavPath))
        {
            return null;
        }

        var bytes = File.ReadAllBytes(wavPath);
        return ExtractFromWavBytes(bytes, bucketCount, spectrumBins);
    }

    public static AudioWaveformData? ExtractFromWavBytes(ReadOnlySpan<byte> wavBytes, int bucketCount = 128, int spectrumBins = 32)
    {
        if (wavBytes.Length < 44)
        {
            return null;
        }

        if (Encoding.ASCII.GetString(wavBytes[0..4]) != "RIFF"
            || Encoding.ASCII.GetString(wavBytes[8..12]) != "WAVE")
        {
            return null;
        }

        var channels = 1;
        var sampleRate = 44100;
        var bitsPerSample = 16;
        var dataOffset = -1;
        var dataLength = 0;

        var pos = 12;
        while (pos + 8 <= wavBytes.Length)
        {
            var chunkId = Encoding.ASCII.GetString(wavBytes.Slice(pos, 4));
            var chunkSize = (int)Math.Min((uint)BinaryPrimitives.ReadInt32LittleEndian(wavBytes.Slice(pos + 4, 4)), (uint)(wavBytes.Length - (pos + 8)));
            pos += 8;

            if (chunkId == "fmt " && chunkSize >= 16)
            {
                channels = Math.Max(1, (int)BinaryPrimitives.ReadInt16LittleEndian(wavBytes.Slice(pos + 2, 2)));
                sampleRate = Math.Max(1, BinaryPrimitives.ReadInt32LittleEndian(wavBytes.Slice(pos + 4, 4)));
                bitsPerSample = Math.Max(8, (int)BinaryPrimitives.ReadInt16LittleEndian(wavBytes.Slice(pos + 14, 2)));
            }
            else if (chunkId == "data")
            {
                dataOffset = pos;
                dataLength = chunkSize;
                break;
            }

            pos += chunkSize + (chunkSize & 1);
        }

        if (dataOffset < 0 || dataLength <= 0 || bitsPerSample != 16)
        {
            return null;
        }

        var sampleCount = dataLength / 2;
        var samples = new short[sampleCount];
        var slice = wavBytes.Slice(dataOffset, sampleCount * 2);
        for (var i = 0; i < sampleCount; i++)
        {
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(slice.Slice(i * 2, 2));
        }

        return ExtractFromPcm16(samples, sampleRate, channels, bucketCount, spectrumBins);
    }

    public static AudioWaveformData ExtractFromPcm16(
        ReadOnlySpan<short> samples,
        int sampleRate,
        int channels,
        int bucketCount = 128,
        int spectrumBins = 32)
    {
        channels = Math.Max(1, channels);
        sampleRate = Math.Max(1, sampleRate);
        bucketCount = Math.Max(8, bucketCount);
        spectrumBins = Math.Max(4, spectrumBins);

        var frameCount = samples.Length / channels;
        var duration = TimeSpan.FromSeconds((double)frameCount / sampleRate);

        var minPeaks = new float[bucketCount];
        var maxPeaks = new float[bucketCount];
        var spectrumBands = new float[spectrumBins];

        if (frameCount == 0)
        {
            return new AudioWaveformData(minPeaks, maxPeaks, spectrumBands, duration, sampleRate, channels);
        }

        const float invMax = 1.0f / 32768.0f;

        for (var b = 0; b < bucketCount; b++)
        {
            var startFrame = (int)((long)b * frameCount / bucketCount);
            var endFrame = Math.Max(startFrame + 1, (int)((long)(b + 1) * frameCount / bucketCount));
            endFrame = Math.Min(endFrame, frameCount);

            var minVal = 0.0f;
            var maxVal = 0.0f;
            for (var f = startFrame; f < endFrame; f++)
            {
                float mono = 0;
                var baseIdx = f * channels;
                for (var c = 0; c < channels; c++)
                {
                    mono += samples[baseIdx + c] * invMax;
                }

                mono /= channels;
                if (mono < minVal)
                {
                    minVal = mono;
                }

                if (mono > maxVal)
                {
                    maxVal = mono;
                }
            }

            minPeaks[b] = minVal;
            maxPeaks[b] = maxVal;
        }

        for (var s = 0; s < spectrumBins; s++)
        {
            var startBucket = s * bucketCount / spectrumBins;
            var endBucket = Math.Max(startBucket + 1, (s + 1) * bucketCount / spectrumBins);
            endBucket = Math.Min(endBucket, bucketCount);

            double sumSq = 0;
            var count = 0;
            for (var b = startBucket; b < endBucket; b++)
            {
                var amp = Math.Max(Math.Abs(minPeaks[b]), Math.Abs(maxPeaks[b]));
                sumSq += amp * amp;
                count++;
            }

            spectrumBands[s] = count > 0 ? (float)Math.Clamp(Math.Sqrt(sumSq / count), 0.0, 1.0) : 0.0f;
        }

        return new AudioWaveformData(minPeaks, maxPeaks, spectrumBands, duration, sampleRate, channels);
    }
}

public sealed class AudioWaveformControl : Control
{
    public static readonly StyledProperty<AudioWaveformData?> WaveformDataProperty =
        AvaloniaProperty.Register<AudioWaveformControl, AudioWaveformData?>(nameof(WaveformData));

    public static readonly StyledProperty<AudioVisualizationMode> ModeProperty =
        AvaloniaProperty.Register<AudioWaveformControl, AudioVisualizationMode>(nameof(Mode), AudioVisualizationMode.SpectrumAnalyzer);

    public static readonly StyledProperty<double> PlaybackProgressProperty =
        AvaloniaProperty.Register<AudioWaveformControl, double>(nameof(PlaybackProgress));

    public static readonly StyledProperty<bool> IsPlayingProperty =
        AvaloniaProperty.Register<AudioWaveformControl, bool>(nameof(IsPlaying));

    private static readonly IBrush s_bgBrush = new SolidColorBrush(Color.Parse("#121212"));
    private static readonly IPen s_centerLinePen = new Pen(new SolidColorBrush(Color.Parse("#2B2B2B")), 1);
    private static readonly IBrush s_barLowBrush = new SolidColorBrush(Color.Parse("#52F1FF"));
    private static readonly IBrush s_barMidBrush = new SolidColorBrush(Color.Parse("#28DE55"));
    private static readonly IBrush s_barHighBrush = new SolidColorBrush(Color.Parse("#DF2935"));
    private static readonly IBrush s_barDimBrush = new SolidColorBrush(Color.Parse("#2E5F66"));
    private static readonly IBrush s_polygonFillBrush = new SolidColorBrush(Color.FromArgb(115, 82, 241, 255));
    private static readonly IPen s_polygonStrokePen = new Pen(new SolidColorBrush(Color.Parse("#52F1FF")), 1.25);
    private static readonly IPen s_polylineMaxPen = new Pen(new SolidColorBrush(Color.Parse("#28DE55")), 1.4);
    private static readonly IPen s_polylineMinPen = new Pen(new SolidColorBrush(Color.Parse("#52F1FF")), 1.4);
    private static readonly IPen s_playheadPen = new Pen(new SolidColorBrush(Color.Parse("#DF2935")), 1.8);

    static AudioWaveformControl()
    {
        AffectsRender<AudioWaveformControl>(
            WaveformDataProperty,
            ModeProperty,
            PlaybackProgressProperty,
            IsPlayingProperty);
    }

    public AudioWaveformData? WaveformData
    {
        get => GetValue(WaveformDataProperty);
        set => SetValue(WaveformDataProperty, value);
    }

    public AudioVisualizationMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public double PlaybackProgress
    {
        get => GetValue(PlaybackProgressProperty);
        set => SetValue(PlaybackProgressProperty, Math.Clamp(value, 0.0, 1.0));
    }

    public bool IsPlaying
    {
        get => GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var rect = new Rect(Bounds.Size);
        context.FillRectangle(s_bgBrush, rect);

        if (rect.Width < 4 || rect.Height < 4)
        {
            return;
        }

        var midY = rect.Height * 0.5;
        context.DrawLine(s_centerLinePen, new Point(0, midY), new Point(rect.Width, midY));

        var data = WaveformData;
        if (data is null || data.MaxPeaks.Length == 0)
        {
            return;
        }

        switch (Mode)
        {
            case AudioVisualizationMode.SpectrumAnalyzer:
                RenderSpectrum(context, rect, data);
                break;
            case AudioVisualizationMode.PolygonWaveForm:
                RenderPolygonWaveform(context, rect, data);
                break;
            case AudioVisualizationMode.PolylineWaveForm:
                RenderPolylineWaveform(context, rect, data);
                break;
        }

        if (PlaybackProgress > 0.0 || IsPlaying)
        {
            var x = Math.Clamp(PlaybackProgress, 0.0, 1.0) * rect.Width;
            context.DrawLine(s_playheadPen, new Point(x, 0), new Point(x, rect.Height));
        }
    }

    private void RenderSpectrum(DrawingContext context, Rect rect, AudioWaveformData data)
    {
        var bands = data.SpectrumBands;
        if (bands.Length == 0)
        {
            return;
        }

        var padX = 6.0;
        var padY = 8.0;
        var usableWidth = Math.Max(1.0, rect.Width - (padX * 2));
        var usableHeight = Math.Max(1.0, rect.Height - (padY * 2));
        var slotW = usableWidth / bands.Length;
        var barW = Math.Max(2.0, slotW - 2.0);
        var activeBin = (int)(PlaybackProgress * bands.Length);

        for (var i = 0; i < bands.Length; i++)
        {
            var level = Math.Clamp(bands[i], 0.03f, 1.0f);
            var h = level * usableHeight;
            var x = padX + (i * slotW) + ((slotW - barW) * 0.5);
            var y = rect.Height - padY - h;

            IBrush brush;
            if (IsPlaying && i > activeBin)
            {
                brush = s_barDimBrush;
            }
            else if (level >= 0.80f)
            {
                brush = s_barHighBrush;
            }
            else if (level >= 0.45f)
            {
                brush = s_barMidBrush;
            }
            else
            {
                brush = s_barLowBrush;
            }

            context.FillRectangle(brush, new Rect(x, y, barW, h));
        }
    }

    private static void RenderPolygonWaveform(DrawingContext context, Rect rect, AudioWaveformData data)
    {
        var count = data.MaxPeaks.Length;
        var midY = rect.Height * 0.5;
        var halfH = (rect.Height * 0.5) - 6.0;
        if (halfH <= 1.0)
        {
            return;
        }

        var stepX = rect.Width / Math.Max(1, count - 1);
        var geometry = new StreamGeometry();
        using (var gc = geometry.Open())
        {
            gc.BeginFigure(new Point(0, midY - (Math.Clamp(data.MaxPeaks[0], 0f, 1f) * halfH)), isFilled: true);
            for (var i = 1; i < count; i++)
            {
                var x = i * stepX;
                var y = midY - (Math.Clamp(data.MaxPeaks[i], 0f, 1f) * halfH);
                gc.LineTo(new Point(x, y));
            }

            for (var i = count - 1; i >= 0; i--)
            {
                var x = i * stepX;
                var y = midY + (Math.Clamp(Math.Abs(data.MinPeaks[i]), 0f, 1f) * halfH);
                gc.LineTo(new Point(x, y));
            }

            gc.EndFigure(isClosed: true);
        }

        context.DrawGeometry(s_polygonFillBrush, s_polygonStrokePen, geometry);
    }

    private static void RenderPolylineWaveform(DrawingContext context, Rect rect, AudioWaveformData data)
    {
        var count = data.MaxPeaks.Length;
        var midY = rect.Height * 0.5;
        var halfH = (rect.Height * 0.5) - 6.0;
        if (halfH <= 1.0 || count < 2)
        {
            return;
        }

        var stepX = rect.Width / (count - 1);
        var topGeom = new StreamGeometry();
        using (var gc = topGeom.Open())
        {
            gc.BeginFigure(new Point(0, midY - (Math.Clamp(data.MaxPeaks[0], 0f, 1f) * halfH)), isFilled: false);
            for (var i = 1; i < count; i++)
            {
                gc.LineTo(new Point(i * stepX, midY - (Math.Clamp(data.MaxPeaks[i], 0f, 1f) * halfH)));
            }

            gc.EndFigure(isClosed: false);
        }

        var botGeom = new StreamGeometry();
        using (var gc = botGeom.Open())
        {
            gc.BeginFigure(new Point(0, midY + (Math.Clamp(Math.Abs(data.MinPeaks[0]), 0f, 1f) * halfH)), isFilled: false);
            for (var i = 1; i < count; i++)
            {
                gc.LineTo(new Point(i * stepX, midY + (Math.Clamp(Math.Abs(data.MinPeaks[i]), 0f, 1f) * halfH)));
            }

            gc.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, s_polylineMaxPen, topGeom);
        context.DrawGeometry(null, s_polylineMinPen, botGeom);
    }
}
