using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using WolvenKit.Core.Wwise;
using WolvenKit.Desktop.Views.Tools;
using Xunit;

namespace WolvenKit.Tests;

public class AudioPlayerTests
{
    [Fact]
    public void AudioPlayerControls_ExistInDesktopAssembly()
    {
        Assert.NotNull(typeof(AudioPlayerView));
        Assert.NotNull(typeof(AudioWaveformControl));
    }

    [Fact]
    public void AudioWaveformAnalyzer_ExtractsPeaksAndSpectrumFromWavBytes()
    {
        const int sampleRate = 44100;
        const int channels = 2;
        const int frames = sampleRate / 2; // 0.5 seconds
        var pcm = new short[frames * channels];
        for (var f = 0; f < frames; f++)
        {
            var v = (short)(Math.Sin(2.0 * Math.PI * 440.0 * f / sampleRate) * 20000.0);
            pcm[f * 2] = v;
            pcm[(f * 2) + 1] = v;
        }

        var wav = BuildPcm16Wav(pcm, sampleRate, channels);
        var data = AudioWaveformAnalyzer.ExtractFromWavBytes(wav, bucketCount: 64, spectrumBins: 16);

        Assert.NotNull(data);
        Assert.Equal(sampleRate, data!.SampleRate);
        Assert.Equal(channels, data.Channels);
        Assert.InRange(data.Duration.TotalSeconds, 0.49, 0.51);
        Assert.Equal(64, data.MinPeaks.Length);
        Assert.Equal(64, data.MaxPeaks.Length);
        Assert.Equal(16, data.SpectrumBands.Length);
        Assert.True(data.MaxPeaks.All(p => p > 0.5f && p <= 1.0f));
        Assert.True(data.MinPeaks.All(p => p < -0.5f && p >= -1.0f));
        Assert.True(data.SpectrumBands.All(b => b > 0.5f && b <= 1.0f));

        Assert.Null(AudioWaveformAnalyzer.ExtractFromWavBytes([]));
        Assert.Null(AudioWaveformAnalyzer.ExtractFromWavBytes(Encoding.ASCII.GetBytes("NOT_A_WAV_HEADER_0000000000000000000000000000")));
    }

    [Fact]
    public void NativeWwtools_LoadsAndRejectsMalformedInputSafely()
    {
        var libPath = OperatingSystem.IsMacOS()
            ? Path.Combine(AppContext.BaseDirectory, "libwwtools.dylib")
            : OperatingSystem.IsWindows()
                ? Path.Combine(AppContext.BaseDirectory, "wwtools.dll")
                : Path.Combine(AppContext.BaseDirectory, "libwwtools.so");

        if (!File.Exists(libPath))
        {
            return;
        }

        var handle = NativeLibrary.Load(libPath);
        try
        {
            Assert.True(NativeLibrary.TryGetExport(handle, "get_wem_to_ogg_size", out _));
            Assert.True(NativeLibrary.TryGetExport(handle, "wem_to_ogg", out _));
        }
        finally
        {
            NativeLibrary.Free(handle);
        }

        Assert.False(Wem.TryConvert([1, 2, 3, 4, 5, 6, 7, 8], out var ogg));
        Assert.Null(ogg);
    }

    [Fact]
    public void AudioPlayerView_TryWriteOffsetWav_SlicesRemainingAudioCleanly()
    {
        const int sampleRate = 48000;
        var samples = new short[sampleRate * 2]; // 2.0 seconds mono
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)(Math.Sin(2.0 * Math.PI * 440.0 * i / sampleRate) * 16000);
        }

        var srcPath = Path.Combine(Path.GetTempPath(), $"wk_slice_src_{Guid.NewGuid():N}.wav");
        var dstPath = Path.Combine(Path.GetTempPath(), $"wk_slice_dst_{Guid.NewGuid():N}.wav");
        try
        {
            File.WriteAllBytes(srcPath, BuildPcm16Wav(samples, sampleRate, channels: 1));
            Assert.True(AudioPlayerView.TryWriteOffsetWav(srcPath, dstPath, TimeSpan.FromSeconds(0.5)));

            var sliced = AudioWaveformAnalyzer.ExtractFromWavFile(dstPath);
            Assert.NotNull(sliced);
            Assert.InRange(sliced!.Duration.TotalSeconds, 1.45, 1.55);
            Assert.Equal(sampleRate, sliced.SampleRate);
            Assert.Equal(1, sliced.Channels);

            Assert.False(AudioPlayerView.TryWriteOffsetWav(srcPath, dstPath, TimeSpan.FromSeconds(5.0)));
        }
        finally
        {
            if (File.Exists(srcPath)) File.Delete(srcPath);
            if (File.Exists(dstPath)) File.Delete(dstPath);
        }
    }

    private static byte[] BuildPcm16Wav(short[] samples, int sampleRate, int channels)
    {
        var dataSize = samples.Length * 2;
        var wav = new byte[44 + dataSize];
        Encoding.ASCII.GetBytes("RIFF", wav.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4, 4), 36 + dataSize);
        Encoding.ASCII.GetBytes("WAVE", wav.AsSpan(8, 4));
        Encoding.ASCII.GetBytes("fmt ", wav.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20, 2), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22, 2), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28, 4), sampleRate * channels * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32, 2), (short)(channels * 2));
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34, 2), 16);
        Encoding.ASCII.GetBytes("data", wav.AsSpan(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40, 4), dataSize);

        for (var i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + (i * 2), 2), samples[i]);
        }

        return wav;
    }
}
