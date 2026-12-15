using System.Text;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using WolvenKit.App.Factories;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Desktop;
using WolvenKit.Modkit.RED4.Tools;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace WolvenKit.Tests;

[Collection("GenericHost")]
public sealed class AppToolsCompleteTests
{
    [Fact]
    public void AppTools_AllCoreServicesAndTemplateFiles_ResolveFromGenericHostDi()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();

        var cvmTools = host.Services.GetRequiredService<ICvmTools>();
        var documentTools = host.Services.GetRequiredService<DocumentTools>();
        var projectResourceTools = host.Services.GetRequiredService<ProjectResourceTools>();
        var templateFileTools = host.Services.GetRequiredService<TemplateFileTools>();
        var sceneLipsyncTools = host.Services.GetRequiredService<SceneLipsyncTools>();
        var archiveXlItemService = host.Services.GetRequiredService<ArchiveXlItemService>();
        var meshTools = host.Services.GetRequiredService<MeshTools>();
        var hashToolVm = host.Services.GetRequiredService<HashToolViewModel>();
        var searchReplaceVm = host.Services.GetRequiredService<SearchAndReplaceDialogViewModel>();

        Assert.IsType<CvmTools>(cvmTools);
        Assert.NotNull(documentTools);
        Assert.NotNull(projectResourceTools);
        Assert.NotNull(templateFileTools);
        Assert.NotNull(sceneLipsyncTools);
        Assert.NotNull(archiveXlItemService);
        Assert.NotNull(meshTools);
        Assert.NotNull(hashToolVm);
        Assert.NotNull(searchReplaceVm);

