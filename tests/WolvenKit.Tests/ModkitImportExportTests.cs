using Microsoft.Extensions.DependencyInjection;
using SharpGLTF.Schema2;
using SkiaSharp;
using WolvenKit.App.Services;
using WolvenKit.Codec;
using WolvenKit.Common;
using WolvenKit.Common.DDS;
using WolvenKit.Common.Interfaces;
using WolvenKit.Common.Model;
using WolvenKit.Common.Model.Arguments;
using WolvenKit.Common.Services;
using WolvenKit.Desktop;
using WolvenKit.Modkit.RED4;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;
using Xunit;
using static WolvenKit.RED4.Types.Enums;

namespace WolvenKit.Tests;

[Collection("GenericHost")]
public sealed class ModkitImportExportTests
{
    private static byte[] CreateTestPng(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                bitmap.SetPixel(x, y, new SKColor(
                    (byte)(x * 255 / Math.Max(1, width - 1)),
                    (byte)(y * 255 / Math.Max(1, height - 1)),
                    128,
                    255));
            }
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public void RedImage_Png_Dds_Tga_FlipV_Crop_Xbm_RoundTrip()
    {
        var pngBytes = CreateTestPng(32, 32);
        using var img = RedImage.FromWICBuffer(pngBytes);
        Assert.Equal(32, img.Metadata.Width);
        Assert.Equal(32, img.Metadata.Height);

        // PNG round-trip
        var pngOut = img.SaveToPNGMemory();
        using var decodedPng = SKBitmap.Decode(pngOut);
        Assert.NotNull(decodedPng);
        Assert.Equal(32, decodedPng.Width);
        Assert.Equal(32, decodedPng.Height);

        // TGA round-trip
        var tgaOut = img.SaveToTGAMemory();
        using var fromTga = RedImage.FromTGABuffer(tgaOut);
        Assert.Equal(32, fromTga.Metadata.Width);
        Assert.Equal(32, fromTga.Metadata.Height);

        // FlipV & Crop
        img.FlipV();
        using var cropped = img.Crop(4, 4, 16, 16);
        Assert.Equal(16, cropped.Metadata.Width);
        Assert.Equal(16, cropped.Metadata.Height);

        // DDS BC7 round-trip
        img.Convert(DXGI_FORMAT.DXGI_FORMAT_BC7_UNORM);
        var ddsBytes = img.SaveToDDSMemory();
        Assert.True(ddsBytes.Length > 148);
        Assert.Equal((byte)'D', ddsBytes[0]);
        Assert.Equal((byte)'D', ddsBytes[1]);
        Assert.Equal((byte)'S', ddsBytes[2]);
        Assert.Equal((byte)' ', ddsBytes[3]);

        using var fromDds = RedImage.LoadFromDDSMemory(ddsBytes);
        Assert.NotNull(fromDds);
        Assert.Equal(32, fromDds.Metadata.Width);
        Assert.Equal(32, fromDds.Metadata.Height);
        var pngFromDds = fromDds.SaveToPNGMemory();
        using var decodedDdsPng = SKBitmap.Decode(pngFromDds);
        Assert.NotNull(decodedDdsPng);
        Assert.Equal(32, decodedDdsPng.Width);
        Assert.Equal(32, decodedDdsPng.Height);

        // XBM round-trip
        var xbm = img.SaveToXBM(new XbmImportArgs
        {
            TextureGroup = GpuWrapApieTextureGroup.TEXG_Generic_Color,
            Compression = ETextureCompression.TCM_DXTNoAlpha,
            RawFormat = ETextureRawFormat.TRF_TrueColor,
            IsGamma = true
        }, vFlip: false);
        Assert.NotNull(xbm);
        Assert.Equal(32u, (uint)xbm.Width);
        Assert.Equal(32u, (uint)xbm.Height);
        Assert.NotNull(xbm.RenderTextureResource.RenderResourceBlobPC.Chunk);

        using var fromXbm = RedImage.FromXBM(xbm);
        Assert.Equal(32, fromXbm.Metadata.Width);
        Assert.Equal(32, fromXbm.Metadata.Height);
        var pngFromXbm = fromXbm.SaveToPNGMemory();
        using var decodedXbmPng = SKBitmap.Decode(pngFromXbm);
        Assert.NotNull(decodedXbmPng);
        Assert.Equal(32, decodedXbmPng.Width);
    }

