using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.Factories;
using WolvenKit.App.Interaction;
using WolvenKit.App.Interaction.Options;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Events;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Common.Model.Arguments;
using WolvenKit.Desktop;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;
using Xunit;
using static WolvenKit.RED4.Types.Enums;

namespace WolvenKit.Tests;

[Collection("GenericHost")]
public sealed class ChunkViewModelAndLutTests
{
    [Fact]
    public async Task Interactions_All30UpstreamDelegatesAndDesktopHooks_HaveSafeDefaults()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"wk_interactions_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var project = new Cp77Project(Path.Combine(tempRoot, "Test.cpmodproj"), "Test", "Test");
            project.CreateDefaultDirectories();

            Assert.Equal(WMessageBoxResult.Yes, await Interactions.ShowMessageBoxAsync("msg", "cap", WMessageBoxButtons.YesNo));
            Assert.Equal(WMessageBoxResult.OK, Interactions.ShowPopup("title", "body"));
            Assert.Equal(WMessageBoxResult.Cancel, Interactions.ShowSaveDialogue("test.xbm"));
            Assert.Equal(WMessageBoxResult.OK, await Interactions.ShowPopupWithWeblinkAsync("t", "m", "https://example.com"));
            Assert.True(Interactions.ShowQuestionYesNo(("q", "c")));
            Assert.True(Interactions.ShowQuestionYesNoCancel(("q", "c")));
            Assert.True(Interactions.ShowErrorPopup(("e", "c")));
            Assert.False(Interactions.DeleteFiles(["a"]));
            Assert.Equal("", await Interactions.ShowRenameBoxAsync("old"));
            Assert.Equal("", await Interactions.ShowInputBoxAsync("title", "val"));
            Assert.Equal(("", false), (Interactions.RenameAndRefactor(("a", true)).Item1, Interactions.RenameAndRefactor(("a", true)).Item2));
            Assert.Empty(Interactions.ShowDeleteOrMoveFilesList(("t", [], project)).Item1);
            Assert.Null(Interactions.ShowDeleteOrDuplicateComponentDialogue(([], true)));
            Assert.False(Interactions.ShowDictionaryAsCopyableList(new ShowDictAsCopyableListDialogOptions("t", "m", new Dictionary<string, List<string>>())));
            Assert.Null(Interactions.AskForSceneInput(new SceneInputDialogOptions("t", "l")).primaryInput);
            Assert.Null(Interactions.ShowDialogueImport(new DialogueImportDialogOptions("p", [], [], [])));
            Assert.Equal("", Interactions.AskForFolderPathInput(("p", project)));
            Assert.Equal("", Interactions.AskForDropdownOption(([], "t", null, null, null, null)));
            Assert.False(Interactions.ShowFirstTimeSetup());
            Assert.False(Interactions.ShowLaunchProfilesView());
            Assert.Null(Interactions.ShowArchiveXlFilesView(project));
            Assert.False(Interactions.ShowMaterialRepositoryView());
            Assert.Empty(Interactions.ShowCollectionView((null, null)));
            Assert.Null(Interactions.ShowSelectSaveView(null));
            Assert.Null(Interactions.ShowCopyMeshAppearancesDialogue(([], "")));
            Assert.False(Interactions.ShowScriptSettingsView(new()));
            Assert.NotNull(Interactions.ShowGenerateInkatlasDialogue(project));
            Assert.NotNull(Interactions.ShowGeneratePropFileModel(project));
            Assert.Null(Interactions.ShowChecklistDialogue(new ChecklistDialogOptions(new Dictionary<string, bool>(), "t", "m")));
            Assert.NotNull(Interactions.ShowGenerateQuestDialogue(project));
            Assert.NotNull(Interactions.ShowGenerateTranslationEntry(project));
            Assert.NotNull(Interactions.AddItemsToStore(project));
            Assert.NotNull(Interactions.ShowNewPlayerHeadView());
            Assert.Null(Interactions.CreateOrEditRadioDialog(project));

