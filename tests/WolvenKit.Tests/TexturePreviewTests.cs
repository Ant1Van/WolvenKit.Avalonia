using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using WolvenKit.App.Factories;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Codec;
using WolvenKit.Common;
using WolvenKit.Common.Services;
using WolvenKit.Desktop;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;
using Xunit;

namespace WolvenKit.Tests;

[Collection("GenericHost")]
public sealed class TexturePreviewTests
{
    [Fact]
    public async Task RealSteamXbmAndInkAtlas_CreatePreviewTabs_AndDecodeImages()
    {
        var steamArchives = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", "Steam", "steamapps", "common",
            "Cyberpunk 2077", "archive", "Mac");
        if (!Directory.Exists(steamArchives))
            return;

        var menuArchive = Path.Combine(steamArchives, "basegame_2_mainmenu.archive");
        if (!File.Exists(menuArchive))
            return;

        NativeCodecBackendFactory.CreateCurrent().EnsureInstalled();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var hashService = host.Services.GetRequiredService<IHashService>();
        if (hashService is HashServiceExt ext)
            ext.Load();

        var archiveManager = host.Services.GetRequiredService<IArchiveManager>();
        var parser = host.Services.GetRequiredService<Red4ParserService>();
        var docFactory = host.Services.GetRequiredService<IDocumentViewmodelFactory>();
        var appVm = host.Services.GetRequiredService<AppViewModel>();

        archiveManager.LoadArchive(menuArchive);

        // 1. Real .xbm -> RedDocumentViewModel creates RDTTextureViewModel tab
        var xbmEntry = archiveManager.Archives.Items
            .SelectMany(a => a.Files.Values)
            .OfType<FileEntry>()
            .FirstOrDefault(f => f.Extension.Equals(".xbm", StringComparison.OrdinalIgnoreCase) && f.Size > 1024 && f.Size < 512 * 1024);
        Assert.NotNull(xbmEntry);

        await using (var ms = new MemoryStream())
        {
            await xbmEntry.ExtractAsync(ms);
            ms.Position = 0;
            Assert.True(parser.TryReadRed4File(ms, out var cr2w));

            var doc = docFactory.RedDocumentViewModel(cr2w!, xbmEntry.FileName, appVm, isReadOnly: true);
            var texTab = doc.TabItemViewModels.OfType<RDTTextureViewModel>().FirstOrDefault();
            Assert.NotNull(texTab);
            Assert.Equal("Texture Preview", texTab.Header);
            Assert.True(texTab.Width > 0);
            Assert.True(texTab.Height > 0);

            texTab.OnSelected();
            Assert.True(texTab.IsRendered);

            var pngBytes = texTab.GetPngBytes();
            Assert.NotNull(pngBytes);
            Assert.NotEmpty(pngBytes);
            using var decoded = SKBitmap.Decode(pngBytes);
            Assert.NotNull(decoded);
            Assert.Equal(texTab.Width, decoded.Width);
            Assert.Equal(texTab.Height, decoded.Height);
        }

        // 2. Real .inkatlas -> RedDocumentViewModel creates RDTInkTextureAtlasViewModel tab
        var atlasEntry = archiveManager.Archives.Items
            .SelectMany(a => a.Files.Values)
            .OfType<FileEntry>()
            .FirstOrDefault(f => f.Extension.Equals(".inkatlas", StringComparison.OrdinalIgnoreCase));
        if (atlasEntry is not null)
        {
            await using var ms = new MemoryStream();
            await atlasEntry.ExtractAsync(ms);
            ms.Position = 0;
            Assert.True(parser.TryReadRed4File(ms, out var cr2w));

            var doc = docFactory.RedDocumentViewModel(cr2w!, atlasEntry.FileName, appVm, isReadOnly: true);
            var atlasTab = doc.TabItemViewModels.OfType<RDTInkTextureAtlasViewModel>().FirstOrDefault();
            Assert.NotNull(atlasTab);
            Assert.Equal("Part Mapping", atlasTab.Header);
            Assert.True(atlasTab.IsLoaded);

            if (atlasTab.OverlayItems.Count > 0)
            {
                var firstPart = atlasTab.OverlayItems[0];
                Assert.False(string.IsNullOrWhiteSpace(firstPart.PartName));
                Assert.Contains("SetTexturePart", firstPart.RedscriptExample);
                var tmpPng = Path.Combine(Path.GetTempPath(), $"wk-atlas-part-{Guid.NewGuid():N}.png");
                try
                {
                    if (firstPart.SaveImageToFile(tmpPng))
                    {
                        using var partBmp = SKBitmap.Decode(tmpPng);
                        Assert.NotNull(partBmp);
                        Assert.True(partBmp.Width > 0 && partBmp.Height > 0);
                    }
                }
                finally
                {
                    if (File.Exists(tmpPng)) File.Delete(tmpPng);
                }
            }
        }
    }
}
