using System.Text;
using CP77Tools.Tasks;
using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Codec;
using WolvenKit.Common;
using WolvenKit.Common.FNV1A;
using WolvenKit.Common.Interfaces;
using WolvenKit.Common.Model.Arguments;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.Core.Wwise;
using WolvenKit.Desktop;
using WolvenKit.Modkit.RED4;
using WolvenKit.Modkit.RED4.Opus;
using WolvenKit.Modkit.Scripting;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.CR2W;
using Xunit;

namespace WolvenKit.Tests;

[Collection("GenericHost")]
public sealed class ModkitCompleteTests
{
    public sealed class TestScriptSink
    {
        public List<string> Values { get; } = [];
        public void Record(string value) => Values.Add(value);
    }

    private static string? FindSteamArchiveContentDir()
    {
        var candidates = new[]
        {
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "Steam", "steamapps", "common",
                "Cyberpunk 2077", "archive", "Mac", "content"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "Steam", "steamapps", "common",
                "Cyberpunk 2077", "archive", "pc", "content"),
        };
        return candidates.FirstOrDefault(Directory.Exists);
    }

    [Fact]
    public void ScriptService_And_ConsoleFunctions_ResolveFromGenericHostDi()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var scriptService = host.Services.GetRequiredService<ScriptService>();
        var consoleFunctions = host.Services.GetRequiredService<IConsoleFunctions>();

        Assert.NotNull(scriptService);
        Assert.IsType<ConsoleFunctions>(consoleFunctions);
    }

    [Fact]
    public async Task ScriptService_ExecutesJavaScriptWithV8EngineAndScriptFunctions()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var scriptService = host.Services.GetRequiredService<ScriptService>();
        var logger = host.Services.GetRequiredService<ILoggerService>();
        var archiveManager = host.Services.GetRequiredService<IArchiveManager>();
        var parser = host.Services.GetRequiredService<Red4ParserService>();
        var templateService = host.Services.GetRequiredService<RedTypeTemplateService>();

        var wkit = new ScriptFunctions(logger, archiveManager, parser, templateService);
        var sink = new TestScriptSink();

        var hostObjects = new Dictionary<string, object>
        {
            ["wkit"] = wkit,
            ["sink"] = sink,
        };

        var script = """
            const sum = [10, 20, 12].reduce((a, b) => a + b, 0);
            const changed = wkit.ChangeExtension("base\\textures\\hero.xbm", ".png");
            sink.Record(`sum=${sum}`);
            sink.Record(`path=${changed}`);
            """;

        await scriptService.ExecuteAsync(script, hostObjects);

        Assert.False(scriptService.IsRunning);
        Assert.Equal(2, sink.Values.Count);
        Assert.Equal("sum=42", sink.Values[0]);
        Assert.EndsWith(".png", sink.Values[1], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ConsoleFunctions_HashTask_ComputesFnv1a64Hash()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var consoleFunctions = Assert.IsType<ConsoleFunctions>(host.Services.GetRequiredService<IConsoleFunctions>());
        var logSink = host.Services.GetRequiredService<AppLogSink>();
        var logged = new List<string>();
        void Handler(AppLogEntry e) => logged.Add(e.Message);
        logSink.EntryReceived += Handler;
        try
        {
            const string samplePath = @"base\sound\soundbanks\sfx_container.opusinfo";
            var expectedHash = FNV1A64HashAlgorithm.HashString(samplePath).ToString();

            var rc = consoleFunctions.HashTask([samplePath]);

            Assert.Equal(0, rc);
            Assert.Contains(logged, m => m.Contains(expectedHash, StringComparison.Ordinal));
        }
        finally
        {
            logSink.EntryReceived -= Handler;
        }
    }

    [Fact]
    public async Task Uncook_WriteOggBufferToWav_ProducesValidPcmWavViaNVorbis()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "test-tone.ogg");
        Assert.True(File.Exists(fixturePath), $"Missing test fixture at {fixturePath}");

        var oggBytes = await File.ReadAllBytesAsync(fixturePath);
        Assert.Equal("OggS", Encoding.ASCII.GetString(oggBytes, 0, 4));

        var tempWav = Path.Combine(Path.GetTempPath(), $"wk-nvorbis-{Guid.NewGuid():N}.wav");
        try
        {
            ModTools.WriteOggBufferToWav(oggBytes, tempWav);

            Assert.True(File.Exists(tempWav));
            var wavBytes = await File.ReadAllBytesAsync(tempWav);
            Assert.True(wavBytes.Length > 44);
            Assert.Equal("RIFF", Encoding.ASCII.GetString(wavBytes, 0, 4));
            Assert.Equal("WAVE", Encoding.ASCII.GetString(wavBytes, 8, 4));
            Assert.Equal("fmt ", Encoding.ASCII.GetString(wavBytes, 12, 4));
            Assert.Equal((short)1, BitConverter.ToInt16(wavBytes, 20)); // PCM
            Assert.Equal((short)2, BitConverter.ToInt16(wavBytes, 22)); // stereo
            Assert.Equal(44100, BitConverter.ToInt32(wavBytes, 24));    // 44.1 kHz
            Assert.Equal((short)16, BitConverter.ToInt16(wavBytes, 34)); // 16-bit
            Assert.Equal("data", Encoding.ASCII.GetString(wavBytes, 36, 4));

            var pcmDataSize = BitConverter.ToInt32(wavBytes, 40);
            Assert.True(pcmDataSize > 0);
            Assert.Equal(44 + pcmDataSize, wavBytes.Length);
            Assert.Contains(wavBytes.Skip(44), b => b != 0);
        }
        finally
        {
            if (File.Exists(tempWav))
            {
                File.Delete(tempWav);
            }
        }
    }

    [Fact]
    public async Task ModTools_RealSteamAudio_OpusInfoAndExport_AndOptionalWemConversion()
    {
        var contentDir = FindSteamArchiveContentDir();
        if (contentDir is null)
        {
            return;
        }

        var audio1 = Path.Combine(contentDir, "audio_1_general.archive");
        var audio2 = Path.Combine(contentDir, "audio_2_soundbanks.archive");
        if (!File.Exists(audio1) && !File.Exists(audio2))
        {
            return;
        }

        NativeCodecBackendFactory.CreateCurrent().EnsureInstalled();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var hashService = host.Services.GetRequiredService<IHashService>();
        if (hashService is HashServiceExt ext)
        {
            ext.Load();
        }

        var archiveManager = host.Services.GetRequiredService<IArchiveManager>();
        var modTools = host.Services.GetRequiredService<IModTools>();

        if (File.Exists(audio1))
        {
            archiveManager.LoadArchive(audio1, EArchiveSource.Base);
        }
        if (File.Exists(audio2))
        {
            archiveManager.LoadArchive(audio2, EArchiveSource.Base);
        }

        var tempRoot = Path.Combine(Path.GetTempPath(), "wk-modkit-audio-test-" + Guid.NewGuid().ToString("N"));
        var modDir = Directory.CreateDirectory(Path.Combine(tempRoot, "source", "archive"));
        var rawDir = Directory.CreateDirectory(Path.Combine(tempRoot, "source", "raw"));

        try
        {
            // 1. Real Steam OpusInfo + ExportOpusUsingHash + ModTools.Export(.opusinfo)
            var opusInfo = OpusTools.GetOpusInfo(archiveManager, useProject: false);
            Assert.NotNull(opusInfo);
            Assert.True(opusInfo!.OpusCount > 0);

            var firstHash = opusInfo.OpusHashes[0];
            var opusOutDir = Directory.CreateDirectory(Path.Combine(rawDir.FullName, "opus_direct"));
            Assert.True(OpusTools.ExportOpusUsingHash(opusInfo, archiveManager, [firstHash], useMod: false, useProject: false, opusOutDir));

            var directOpusFile = Path.Combine(opusOutDir.FullName, $"{firstHash}.opus");
            Assert.True(File.Exists(directOpusFile), $"Expected exported .opus at {directOpusFile}");
            Assert.True(new FileInfo(directOpusFile).Length > 0);

            // Verify ModTools.Export on sfx_container.opusinfo routes through HandleOpus
            var opusInfoEntry = archiveManager.GetGameFile(@"base\sound\soundbanks\sfx_container.opusinfo", false, false);
            Assert.NotNull(opusInfoEntry);
            var opusInfoRel = Path.Combine("base", "sound", "soundbanks", "sfx_container.opusinfo");
            var opusInfoPath = Path.Combine(modDir.FullName, opusInfoRel);
            Directory.CreateDirectory(Path.GetDirectoryName(opusInfoPath)!);
            await using (var fs = File.Create(opusInfoPath))
            {
                await opusInfoEntry!.ExtractAsync(fs);
            }

            var opusExportArgs = new GlobalExportArgs();
            opusExportArgs.Get<OpusExportArgs>().UseMod = false;
            opusExportArgs.Get<OpusExportArgs>().SelectedForExport = [firstHash];
            Assert.True(modTools.Export(new FileInfo(opusInfoPath), opusExportArgs, modDir, rawDir));

            var modToolsOpusFile = Path.Combine(rawDir.FullName, $"{firstHash}.opus");
            Assert.True(File.Exists(modToolsOpusFile), $"Expected ModTools exported .opus at {modToolsOpusFile}");
            Assert.True(new FileInfo(modToolsOpusFile).Length > 0);

            // 2. When native wwtools is available (macOS ARM64 / Linux ARM64 / Windows x64 / Linux x64), verify full .wem -> .Ogg and .Wav export
            var nativeWwtoolsName = OperatingSystem.IsMacOS() ? "libwwtools.dylib"
                : OperatingSystem.IsWindows() ? "wwtools.dll"
                : "libwwtools.so";
            var hasNativeWwtools = File.Exists(Path.Combine(AppContext.BaseDirectory, nativeWwtoolsName));

            FileEntry? convertibleWem = null;
            byte[]? wemBytes = null;
            foreach (var candidate in archiveManager.Archives.Items
                .SelectMany(a => a.Files.Values)
                .OfType<FileEntry>()
                .Where(f => f.Extension.Equals(".wem", StringComparison.OrdinalIgnoreCase) && f.Size > 1024 && f.Size < 256 * 1024)
                .Take(32))
            {
                using var ms = new MemoryStream();
                await candidate.ExtractAsync(ms);
                var data = ms.ToArray();
                if (Wem.TryConvert(data, out var probeOgg) && probeOgg.Length > 64)
                {
                    convertibleWem = candidate;
                    wemBytes = data;
                    break;
                }
            }

            if (hasNativeWwtools)
            {
                Assert.NotNull(convertibleWem);
                Assert.NotNull(wemBytes);
            }

            if (convertibleWem is not null && wemBytes is not null)
            {
                var wemRel = convertibleWem.FileName.Replace('\\', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                var wemPath = Path.Combine(modDir.FullName, wemRel);
                Directory.CreateDirectory(Path.GetDirectoryName(wemPath)!);
                await File.WriteAllBytesAsync(wemPath, wemBytes);

                var oggExportArgs = new GlobalExportArgs();
                oggExportArgs.Get<WemExportArgs>().wemExportType = WemExportTypes.Ogg;
                Assert.True(modTools.Export(new FileInfo(wemPath), oggExportArgs, modDir, rawDir));

                var exportedOgg = Path.ChangeExtension(Path.Combine(rawDir.FullName, wemRel), WemExportTypes.Ogg.ToString());
                Assert.True(File.Exists(exportedOgg));
                Assert.Equal("OggS", Encoding.ASCII.GetString(await File.ReadAllBytesAsync(exportedOgg), 0, 4));

                var wavExportArgs = new GlobalExportArgs();
                wavExportArgs.Get<WemExportArgs>().wemExportType = WemExportTypes.Wav;
                Assert.True(modTools.Export(new FileInfo(wemPath), wavExportArgs, modDir, rawDir));

                var exportedWav = Path.ChangeExtension(Path.Combine(rawDir.FullName, wemRel), WemExportTypes.Wav.ToString());
                Assert.True(File.Exists(exportedWav));
                var wavBytes = await File.ReadAllBytesAsync(exportedWav);
                Assert.Equal("RIFF", Encoding.ASCII.GetString(wavBytes, 0, 4));
                Assert.Equal("WAVE", Encoding.ASCII.GetString(wavBytes, 8, 4));

                var waveform = WolvenKit.Desktop.Views.Tools.AudioWaveformAnalyzer.ExtractFromWavFile(exportedWav);
                Assert.NotNull(waveform);
                Assert.True(waveform!.Duration.TotalMilliseconds > 10);
                Assert.True(waveform.SampleRate >= 8000);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