            // Cross-platform desktop hooks
            Interactions.SetClipboardText("test");
            Assert.Null(Interactions.ShowSaveFileDialog(("t", "*.bin", "a.bin", null)));
            Assert.Empty(Interactions.ShowOpenFileDialog(("t", "*.bin", false, null)));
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
    public async Task ChunkViewModel_RestoredRelayCommands_ExecuteEndToEnd()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var chunkFactory = host.Services.GetRequiredService<IChunkViewmodelFactory>();
        var appVm = host.Services.GetRequiredService<AppViewModel>();

        var mesh = new CMesh();
        mesh.ExternalMaterials.Add(new CResourceAsyncReference<IMaterial>(@"base\mat_a.mi"));
        mesh.MaterialEntries.Add(new CMeshMaterialEntry
        {
            Name = "mat_a",
            IsLocalInstance = false,
            Index = 0,
        });
        var appearance = new meshMeshAppearance { Name = "default" };
        appearance.ChunkMaterials.Add("mat_a");
        mesh.Appearances.Add(new CHandle<meshMeshAppearance>(appearance));
        mesh.LocalMaterialBuffer = new meshMeshMaterialBuffer { Materials = [] };

        var rootCvm = chunkFactory.ChunkViewModel(mesh, "Root", appVm);
        rootCvm.CalculatePropertiesRecursive();

