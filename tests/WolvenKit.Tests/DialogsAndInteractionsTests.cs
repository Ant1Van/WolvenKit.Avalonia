using System;
using System.IO;
using WolvenKit.App;
using WolvenKit.App.Models;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.Core.Services;
using WolvenKit.Desktop.Services;
using WolvenKit.Desktop.Views.Controls;
using WolvenKit.Desktop.Views.Dialogs;
using WolvenKit.Desktop.Views.Dialogs.Windows;
using Xunit;

namespace WolvenKit.Tests;

public class DialogsAndInteractionsTests
{
    private static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    [Fact]
    public void AllActiveDialogOverlayViews_ExistAndAreMappedInMainView()
    {
        Type[] overlayViews =
        [
            typeof(ProjectWizardView),
            typeof(ProjectSettingsDialogView),
            typeof(MarkdownInfoDialogView),
            typeof(NewFileView),
            typeof(TypeSelectorDialog),
            typeof(CreateTemplateFromChunkDialog),
            typeof(RedTypeTemplateManagerView),
            typeof(ScriptManagerView),
            typeof(SoundModdingView),
            typeof(ExtractEmbeddedFileDialog),
            typeof(ImportArgsDialog),
            typeof(ExportArgsDialog),
        ];

        Assert.Equal(12, overlayViews.Length);
        foreach (var viewType in overlayViews)
        {
            Assert.NotNull(viewType);
        }

        var mainViewXaml = File.ReadAllText(Path.Combine(RepoRoot, "src", "WolvenKit.Desktop", "Views", "Shell", "MainView.axaml"));
        foreach (var viewType in overlayViews)
        {
            Assert.Contains(viewType.Name, mainViewXaml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AllModalWindowViews_AndSharedDialogControls_ExistInDesktopAssembly()
    {
        Type[] requiredTypes =
        [
            // Shared controls
            typeof(RedTypeTemplateDropdown),
            typeof(FilterableDropdownControl),
            typeof(FilterableChecklistControl),

            // Core workflow windows
            typeof(ChooseCollectionView),
            typeof(LaunchProfilesView),
            typeof(MaterialsRepositoryDialog),
            typeof(DeleteOrMoveFilesListDialogView),
            typeof(RenameDialog),
            typeof(FolderPathInputDialogView),
            typeof(SceneInputDialogView),
            typeof(DialogueImportDialogView),
            typeof(ScriptSettingsWindow),
            typeof(SearchAndReplaceDialogView),
            typeof(SaveGameSelectionDialog),

            // Modding generators & CR2W wizards
            typeof(AddArchiveXlFilesDialog),
            typeof(CreatePhotoModeAppDialog),
            typeof(AddInkatlasDialog),
            typeof(AddPropFileDialog),
            typeof(AddQuestDialog),
            typeof(AddRadioExtFilesDialogView),
            typeof(ShowNewPlayerHeadDialog),
            typeof(AddItemsToStoreDialog),
            typeof(CopyMeshAppearancesDialog),
            typeof(DeleteOrDuplicateComponentDialog),
            typeof(ChangeComponentPropertiesDialog),
            typeof(CreateMaterialsDialog),
            typeof(ConvertHairToCCXLMaterialsDialog),
            typeof(SelectFacialAnimationPathDialog),
            typeof(LocalizationStringPopup),
        ];

        Assert.Equal(29, requiredTypes.Length);
        foreach (var type in requiredTypes)
        {
            Assert.NotNull(type);
        }
    }

    [Fact]
    public void DesktopInteractionsRegistrar_WiresAllUpstreamDelegates_WithoutStubs()
    {
        var registrarPath = Path.Combine(RepoRoot, "src", "WolvenKit.Desktop", "Services", "DesktopInteractionsRegistrar.cs");
        var source = File.ReadAllText(registrarPath);

        Assert.DoesNotContain("NotifyNotYetPorted", source, StringComparison.Ordinal);

        string[] expectedRegistrations =
        [
            "Interactions.ShowConfirmation",
            "Interactions.ShowSaveUnsavedChangesDialog",
            "Interactions.ShowPopupWithWeblink",
            "Interactions.AskForTextInput",
            "Interactions.Rename =",
            "Interactions.RenameAndRefactor",
            "Interactions.AskForFolderPathInput",
            "Interactions.ShowDeleteOrMoveFilesList",
            "Interactions.AskForSceneInput",
            "Interactions.ShowDialogueImport",
            "Interactions.ShowScriptSettingsView",
            "Interactions.ShowCollectionView",
            "Interactions.ShowSelectSaveView",
            "Interactions.DeleteFiles",
            "Interactions.ShowFirstTimeSetup",
            "Interactions.AskForDropdownOption",
            "Interactions.ShowDictionaryAsCopyableList",
            "Interactions.ShowChecklistDialogue",
            "Interactions.ShowLaunchProfilesView",
            "Interactions.ShowMaterialRepositoryView",
            "Interactions.ShowArchiveXlFilesView",
            "Interactions.ShowPhotoModeDialogue",
            "Interactions.ShowCopyMeshAppearancesDialogue",
            "Interactions.ShowGenerateInkatlasDialogue",
            "Interactions.ShowGeneratePropFileModel",
            "Interactions.ShowGenerateQuestDialogue",
            "Interactions.ShowGenerateTranslationEntry",
            "Interactions.AddItemsToStore",
            "Interactions.ShowNewPlayerHeadView",
            "Interactions.CreateOrEditRadioDialog",
            "Interactions.ShowDeleteOrDuplicateComponentDialogue",
        ];

        foreach (var entry in expectedRegistrations)
        {
            Assert.Contains(entry, source, StringComparison.Ordinal);
        }

        // Verify filter parser handles Windows-style multi-pattern filters cleanly
        var filters = DesktopInteractionsRegistrar.ParseFilterString("Audio|*.mp3;*.wav|All|*.*");
        Assert.Equal(2, filters.Count);
        Assert.Equal("Audio", filters[0].Name);
        Assert.Equal(["*.mp3", "*.wav"], filters[0].Patterns);
    }

    [Fact]
    public void FilepathValidationTools_AcceptsUnixAbsolutePaths_AndRejectsInvalidSegments()
    {
        if (Path.DirectorySeparatorChar == '/')
        {
            Assert.True(FilepathValidationTools.IsOsFilePathValid("/Users/ant1van/Desktop/test/test.cpmodproj"));
            Assert.True(FilepathValidationTools.IsOsFilePathValid("/tmp/my_mod_project"));
        }

        Assert.True(FilepathValidationTools.IsOsFilePathValid("source/archive/my_mesh.mesh"));
        Assert.True(FilepathValidationTools.IsOsFileNameValid("123141"));
        Assert.True(FilepathValidationTools.IsOsFileNameValid("my_project_1"));

        Assert.False(FilepathValidationTools.IsOsFilePathValid(string.Empty));
        Assert.False(FilepathValidationTools.IsOsFilePathValid("folder/.../file.mesh"));
        Assert.False(FilepathValidationTools.IsOsFilePathValid("folder/   /file.mesh"));
        Assert.False(FilepathValidationTools.IsOsFilePathValid("folder/.."));
    }

    [Fact]
    public void ProjectWizardViewModel_RequiresNonEmptyFields_AndValidatesCleanly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"wk_wizard_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settings = new SettingsManager();
            var vm = new ProjectWizardViewModel(settings)
            {
                ProjectPath = tempDir,
            };

            Assert.False(vm.OkCommand.CanExecute(null));
            Assert.False(vm.HasErrors);

            vm.ProjectName = "123141";
            vm.ModName = "123141";
            Assert.False(vm.HasErrors);
            Assert.True(vm.OkCommand.CanExecute(null));

            Directory.CreateDirectory(Path.Combine(tempDir, "123141"));
            vm.ValidateProjectName();
            Assert.True(vm.HasErrors);
            Assert.False(vm.OkCommand.CanExecute(null));
            Assert.Contains("already exists", vm.WhyNotCreate ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ModdingWizardDialogViewModels_ValidateAndProduceExpectedResults()
    {
        var locVm = new LocalizationStringViewModel();
        Assert.False(locVm.IsValid);
        locVm.SecondaryKey = "my_mod_jacket_name";
        Assert.False(locVm.IsValid);
        locVm.FemaleVariant = "Cyber Jacket";
        Assert.True(locVm.IsValid);

        var headVm = new PlayerHeadDialogViewModel();
        Assert.Equal(PhotomodeBodyGender.Female, headVm.BodyGender);
        var femCount = headVm.SelectedFiles.Count;
        Assert.True(femCount > 20);
        headVm.SetBodyGender(PhotomodeBodyGender.Male);
        Assert.Equal(PhotomodeBodyGender.Male, headVm.BodyGender);
        Assert.True(headVm.SelectedFiles.Count > femCount);

        var copyVm = new CopyMeshAppearancesDialogViewModel(["a.mesh", "b.mesh"], [], "");
        Assert.False(copyVm.CanSave);
        copyVm.SelectedOption = @"base\test\c.mesh";
        copyVm.SetSaveButtonState();
        Assert.True(copyVm.CanSave);
        Assert.Contains(@"base\test\c.mesh", copyVm.GetAllSelectedOptions());

        copyVm.UseArchiveXlPatchMesh = true;
        Assert.Equal([""], copyVm.GetAllSelectedOptions());

        var compVm = new DeleteOrDuplicateComponentDialogViewModel(["mesh_body", "mesh_body_copy"], isDeleting: false);
        compVm.ComponentName = "mesh_body";
        Assert.Equal("mesh_body_copy_copy", compVm.NewComponentName);
    }

    [Fact]
    public void LaunchProfile_DisplayAttributesAreInspectableWithoutThrowing()
    {
        var profile = new LaunchProfile
        {
            Install = true,
            LaunchGame = true,
            LoadLastSave = false,
            LoadSaveName = "ManualSave-1",
        };

        var props = typeof(LaunchProfile).GetProperties();
        Assert.NotEmpty(props);
        foreach (var prop in props)
        {
            var display = (System.ComponentModel.DataAnnotations.DisplayAttribute?)
                Attribute.GetCustomAttribute(prop, typeof(System.ComponentModel.DataAnnotations.DisplayAttribute));
            _ = display?.GetAutoGenerateField();
            _ = display?.GetName();
            _ = display?.GetGroupName();
        }

        Assert.Equal("ManualSave-1", profile.LoadSaveName);
    }
}