        var yamlTemplate = Path.Combine(AppContext.BaseDirectory, "Resources", "TemplateFiles", "yaml", "photomode_npc_template.yaml");
        var inkatlasTemplate = Path.Combine(AppContext.BaseDirectory, "Resources", "TemplateFiles", "inkatlas", "single_item_template.inkatlas.json");
        Assert.True(File.Exists(yamlTemplate), $"Missing template file: {yamlTemplate}");
        Assert.True(File.Exists(inkatlasTemplate), $"Missing template file: {inkatlasTemplate}");
    }

    [Fact]
    public void InkatlasImageGenerator_GeneratesDummyIconsAndAtlasWithSkiaSharp()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var cr2WTools = host.Services.GetRequiredService<Cr2WTools>();
        var parser = host.Services.GetRequiredService<Red4ParserService>();

        var tempRoot = Path.Combine(Path.GetTempPath(), $"wk_inkatlas_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var project = new Cp77Project(Path.Combine(tempRoot, "TestMod.cpmodproj"), "TestMod", "TestMod");
            project.CreateDefaultDirectories();

            var pngFolder = Path.Combine(tempRoot, "icons_src");
            InkatlasImageGenerator.GenerateDummyIcons(pngFolder, "item_", ["red", "green", "blue"]);

            var generatedPngs = Directory.GetFiles(pngFolder, "*.png");
            Assert.Equal(3, generatedPngs.Length);
            foreach (var png in generatedPngs)
            {
                using var bmp = SKBitmap.Decode(png);
                Assert.NotNull(bmp);
                Assert.Equal(160, bmp.Width);
                Assert.Equal(160, bmp.Height);
            }

            var writtenOriginal = InkatlasImageGenerator.GenerateAtlas(
                pngFolder,
                @"mod\icons",
                "test_icons",
                160,
                160,
                cr2WTools,
                project);

            Assert.True(writtenOriginal);

            var rawAtlasPng = Path.Combine(project.RawDirectory, "mod", "icons", "test_icons.png");
            var rawAtlas1080Png = Path.Combine(project.RawDirectory, "mod", "icons", "test_icons_1080.png");
            var modInkatlasPath = Path.Combine(project.ModDirectory, "mod", "icons", "test_icons.inkatlas");

            Assert.True(File.Exists(rawAtlasPng));
            Assert.True(File.Exists(rawAtlas1080Png));
            Assert.True(File.Exists(modInkatlasPath));

            using (var atlasBmp = SKBitmap.Decode(rawAtlasPng))
            {
                Assert.NotNull(atlasBmp);
                Assert.True(atlasBmp.Width >= 160);
                Assert.True(atlasBmp.Height >= 160);
            }

            using var stream = File.OpenRead(modInkatlasPath);
            Assert.True(parser.TryReadRed4File(stream, out var cr2WFile));
            Assert.NotNull(cr2WFile);
            var atlas = Assert.IsType<inkTextureAtlas>(cr2WFile.RootChunk);
            Assert.NotEmpty(atlas.Slots);
            Assert.Equal(3, atlas.Slots[0].Parts.Count);
            Assert.Equal(@"mod\icons\test_icons.xbm", atlas.Slots[0].Texture.DepotPath.GetResolvedText());
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void ChunkViewModel_SearchAndReplace_And_CvmTools_ModifyMeshMaterials()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var chunkFactory = host.Services.GetRequiredService<IChunkViewmodelFactory>();
        var appVm = host.Services.GetRequiredService<AppViewModel>();
        var cvmTools = host.Services.GetRequiredService<ICvmTools>();

        var mesh = new CMesh();
        mesh.ExternalMaterials.Add(new CResourceAsyncReference<IMaterial>(@"base\old_folder\mat_a.mi"));
        mesh.MaterialEntries.Add(new CMeshMaterialEntry
        {
            Name = "mat_a",
            IsLocalInstance = false,
            Index = 0,
        });
        mesh.LocalMaterialBuffer = new meshMeshMaterialBuffer
        {
            Materials = [],
        };

        var rootCvm = chunkFactory.ChunkViewModel(mesh, "Root", appVm);
        rootCvm.CalculatePropertiesRecursive();

        ChunkViewModel.SearchAndReplace_ResetCaches();
        var replaced = rootCvm.SearchAndReplace("old_folder", "new_folder", isWholeWord: false, isRegex: false);
        Assert.True(replaced >= 1, $"Expected >= 1 replacement, got {replaced}");
        Assert.Equal(@"base\new_folder\mat_a.mi", mesh.ExternalMaterials[0].DepotPath.GetResolvedText());

        // Exercise CvmTools material helpers (AddMaterialAndDefinition + ToPreload / FromPreload roundtrip)
        var externalMaterialsCvm = rootCvm.GetPropertyChild("externalMaterials");
        Assert.NotNull(externalMaterialsCvm);
        cvmTools.AddMaterialAndDefinition(externalMaterialsCvm, "custom_mat");
        Assert.Contains(mesh.MaterialEntries, e => e.Name == "custom_mat");
        Assert.Equal(2, mesh.ExternalMaterials.Count);

        cvmTools.ConvertMaterialsToPreload(rootCvm);
        Assert.True(CvmMaterialTools.HasPreloadMaterials(rootCvm));
        Assert.NotEmpty(mesh.PreloadExternalMaterials);

        cvmTools.ConvertMaterialsFromPreload(rootCvm);
        Assert.False(CvmMaterialTools.HasPreloadMaterials(rootCvm));
        Assert.NotEmpty(mesh.ExternalMaterials);
    }

    [Fact]
    public void YamlHelper_ProjectFileDiff_SceneLipsync_And_DialogViewModels_WorkEndToEnd()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var projectEvents = host.Services.GetRequiredService<IProjectEvents>();

        // 1. YamlHelper scalar-to-sequence upgrade & dedup
        var root = new YamlMappingNode();
        var factories = YamlHelper.EnsureNestedMapping(root, "factories");
        Assert.True(YamlHelper.AddToScalarOrSequence(factories, "items", "mod/a.csv", StringComparison.OrdinalIgnoreCase));
        Assert.False(YamlHelper.AddToScalarOrSequence(factories, "items", "mod/a.csv", StringComparison.OrdinalIgnoreCase));
        Assert.True(YamlHelper.AddToScalarOrSequence(factories, "items", "mod/b.csv", StringComparison.OrdinalIgnoreCase));
        Assert.Same(factories, YamlHelper.FindNestedMapping(root, "factories"));
        var seq = Assert.IsType<YamlSequenceNode>(factories.Children["items"]);
        Assert.Equal(2, seq.Children.Count);

        // 2. ProjectFileDiff snapshot & publish
        var tempDir = Path.Combine(Path.GetTempPath(), $"wk_diff_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var imported = new List<string>();
        var deleted = new List<string>();
        using var subImported = projectEvents.FilesImported.Subscribe(msg =>
        {
            if (msg is FilesImportedMessage.ArchiveFiles af)
            {
                imported.AddRange(af.Files.Select(f => f.FullName));
            }
            else if (msg is FilesImportedMessage.RawFiles rf)
            {
                imported.AddRange(rf.Files.Select(f => f.FullName));
            }
        });
        using var subDeleted = projectEvents.FilesDeleted.Subscribe(msg => deleted.AddRange(msg.AbsolutePaths));
        try
        {
            var keepPath = Path.Combine(tempDir, "keep.txt");
            var removePath = Path.Combine(tempDir, "remove.txt");
            var addPath = Path.Combine(tempDir, "add.txt");
            File.WriteAllText(keepPath, "keep");
            File.WriteAllText(removePath, "remove");

            var before = ProjectFileDiff.Snapshot(tempDir);
            File.Delete(removePath);
            File.WriteAllText(addPath, "add");
            var after = ProjectFileDiff.Snapshot(tempDir);

            ProjectFileDiff.Publish(before, after, projectEvents);
            Assert.Contains(removePath, deleted, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain(keepPath, deleted, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        // 3. SceneEditingHelper lipsync helpers
        var scene = new scnSceneResource();
        var actor = SceneEditingHelper.CreateAndAddActor(scene, "Judy");
        actor.VoicetagId = new scnVoicetagId { Id = 123456UL };
        scene.ScreenplayStore.Lines.Add(new scnscreenplayDialogLine
        {
            Speaker = new scnActorId { Id = actor.ActorId.Id },
            LocstringId = new scnlocLocstringId { Ruid = 0x1234ABCDUL },
        });

        var named = SceneEditingHelper.FillMissingLipsyncAnimationNames(scene);
        Assert.Equal(1, named);
        Assert.Equal("f_000000001234ABCD", scene.ScreenplayStore.Lines[0].FemaleLipsyncAnimationName.GetResolvedText());
        Assert.Equal("m_000000001234ABCD", scene.ScreenplayStore.Lines[0].MaleLipsyncAnimationName.GetResolvedText());

        var voices = SceneEditingHelper.CollectLipsyncVoices(scene);
        var voice = Assert.Single(voices);
        Assert.Single(voice.Lines);

        // 4. SearchAndReplaceDialogViewModel & RDTTextViewModel
        var searchVm = host.Services.GetRequiredService<SearchAndReplaceDialogViewModel>();
        searchVm.SearchText = "foo";
        searchVm.ReplaceText = "bar";
        searchVm.SwapFields();
        Assert.Equal("bar", searchVm.SearchText);
        Assert.Equal("foo", searchVm.ReplaceText);

        var appVm = host.Services.GetRequiredService<AppViewModel>();
        var docFactory = host.Services.GetRequiredService<IDocumentViewmodelFactory>();
        var redDoc = docFactory.RedDocumentViewModel(new CR2WFile { RootChunk = new CBitmapTexture() }, "test.xbm", appVm, isReadOnly: true);
        using var yamlStream = new MemoryStream(Encoding.UTF8.GetBytes("key: value\n"));
        var textTab = new RDTTextViewModel(yamlStream, redDoc);
        Assert.Contains("key: value", textTab.Text, StringComparison.Ordinal);
    }
}