    [Fact]
    public void ModTools_ResolvesFromGenericHostDi()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var modTools = host.Services.GetRequiredService<IModTools>();
        Assert.IsType<ModTools>(modTools);
    }

    [Fact]
    public async Task ModTools_RealSteamAssets_XbmAndMesh_ExportAndImportRoundTrip()
    {
        var steamArchives = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", "Steam", "steamapps", "common",
            "Cyberpunk 2077", "archive", "Mac");
        if (!Directory.Exists(steamArchives))
            return;

        var meshArchivePath = Path.Combine(steamArchives, "basegame_3_nightcity.archive");
        var textureArchivePath = Path.Combine(steamArchives, "basegame_2_mainmenu.archive");
        if (!File.Exists(meshArchivePath) && !File.Exists(textureArchivePath))
            return;

        NativeCodecBackendFactory.CreateCurrent().EnsureInstalled();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var hashService = host.Services.GetRequiredService<IHashService>();
        if (hashService is HashServiceExt ext)
            ext.Load();
        var archiveManager = host.Services.GetRequiredService<IArchiveManager>();
        var modTools = host.Services.GetRequiredService<IModTools>();
        var parser = host.Services.GetRequiredService<Red4ParserService>();

        var tempRoot = Path.Combine(Path.GetTempPath(), "wk-modkit-test-" + Guid.NewGuid().ToString("N"));
        var modDir = Directory.CreateDirectory(Path.Combine(tempRoot, "source", "archive"));
        var rawDir = Directory.CreateDirectory(Path.Combine(tempRoot, "source", "raw"));

        try
        {
            if (File.Exists(textureArchivePath))
                archiveManager.LoadArchive(textureArchivePath);
            if (File.Exists(meshArchivePath))
                archiveManager.LoadArchive(meshArchivePath);

            // 1. Real .xbm -> Export to .png -> Import back to .xbm
            var xbmEntry = archiveManager.Archives.Items
                .SelectMany(a => a.Files.Values)
                .OfType<FileEntry>()
                .FirstOrDefault(f => f.Extension.Equals(".xbm", StringComparison.OrdinalIgnoreCase) && f.Size > 1024 && f.Size < 512 * 1024);
            Assert.NotNull(xbmEntry);

            var xbmRel = xbmEntry.FileName.Replace('\\', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            var xbmPath = Path.Combine(modDir.FullName, xbmRel);
            Directory.CreateDirectory(Path.GetDirectoryName(xbmPath)!);
            await using (var fs = File.Create(xbmPath))
                await xbmEntry.ExtractAsync(fs);

            var exportArgs = new GlobalExportArgs();
            exportArgs.Get<XbmExportArgs>().UncookExtension = EUncookExtension.png;
            Assert.True(modTools.Export(new FileInfo(xbmPath), exportArgs, modDir, rawDir));

            var exportedPng = Path.ChangeExtension(Path.Combine(rawDir.FullName, xbmRel), ".png");
            Assert.True(File.Exists(exportedPng), $"Expected exported PNG at {exportedPng}");
            using (var bmp = SKBitmap.Decode(exportedPng))
            {
                Assert.NotNull(bmp);
                Assert.True(bmp.Width > 0 && bmp.Height > 0);
            }

            // Re-import PNG back into .xbm
            var importArgs = new GlobalImportArgs();
            var rawRelPng = new RedRelativePath(rawDir, Path.GetRelativePath(rawDir.FullName, exportedPng));
            Assert.True(await modTools.Import(rawRelPng, importArgs, modDir));
            await using (var fs = File.OpenRead(xbmPath))
            {
                Assert.True(parser.TryReadRed4File(fs, out var reimportedXbm));
                Assert.IsType<CBitmapTexture>(reimportedXbm!.RootChunk);
            }

            // 2. Real .mesh -> Export to .glb -> Import back to .mesh
            var meshEntry = archiveManager.Archives.Items
                .SelectMany(a => a.Files.Values)
                .OfType<FileEntry>()
                .FirstOrDefault(f => f.Extension.Equals(".mesh", StringComparison.OrdinalIgnoreCase) && f.Size > 4096 && f.Size < 512 * 1024);
            Assert.NotNull(meshEntry);

            var meshRel = meshEntry.FileName.Replace('\\', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            var meshPath = Path.Combine(modDir.FullName, meshRel);
            Directory.CreateDirectory(Path.GetDirectoryName(meshPath)!);
            await using (var fs = File.Create(meshPath))
                await meshEntry.ExtractAsync(fs);

            var meshExportArgs = new GlobalExportArgs();
            meshExportArgs.Get<MeshExportArgs>().meshExportType = MeshExportType.MeshOnly;
            meshExportArgs.Get<MeshExportArgs>().withMaterials = false;
            meshExportArgs.Get<MeshExportArgs>().isGLBinary = true;
            Assert.True(modTools.Export(new FileInfo(meshPath), meshExportArgs, modDir, rawDir));

            var exportedGlb = Path.ChangeExtension(Path.Combine(rawDir.FullName, meshRel), ".glb");
            Assert.True(File.Exists(exportedGlb), $"Expected exported GLB at {exportedGlb}");
            var gltfModel = ModelRoot.Load(exportedGlb);
            Assert.NotNull(gltfModel);
            Assert.NotEmpty(gltfModel.LogicalMeshes);

            // Re-import GLB back into .mesh
            var rawRelGlb = new RedRelativePath(rawDir, Path.GetRelativePath(rawDir.FullName, exportedGlb));
            Assert.True(await modTools.Import(rawRelGlb, new GlobalImportArgs(), modDir));
            await using (var fs = File.OpenRead(meshPath))
            {
                Assert.True(parser.TryReadRed4File(fs, out var reimportedMesh));
                Assert.IsType<CMesh>(reimportedMesh!.RootChunk);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }
}
