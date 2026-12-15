using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Exporters;
using WolvenKit.App.ViewModels.Importers;
using WolvenKit.Codec;
using WolvenKit.Common;
using WolvenKit.Common.Model.Arguments;
using WolvenKit.Common.Services;
using WolvenKit.Desktop;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;
using Xunit;

namespace WolvenKit.Tests;

[Collection("GenericHost")]
public sealed class ImportExportToolViewModelsTests
{
    [Fact]
    public void ExportAndImportViewModels_ResolveFromGenericHostDi()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var helper = host.Services.GetRequiredService<ImportExportHelper>();
        var exportVm = host.Services.GetRequiredService<ExportViewModel>();
        var importVm = host.Services.GetRequiredService<ImportViewModel>();

        Assert.NotNull(helper);
        Assert.Equal("Export Tool", exportVm.Header);
        Assert.Equal("Import Tool", importVm.Header);
    }

    [Fact]
    public async Task ExportAndImportViewModels_BatchProcessRealSteamAssets_AndCopyPasteTemplates()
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
        var projectManager = host.Services.GetRequiredService<IProjectManager>();
        var exportVm = host.Services.GetRequiredService<ExportViewModel>();
        var importVm = host.Services.GetRequiredService<ImportViewModel>();
        var parser = host.Services.GetRequiredService<Red4ParserService>();

        var tempRoot = Path.Combine(Path.GetTempPath(), "wk-ie-vm-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var projPath = Path.Combine(tempRoot, "BatchTest.cpmodproj");
        var proj = new Cp77Project(projPath, "BatchTest", "BatchTest") { Author = "Test" };
        proj.CreateDefaultDirectories();
        projectManager.ActiveProject = proj;

        try
        {
            if (File.Exists(textureArchivePath))
                archiveManager.LoadArchive(textureArchivePath);
            if (File.Exists(meshArchivePath))
                archiveManager.LoadArchive(meshArchivePath);

            var xbmEntry = archiveManager.Archives.Items
                .SelectMany(a => a.Files.Values)
                .OfType<FileEntry>()
                .FirstOrDefault(f => f.Extension.Equals(".xbm", StringComparison.OrdinalIgnoreCase) && f.Size > 1024 && f.Size < 512 * 1024);
            var meshEntry = archiveManager.Archives.Items
                .SelectMany(a => a.Files.Values)
                .OfType<FileEntry>()
                .FirstOrDefault(f => f.Extension.Equals(".mesh", StringComparison.OrdinalIgnoreCase) && f.Size > 4096 && f.Size < 512 * 1024);
            Assert.NotNull(xbmEntry);
            Assert.NotNull(meshEntry);

            var xbmRel = xbmEntry.FileName.Replace('\\', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            var meshRel = meshEntry.FileName.Replace('\\', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            var xbmPath = Path.Combine(proj.ModDirectory, xbmRel);
            var meshPath = Path.Combine(proj.ModDirectory, meshRel);
            Directory.CreateDirectory(Path.GetDirectoryName(xbmPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(meshPath)!);

            await using (var fs = File.Create(xbmPath))
                await xbmEntry.ExtractAsync(fs);
            await using (var fs = File.Create(meshPath))
                await meshEntry.ExtractAsync(fs);

            // 1. ExportViewModel scans source/archive
            await exportVm.RefreshCommand.ExecuteAsync(null);
            Assert.Equal(2, exportVm.Items.Count);
            Assert.True(exportVm.HasItems);

            var xbmItem = Assert.Single(exportVm.Items, i => i.BaseFile == xbmPath);
            var meshItem = Assert.Single(exportVm.Items, i => i.BaseFile == meshPath);
            var xbmArgs = Assert.IsType<XbmExportArgs>(xbmItem.Properties);
            var meshArgs = Assert.IsType<MeshExportArgs>(meshItem.Properties);

            // Configure export args (and test Copy/Paste template)
            xbmArgs.UncookExtension = EUncookExtension.png;
            meshArgs.withMaterials = false;
            meshArgs.meshExportType = MeshExportType.MeshOnly;
            meshArgs.isGLBinary = true;

            xbmItem.IsChecked = true;
            exportVm.SelectedObject = xbmItem;
            exportVm.CopyArgumentsTemplateToCommand.Execute(null);
            exportVm.PasteArgumentsTemplateToCommand.Execute(null);

            // Batch export all
            await exportVm.ProcessAllCommand.ExecuteAsync(null);

            var exportedPng = Path.ChangeExtension(Path.Combine(proj.RawDirectory, xbmRel), ".png");
            var exportedGlb = Path.ChangeExtension(Path.Combine(proj.RawDirectory, meshRel), ".glb");
            Assert.True(File.Exists(exportedPng), $"Expected {exportedPng}");
            Assert.True(File.Exists(exportedGlb), $"Expected {exportedGlb}");
            using (var bmp = SKBitmap.Decode(exportedPng))
                Assert.NotNull(bmp);

            // 2. ImportViewModel scans source/raw
            await importVm.RefreshCommand.ExecuteAsync(null);
            Assert.Equal(2, importVm.Items.Count);

            var pngImportItem = Assert.Single(importVm.Items, i => i.BaseFile == exportedPng);
            var glbImportItem = Assert.Single(importVm.Items, i => i.BaseFile == exportedGlb);
            Assert.IsType<XbmImportArgs>(pngImportItem.Properties);
            Assert.IsType<GltfImportArgs>(glbImportItem.Properties);

            // Test DefaultSettingsCommand on XBM import item
            pngImportItem.IsChecked = true;
            importVm.DefaultSettingsCommand.Execute(null);

            // Batch import all
            await importVm.ProcessAllCommand.ExecuteAsync(null);

            await using (var fs = File.OpenRead(xbmPath))
            {
                Assert.True(parser.TryReadRed4File(fs, out var xbmFile));
                Assert.IsType<CBitmapTexture>(xbmFile!.RootChunk);
            }
            await using (var fs = File.OpenRead(meshPath))
            {
                Assert.True(parser.TryReadRed4File(fs, out var meshFile));
                Assert.IsType<CMesh>(meshFile!.RootChunk);
            }
        }
        finally
        {
            projectManager.ActiveProject = null;
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }
}