        var prevInput = Interactions.AskForTextInput;
        var prevSave = Interactions.ShowSaveFileDialog;
        var prevOpen = Interactions.ShowOpenFileDialog;
        var tempDir = Path.Combine(Path.GetTempPath(), $"wk_cvm_cmds_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. AddMaterialAndDefinitionCommand via linked ChunkViewModel.ContextMenu.cs + ICvmTools
            Interactions.AskForTextInput = _ => "mat_added";
            var extMatsCvm = rootCvm.GetPropertyChild("externalMaterials")!;
            await extMatsCvm.AddMaterialAndDefinitionCommand.ExecuteAsync(null);
            Assert.Contains(mesh.MaterialEntries, e => e.Name == "mat_added");
            Assert.Equal(2, mesh.ExternalMaterials.Count);

            // 2. ToggleMaterialDefinitionIsExternalCommand
            var matEntriesCvm = rootCvm.GetPropertyChild("materialEntries")!;
            matEntriesCvm.CalculateProperties();
            var secondEntry = matEntriesCvm.Properties[1];
            Assert.True(secondEntry.ArrayIndexWidth > 0);
            secondEntry.ToggleMaterialDefinitionIsExternalCommand.Execute(null);
            Assert.True(mesh.MaterialEntries[1].IsLocalInstance);

            // 3. RenameMaterialCommand updates both MaterialEntries and Appearances.ChunkMaterials
            Interactions.AskForTextInput = _ => "mat_renamed";
            extMatsCvm.CalculateProperties();
            var firstMatCvm = extMatsCvm.Properties[0];
            firstMatCvm.RefreshContextMenuFlags();
            Assert.True(firstMatCvm.IsMaterial);
            await firstMatCvm.RenameMaterialCommand.ExecuteAsync(null);
            Assert.Equal("mat_renamed", mesh.MaterialEntries[0].Name.GetResolvedText());
            Assert.Equal("mat_renamed", appearance.ChunkMaterials[0].GetResolvedText());

            // 4. GenerateCRUIDCommand on a CRUID property inside an RDTDataViewModel tab
            var docFactory = host.Services.GetRequiredService<IDocumentViewmodelFactory>();
            var comp = new entMeshComponent { Name = "mesh_comp", Id = 0 };
            using var compDoc = docFactory.RedDocumentViewModel(new CR2WFile { RootChunk = comp }, "test.ent", appVm, isReadOnly: false);
            var compTab = Assert.IsType<RDTDataViewModel>(compDoc.GetMainFile());
            var compCvm = compTab.GetRootChunk()!;
            compCvm.CalculateProperties();
            var idCvm = compCvm.GetPropertyChild("id")!;
            idCvm.GenerateCRUIDCommand.Execute(null);
            Assert.NotEqual(0UL, (ulong)comp.Id);

            // 5. ExportChunkCommand writes valid JSON
            var exportPath = Path.Combine(tempDir, "exported_mesh.json");
            Interactions.ShowSaveFileDialog = _ => exportPath;
            rootCvm.ExportChunkCommand.Execute(null);
            Assert.True(File.Exists(exportPath));
            var json = File.ReadAllText(exportPath);
            Assert.Contains("CMesh", json, StringComparison.Ordinal);

            // 6. SaveBufferToDiskCommand & LoadBufferFromDiskCommand
            var bufHolder = new DataBuffer();
            var origBytes = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
            bufHolder.Buffer.SetBytes(origBytes);
            var bufCvm = chunkFactory.ChunkViewModel(bufHolder, "buf", appVm);
            var binPath = Path.Combine(tempDir, "buf.bin");
            Interactions.ShowSaveFileDialog = _ => binPath;
            bufCvm.SaveBufferToDiskCommand.Execute(null);
            Assert.Equal(origBytes, File.ReadAllBytes(binPath));

            var newBytes = new byte[] { 9, 8, 7, 6 };
            File.WriteAllBytes(binPath, newBytes);
            Interactions.ShowOpenFileDialog = _ => [binPath];
            bufCvm.LoadBufferFromDiskCommand.Execute(null);
            Assert.Equal(newBytes, bufHolder.Buffer.GetBytes());
        }
        finally
        {
            Interactions.AskForTextInput = prevInput;
            Interactions.ShowSaveFileDialog = prevSave;
            Interactions.ShowOpenFileDialog = prevOpen;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task RedDocumentViewModel_NewRenameEmbeddedFile_And_MaterialRenameEvent_WorkEndToEnd()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var docFactory = host.Services.GetRequiredService<IDocumentViewmodelFactory>();
        var appVm = host.Services.GetRequiredService<AppViewModel>();

        var cr2w = new CR2WFile { RootChunk = new CMesh() };
        var doc = docFactory.RedDocumentViewModel(cr2w, "test.mesh", appVm, isReadOnly: false);

        var prevRename = Interactions.Rename;
        try
        {
            // 1. NewEmbeddedFileCommand opens TypeSelectorDialogViewModel via AppViewModel.SetActiveDialog
            await doc.NewEmbeddedFileCommand.ExecuteAsync(null);
            var dialog = Assert.IsType<TypeSelectorDialogViewModel>(appVm.ActiveDialog);
            dialog.SelectedEntry = dialog.Entries.First(e => e.UserData is Type t && t == typeof(CBitmapTexture));
            doc.HandleEmbeddedFile(dialog);

            Assert.Null(appVm.ActiveDialog);
            Assert.Single(doc.Cr2wFile.EmbeddedFiles);
            Assert.True(doc.IsDirty);

            var embeddedTab = doc.TabItemViewModels.OfType<RDTDataViewModel>().First(t => t.IsEmbeddedFile);

            // 2. RenameEmbeddedFileCommand renames embedded CR2W entry and tab path
            Interactions.Rename = _ => @"mod\renamed_tex.xbm";
            embeddedTab.RenameEmbeddedFileCommand.Execute(null);
            Assert.Equal(@"mod\renamed_tex.xbm", embeddedTab.FilePath);
            Assert.Equal(@"mod\renamed_tex.xbm", doc.Cr2wFile.EmbeddedFiles[0].FileName.GetResolvedText());

            // 3. Unblocked RDTDataViewModel.OnCNameValueChanged
            var mainTab = Assert.IsType<RDTDataViewModel>(doc.GetMainFile());
            mainTab.OnCNameValueChanged(new ValueChangedEventArgs("old_mat", "new_mat", typeof(CMeshMaterialEntry)));
        }
        finally
        {
            Interactions.Rename = prevRename;
            doc.Dispose();
        }
    }

    [Fact]
    public void RDTTextureViewModel_LutCubeExport_And_HaldPreview_WorkEndToEnd()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var docFactory = host.Services.GetRequiredService<IDocumentViewmodelFactory>();
        var appVm = host.Services.GetRequiredService<AppViewModel>();

