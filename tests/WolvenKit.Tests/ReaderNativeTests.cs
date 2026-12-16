using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using DynamicData;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Codec;
using WolvenKit.Common;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;
using WolvenKit.Common.Services;
using WolvenKit.Core.Compression;
using WolvenKit.Desktop;
using Xunit;

namespace WolvenKit.Tests;

[Collection(ReaderTestProfile.CollectionName)]
public sealed class ReaderNativeTests
{
    [InstalledArchive]
    public async Task Arm64CodecReadsPinnedDictionariesAndADecodedSteamSegment()
    {
        using var profile = new ReaderTestProfile();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        NativeCodecBackendFactory.CreateCurrent().EnsureInstalled();
        var hashes = Assert.IsType<HashServiceExt>(host.Services.GetRequiredService<IHashService>());

        var cruid = host.Services.GetRequiredService<CRUIDService>();
        cruid.Load();
        hashes.LoadGlobalCache();
        hashes.Load();
        await hashes.Loaded;
        await hashes.GlobalCacheLoaded;
        Assert.True(cruid.IsLoaded);
        Assert.Equal(@"base\vehicles\common\materials\fx_cutout.mi", hashes.Get(4250160790755555453UL));

        var root = Environment.GetEnvironmentVariable("WK_GAME_ROOT")!;
        var basePath = Path.Combine(root, "content", "basegame_2_mainmenu.archive");
        using var source = File.OpenRead(basePath);
        source.Position = 158161;
        using var segment = new MemoryStream();
        source.DecompressAndCopySegment(segment, 713, 1762);
        Assert.Equal("22067D86FC73F2BE6235F4C13A670C5BE019AD815CFA95184207D40F4DEB2C76",
            Convert.ToHexString(SHA256.HashData(segment.ToArray())));

        var manager = host.Services.GetRequiredService<IArchiveManager>();
        manager.LoadArchive(basePath, EArchiveSource.Base);
        manager.LoadArchive(Path.Combine(root, "ep1", "lang_en_text.archive"), EArchiveSource.EP1);
        try
        {
            var area = manager.Lookup(3455029899320304452UL, ArchiveManagerScope.Basegame).Value;
            var text = manager.Lookup(15467194099957894677UL, ArchiveManagerScope.Basegame).Value;
            Assert.NotSame(area.GetArchive(), text.GetArchive());
            var shell = host.Services.GetRequiredService<AppViewModel>();
            await shell.OpenRedFileCommand.ExecuteAsync(Assert.IsType<FileEntry>(area));
            var first = Assert.IsType<RedDocumentViewModel>(shell.ActiveDocument);
            await shell.OpenRedFileCommand.ExecuteAsync(Assert.IsType<FileEntry>(text));
            var second = Assert.IsType<RedDocumentViewModel>(shell.ActiveDocument);

            Assert.IsType<gameAreaResource>(first.Cr2wFile.RootChunk);
            Assert.IsType<JsonResource>(second.Cr2wFile.RootChunk);
            Assert.Equal(2, shell.DockedViews.Count);
            var firstTab = Assert.IsType<RDTDataViewModel>(first.GetMainFile());
            var firstChunk = firstTab.GetRootChunk();
            shell.ActiveDocument = first;
            Assert.Same(firstChunk, firstTab.GetRootChunk());
            Assert.NotEmpty(firstChunk!.Properties);
            shell.CloseFile(first);
            shell.CloseFile(second);

            var texturePath = Path.Combine(root, "content", "basegame_4_appearance.archive");
            manager.LoadArchive(texturePath, EArchiveSource.Base);
            var textureEntry = Assert.IsType<FileEntry>(manager.Archives.Lookup(texturePath).Value.Files[3536239982910590909UL]);
            await shell.OpenRedFileCommand.ExecuteAsync(textureEntry);
            var textureDocument = Assert.IsType<RedDocumentViewModel>(shell.ActiveDocument);
            Assert.IsType<CBitmapTexture>(textureDocument.Cr2wFile.RootChunk);
            Assert.NotEmpty(textureDocument.Cr2wFile.Info.BufferInfo);
            Assert.Equal(2, textureDocument.TabItemViewModels.Count);
            var textureDataTab = Assert.IsType<RDTDataViewModel>(textureDocument.TabItemViewModels[0]);
            Assert.IsType<RDTTextureViewModel>(textureDocument.TabItemViewModels[1]);
            Assert.NotNull(textureDataTab.GetRootChunk()!.GetPropertyChild("renderResourceBlob"));
            shell.CloseFile(textureDocument);
        }
        finally
        {
            foreach (var archive in manager.Archives.Items.OfType<Archive>())
                archive.Dispose();
        }
    }

    [InstalledArchive]
    public void Arm64CodecSupportsInProcessOodleCompressAndCr2wWriter()
    {
        NativeCodecBackendFactory.CreateCurrent().EnsureInstalled();
        Assert.True(Oodle.Load());

        // 5 MiB periodic buffer (exceeds the removed 4 MiB Encoder IPC cap and exercises MatchLenStorage fix).
        var raw = new byte[5 * 1024 * 1024];
        for (var i = 0; i < raw.Length; i++)
            raw[i] = (byte)(i % 127);

        IEnumerable<byte> compressedEnum = [];
        var compressedLen = Oodle.Compress(raw, ref compressedEnum, true);
        Assert.True(compressedLen > 0 && compressedLen < raw.Length);
        var compressed = compressedEnum.ToArray();
        Assert.True(Oodle.IsCompressed(compressed));

        var restored = new byte[raw.Length];
        Assert.Equal(raw.Length, Oodle.Decompress(compressed[8..], restored));
        Assert.Equal(SHA256.HashData(raw), SHA256.HashData(restored));

        // In-process CR2WWriter + CR2WReader round-trip with a >256-byte compressed buffer.
        var file = new CR2WFile { RootChunk = new animAnimSet() };
        var bufferBytes = new byte[4096];
        for (var i = 0; i < bufferBytes.Length; i++)
            bufferBytes[i] = (byte)((i * 31) % 251);
        ((animAnimSet)file.RootChunk).AnimationDataChunks.Add(new animAnimDataChunk { Buffer = new SerializationDeferredDataBuffer(bufferBytes) });

        using var ms = new MemoryStream();
        using (var writer = new CR2WWriter(ms, System.Text.Encoding.UTF8, true))
            writer.WriteFile(file);

        ms.Position = 0;
        using var reader = new CR2WReader(ms);
        Assert.Equal(WolvenKit.RED4.Archive.IO.EFileReadErrorCodes.NoError, reader.ReadFile(out var reread));
        Assert.NotNull(reread);
        var rereadSet = Assert.IsType<animAnimSet>(reread!.RootChunk);
        var rereadBytes = Assert.Single(rereadSet.AnimationDataChunks).Buffer.Buffer.GetBytes();
        Assert.Equal(bufferBytes, rereadBytes);
    }

    private sealed class InstalledArchiveAttribute : FactAttribute
    {
        public InstalledArchiveAttribute()
        {
            if (!OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("WK_GAME_ROOT") is null ||
                !File.Exists(Path.Combine(AppContext.BaseDirectory, "native", "osx-arm64", "libwkcodec.dylib")))
                Skip = "Requires the Mac Steam fixture and the staged ARM64 native library.";
        }
    }
}
