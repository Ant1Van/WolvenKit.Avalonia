using System.Text;
using System.Text.Json;
using System.Xml;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using WolvenKit.App.Services;
using WolvenKit.Codec;
using WolvenKit.Common;
using WolvenKit.Common.Conversion;
using WolvenKit.Common.DDS;
using WolvenKit.Common.Extensions;
using WolvenKit.Common.Model.Database;
using WolvenKit.Common.PhysX;
using WolvenKit.Common.RED4;
using WolvenKit.Common.Services;
using WolvenKit.Desktop;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;
using Xunit;

namespace WolvenKit.Tests;

[Collection("GenericHost")]
public sealed class CommonCompleteTests
{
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
    public void GeometryCacheService_ResolvesFromGenericHostDi()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var svc = host.Services.GetRequiredService<GeometryCacheService>();
        Assert.NotNull(svc);
    }

    [Fact]
    public void RedImage_Lut_CubeRoundTrip_And_HaldPreview()
    {
        // Build a synthetic 4x4x4 3D LUT .cube file
        const int size = 4;
        var sb = new StringBuilder();
        sb.AppendLine("# Synthetic 3D LUT");
        sb.AppendLine("TITLE \"Test LUT\"");
        sb.AppendLine($"LUT_3D_SIZE {size}");
        for (var b = 0; b < size; b++)
        {
            for (var g = 0; g < size; g++)
            {
                for (var r = 0; r < size; r++)
                {
                    var rf = r / (float)(size - 1);
                    var gf = g / (float)(size - 1);
                    var bf = b / (float)(size - 1);
                    sb.AppendLine(FormattableString.Invariant($"{rf:F6} {gf:F6} {bf:F6}"));
                }
            }
        }

        var lines = sb.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        using var lut = RedImage.CreateFromLutCube(lines);
        Assert.NotNull(lut);
        Assert.Equal(TEX_DIMENSION.TEX_DIMENSION_TEXTURE3D, lut!.Metadata.Dimension);
        Assert.Equal(size, lut.Metadata.Width);
        Assert.Equal(size, lut.Metadata.Height);
        Assert.Equal(size, lut.Metadata.Depth);

        // CreateFromLutCube flips vertically like upstream; flip back before exporting to compare identity
        lut.FlipV();
        var exportedCube = lut.GetLutCube();
        Assert.StartsWith($"LUT_3D_SIZE {size}", exportedCube, StringComparison.Ordinal);
        var exportedLines = exportedCube
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .ToArray();
        Assert.Equal(size * size * size, exportedLines.Length);
        Assert.Equal("0.000000 0.000000 0.000000", exportedLines[0]);
        Assert.Equal("1.000000 1.000000 1.000000", exportedLines[^1]);

        // Verify SaveToCube + SaveToHald (512x512 PNG for haldSize=8)
        var tempDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"wk-lut-test-{Guid.NewGuid():N}"));
        try
        {
            var cubePath = Path.Combine(tempDir.FullName, "test.cube");
            var haldPath = Path.Combine(tempDir.FullName, "test_hald.png");
            lut.SaveToCube(cubePath);
            lut.SaveToHald(haldPath);

            Assert.True(File.Exists(cubePath));
            using var loadedAgain = RedImage.LoadFromFile(cubePath);
            Assert.NotNull(loadedAgain);
            Assert.Equal(size, loadedAgain!.Metadata.Depth);

            Assert.True(File.Exists(haldPath));
            using var haldBmp = SKBitmap.Decode(haldPath);
            Assert.NotNull(haldBmp);
            Assert.Equal(512, haldBmp!.Width);
            Assert.Equal(512, haldBmp.Height);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void InkWidgetSerializer_SerializesWidgetHierarchyToXml()
    {
        var textWidget = new inkTextWidget
        {
            Name = "title_label",
            Text = "Hello Night City"
        };
        var root = new inkCanvasWidget
        {
            Name = "root_canvas",
            Children = new CHandle<inkMultiChildren>(new inkMultiChildren
            {
                Children = [new CHandle<inkWidget>(textWidget)]
            })
        };

        var serializer = new inkWidgetSerializer(root);
        var sb = new StringBuilder();
        using (var writer = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true }))
        {
            serializer.WriteXml(writer);
        }

        var xml = sb.ToString();
        Assert.Contains("inkCanvasWidget", xml, StringComparison.Ordinal);
        Assert.Contains("inkTextWidget", xml, StringComparison.Ordinal);
        Assert.Contains("Hello Night City", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void RedDBContext_CreatesModelAndRoundTripsSqliteEntities()
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"wk-reddb-{Guid.NewGuid():N}.sqlite");
        try
        {
            using (var ctx = new TestRedDbContext(tempDb))
            {
                ctx.Database.EnsureCreated();
                var archive = new RedArchive { Name = "basegame_test.archive", Source = "Base" };
                ctx.Archives!.Add(archive);
                ctx.SaveChanges();

                ctx.Files!.Add(new RedFile { Hash = 123456789UL, Archive = archive });
                ctx.SaveChanges();
            }

            using (var ctx = new TestRedDbContext(tempDb))
            {
                var found = ctx.Files!.Include(f => f.Archive).Single(f => f.Hash == 123456789UL);
                Assert.Equal("basegame_test.archive", found.Archive!.Name);
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(tempDb))
            {
                File.Delete(tempDb);
            }
        }
    }

    private sealed class TestRedDbContext : RedDBContext
    {
        private readonly string _dbPath;
        public TestRedDbContext(string dbPath) => _dbPath = dbPath;
        protected override void OnConfiguring(DbContextOptionsBuilder options) =>
            options.UseSqlite($"Data Source={_dbPath}");
    }

    [Fact]
    public void Utilities_PercentProgress_ObjectDumper_And_JsonElementExtensions()
    {
        var progress = new PercentProgressService();
        progress.Report(0.5);
        progress.Completed();
        Assert.Equal(WolvenKit.Core.Services.EStatus.Ready, progress.Status);

        var dumped = ObjectDumper.Dump(new[] { "nightcity", "Base" });
        Assert.Contains("nightcity", dumped, StringComparison.Ordinal);
        Assert.Contains("Base", dumped, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse("{\"key\":\"val\",\"num\":7}");
        Assert.Equal("val", doc.RootElement.GetProperty("key").GetStringOrDefault("fallback"));
        Assert.Equal("fallback", doc.RootElement.GetProperty("num").GetStringOrDefault("fallback"));
    }

    [Fact]
    public void PhysX_And_RealSteam_GeometryCache_And_LutXbm_ParseWithoutSharpDxOrDirectXTex()
    {
        var contentDir = FindSteamArchiveContentDir();
        if (contentDir is null)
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
        var parser = host.Services.GetRequiredService<Red4ParserService>();

        foreach (var name in new[] { "basegame_1_engine.archive", "basegame_3_nightcity.archive", "basegame_4_gamedata.archive" })
        {
            var path = Path.Combine(contentDir, name);
            if (File.Exists(path))
            {
                archiveManager.LoadArchive(path, EArchiveSource.Base);
            }
        }

        // 1. Real Steam PhysX geometry_cache parsing (BV4TriangleMesh / ConvexMesh)
        var geomCacheEntry = archiveManager.GetGameFile(
            @"base\worlds\03_night_city\sectors\_generated\collisions\03_night_city.geometry_cache",
            includeMods: false,
            includeProject: false);
        Assert.NotNull(geomCacheEntry);
        {
            using var ms = new MemoryStream();
            geomCacheEntry!.Extract(ms);
            ms.Position = 0;
            using var br = new BinaryReader(ms);
            var cr2w = parser.ReadRed4File(br, false);
            Assert.NotNull(cr2w);
            var pgc = Assert.IsType<physicsGeometryCache>(cr2w!.RootChunk);
            Assert.NotNull(pgc.BufferTableSectors);
            Assert.True(pgc.BufferTableSectors.Count > 0);

            var meshes = GeometryCacheReader.ReadBuffer(pgc.BufferTableSectors[0]!.Buffer);
            Assert.NotEmpty(meshes);
            Assert.Contains(meshes, m => m is BV4TriangleMesh { Vertices.Count: > 0 } or ConvexMesh { HullData.HullVertices.Count: > 0 });
        }

        // 2. Real Steam 3D LUT .xbm -> RedImage.FromXBM -> GetLutCube + GetHaldPreview
        var lutValidated = false;
        foreach (var lutEntry in archiveManager.Archives.Items
            .SelectMany(a => a.Files.Values)
            .OfType<FileEntry>()
            .Where(f => f.Extension.Equals(".xbm", StringComparison.OrdinalIgnoreCase) &&
                        f.FileName.Contains("lut", StringComparison.OrdinalIgnoreCase) &&
                        f.Size > 1024 && f.Size < 2 * 1024 * 1024)
            .Take(20))
        {
            using var ms = new MemoryStream();
            lutEntry.Extract(ms);
            ms.Position = 0;
            if (parser.TryReadRed4File(ms, out var lutCr2w) &&
                lutCr2w.RootChunk is CBitmapTexture lutTex &&
                lutTex.Setup.Group == Enums.GpuWrapApieTextureGroup.TEXG_Generic_LUT &&
                lutTex.Depth > 1 && lutTex.Width == lutTex.Depth && lutTex.Height == lutTex.Depth)
            {
                using var img = RedImage.FromXBM(lutTex);
                Assert.Equal(TEX_DIMENSION.TEX_DIMENSION_TEXTURE3D, img.Metadata.Dimension);
                var cube = img.GetLutCube();
                Assert.StartsWith($"LUT_3D_SIZE {lutTex.Depth}", cube, StringComparison.Ordinal);

                var haldPng = img.GetHaldPreview();
                using var bmp = SKBitmap.Decode(haldPng);
                Assert.NotNull(bmp);
                Assert.Equal(512, bmp!.Width);
                Assert.Equal(512, bmp.Height);
                lutValidated = true;
                break;
            }
        }
        Assert.True(lutValidated, "Expected at least one real Steam 3D LUT .xbm to convert to .cube and Hald PNG.");
    }
}