        // Build a minimal valid 4x4x4 identity 3D LUT .cube text using invariant formatting
        var sb = new StringBuilder();
        sb.AppendLine("LUT_3D_SIZE 4");
        for (var b = 0; b < 4; b++)
        {
            for (var g = 0; g < 4; g++)
            {
                for (var r = 0; r < 4; r++)
                {
                    sb.AppendLine(FormattableString.Invariant($"{r / 3.0f:F6} {g / 3.0f:F6} {b / 3.0f:F6}"));
                }
            }
        }

        var redImg = RedImage.CreateFromLutCube(sb.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.NotNull(redImg);

        var xbmArgs = new XbmImportArgs
        {
            TextureGroup = GpuWrapApieTextureGroup.TEXG_Generic_LUT,
            Compression = ETextureCompression.TCM_None,
            RawFormat = ETextureRawFormat.TRF_TrueColor,
        };
        var lutXbm = redImg.SaveToXBM(xbmArgs, true);
        lutXbm.Setup.Group = GpuWrapApieTextureGroup.TEXG_Generic_LUT;

        var doc = docFactory.RedDocumentViewModel(new CR2WFile { RootChunk = lutXbm }, "test_lut.xbm", appVm, isReadOnly: false);
        var texTab = Assert.Single(doc.TabItemViewModels.OfType<RDTTextureViewModel>());

        Assert.True(texTab.IsLut);
        Assert.True(texTab.CanExportLut);
        Assert.True(texTab.CanImportLut);

        var prevSave = Interactions.ShowSaveFileDialog;
        var tempCube = Path.Combine(Path.GetTempPath(), $"wk_lut_export_{Guid.NewGuid():N}.cube");
        try
        {
            Interactions.ShowSaveFileDialog = _ => tempCube;
            texTab.SaveAsCubeCommand.Execute(null);

            Assert.True(File.Exists(tempCube));
            var exported = File.ReadAllText(tempCube);
            Assert.Contains("LUT_3D_SIZE", exported, StringComparison.Ordinal);

            var haldPng = texTab.GetPngBytes();
            Assert.NotNull(haldPng);
            Assert.True(haldPng.Length > 100);
        }
        finally
        {
            Interactions.ShowSaveFileDialog = prevSave;
            if (File.Exists(tempCube))
            {
                File.Delete(tempCube);
            }
            doc.Dispose();
        }
    }

    [Fact]
    public async Task LogViewModel_WScriptQuickRunner_DiscoversAndExecutesScript()
    {
        var wscriptDir = ISettingsManager.GetWScriptDir();
        Directory.CreateDirectory(wscriptDir);
        var scriptPath = Path.Combine(wscriptDir, $"log_runner_{Guid.NewGuid():N}.wscript");
        File.WriteAllText(scriptPath, "logger.Info('LOG_QUICK_RUNNER_OK');");

        using var host = GenericHost.CreateHostBuilder([]).Build();
        var logVm = host.Services.GetRequiredService<LogViewModel>();
        var appScript = host.Services.GetRequiredService<AppScriptService>();

        try
        {
            logVm.UpdateScriptsCommand.Execute(null);
            var scriptVm = Assert.Single(logVm.ScriptFiles, s => string.Equals(s.Path, scriptPath, StringComparison.OrdinalIgnoreCase));
            logVm.SelectedScriptFile = scriptVm;
            Assert.True(logVm.CanRunScript);

            await logVm.RunScriptCommand.ExecuteAsync(null);
            Assert.False(logVm.IsRunningScript);
            Assert.Contains(logVm.Entries, e => e.Message.Contains("LOG_QUICK_RUNNER_OK", StringComparison.Ordinal));
        }
        finally
        {
            if (File.Exists(scriptPath))
            {
                File.Delete(scriptPath);
            }
            appScript.RemoveFromCache(scriptPath);
        }
    }

    [Fact]
    public void RedTreeView_DragAndDrop_MovesAndDuplicatesArrayElementsRespectingGuards()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var chunkFactory = host.Services.GetRequiredService<IChunkViewmodelFactory>();
        var docFactory = host.Services.GetRequiredService<IDocumentViewmodelFactory>();
        var appVm = host.Services.GetRequiredService<AppViewModel>();

        var appearance = new meshMeshAppearance { Name = "default" };
        appearance.ChunkMaterials.Add("alpha");
        appearance.ChunkMaterials.Add("beta");
        appearance.ChunkMaterials.Add("gamma");

        using var doc = docFactory.RedDocumentViewModel(new CR2WFile { RootChunk = appearance }, "test.mesh", appVm, isReadOnly: false);
        var tab = Assert.IsType<RDTDataViewModel>(doc.GetMainFile());
        var rootChunk = Assert.Single(tab.Chunks);
        rootChunk.CalculateProperties();
        var arrayChunk = rootChunk.GetPropertyChild("chunkMaterials")!;
        arrayChunk.CalculateProperties();
        Assert.Equal(3, arrayChunk.Properties.Count);

        var alpha = arrayChunk.Properties[0];
        var gamma = arrayChunk.Properties[2];

        // Self-drop is rejected
        Assert.False(WolvenKit.Desktop.Views.Tools.RedTreeView.CanDrop(alpha, alpha, isDuplicate: false));
        // Valid move & duplicate in CArray<>
        Assert.True(WolvenKit.Desktop.Views.Tools.RedTreeView.CanDrop(alpha, gamma, isDuplicate: false));
        Assert.True(WolvenKit.Desktop.Views.Tools.RedTreeView.CanDrop(alpha, gamma, isDuplicate: true));

        // 1. Move "alpha" below "gamma" -> ["beta", "gamma", "alpha"]
        var moved = WolvenKit.Desktop.Views.Tools.RedTreeView.ExecuteDrop(
            [alpha],
            gamma,
            dropBelow: true,
            isDuplicate: false);
        Assert.Equal(1, moved);
        Assert.Equal(["beta", "gamma", "alpha"], appearance.ChunkMaterials.Select(s => s.GetResolvedText() ?? "").ToArray());

        // 2. Ctrl-duplicate "beta" when user cancels confirmation -> no-op
        arrayChunk.RecalculateProperties();
        var cancelled = WolvenKit.Desktop.Views.Tools.RedTreeView.ExecuteDrop(
            [arrayChunk.Properties[0]],
            arrayChunk.Properties[2],
            dropBelow: false,
            isDuplicate: true,
            confirmDuplicate: _ => false);
        Assert.Equal(0, cancelled);
        Assert.Equal(3, appearance.ChunkMaterials.Count);

        // 3. Ctrl-duplicate "beta" above "alpha" when confirmed -> ["beta", "gamma", "beta", "alpha"]
        var duplicated = WolvenKit.Desktop.Views.Tools.RedTreeView.ExecuteDrop(
            [arrayChunk.Properties[0]],
            arrayChunk.Properties[2],
            dropBelow: false,
            isDuplicate: true,
            confirmDuplicate: _ => true);
        Assert.Equal(1, duplicated);
        Assert.Equal(["beta", "gamma", "beta", "alpha"], appearance.ChunkMaterials.Select(s => s.GetResolvedText() ?? "").ToArray());

        // 4. Read-only parent rejects both move and duplicate
        arrayChunk.IsReadOnly = true;
        Assert.False(WolvenKit.Desktop.Views.Tools.RedTreeView.CanDrop(arrayChunk.Properties[0], arrayChunk.Properties[1], isDuplicate: false));
        Assert.False(WolvenKit.Desktop.Views.Tools.RedTreeView.CanDrop(arrayChunk.Properties[0], arrayChunk.Properties[1], isDuplicate: true));

        // 5. Full CStatic<CString> rejects duplicate
        var staticArr = new CStatic<CString>(2) { "one", "two" };
        var staticChunk = chunkFactory.ChunkViewModel(staticArr, "fixed", appVm);
        staticChunk.CalculateProperties();
        Assert.False(WolvenKit.Desktop.Views.Tools.RedTreeView.CanDrop(staticChunk.Properties[0], staticChunk.Properties[1], isDuplicate: true));
    }
}
