using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using WolvenKit.App;
using WolvenKit.App.Models;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.Core.Services;
using WolvenKit.Desktop.Services;
using WolvenKit.Desktop.Views.Controls;
using WolvenKit.Desktop.Views.Dialogs;
using WolvenKit.Desktop.Views.Dialogs.Windows;
using WolvenKit.Desktop.Views.Exporters;
using WolvenKit.Desktop.Views.Tools;
using Xunit;

namespace WolvenKit.Tests;

public class UiSprint4DialogTests
{
    private static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    [Fact]
    public void AllTwelveActiveDialogViews_ExistAndAreMappedInMainView()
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

        Assert.DoesNotContain("Sprint 5", mainViewXaml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AllBatch4AAnd4BModalWindowViews_AndSharedControls_ExistInDesktopAssembly()
    {
        Type[] requiredTypes =
        [
            // Shared controls
            typeof(RedTypeTemplateDropdown),
            typeof(FilterableDropdownControl),
            typeof(FilterableChecklistControl),
            typeof(AudioPlayerView),
            typeof(AudioWaveformControl),

            // Batch 4A windows (11)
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

            // Batch 4B windows (15)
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

        Assert.Equal(31, requiredTypes.Length);
        foreach (var type in requiredTypes)
        {
            Assert.NotNull(type);
        }
    }

    [Fact]
    public void DesktopInteractionsRegistrar_WiresAll30UpstreamDelegates_WithoutStubs()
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

            // Initially empty ProjectName / ModName -> Create disabled, no false error text yet
            Assert.False(vm.OkCommand.CanExecute(null));
            Assert.False(vm.HasErrors);

            vm.ProjectName = "123141";
            vm.ModName = "123141";
            Assert.False(vm.HasErrors);
            Assert.True(vm.OkCommand.CanExecute(null));

            // Duplicate directory triggers validation error and disables Create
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

        // Corrupt / truncated buffers safely return null
        Assert.Null(AudioWaveformAnalyzer.ExtractFromWavBytes([]));
        Assert.Null(AudioWaveformAnalyzer.ExtractFromWavBytes(Encoding.ASCII.GetBytes("NOT_A_WAV_HEADER_0000000000000000000000000000")));
    }

    [Fact]
    public void Batch4BDialogViewModels_ValidateAndProduceExpectedResults()
    {
        // LocalizationStringViewModel
        var locVm = new LocalizationStringViewModel();
        Assert.False(locVm.IsValid);
        locVm.SecondaryKey = "my_mod_jacket_name";
        Assert.False(locVm.IsValid);
        locVm.FemaleVariant = "Cyber Jacket";
        Assert.True(locVm.IsValid);

        // PlayerHeadDialogViewModel
        var headVm = new PlayerHeadDialogViewModel();
        Assert.Equal(PhotomodeBodyGender.Female, headVm.BodyGender);
        var femCount = headVm.SelectedFiles.Count;
        Assert.True(femCount > 20);
        headVm.SetBodyGender(PhotomodeBodyGender.Male);
        Assert.Equal(PhotomodeBodyGender.Male, headVm.BodyGender);
        Assert.True(headVm.SelectedFiles.Count > femCount);

        // CopyMeshAppearancesDialogViewModel
        var copyVm = new CopyMeshAppearancesDialogViewModel(["a.mesh", "b.mesh"], [], "");
        Assert.False(copyVm.CanSave);
        copyVm.SelectedOption = @"base\test\c.mesh";
        copyVm.SetSaveButtonState();
        Assert.True(copyVm.CanSave);
        Assert.Contains(@"base\test\c.mesh", copyVm.GetAllSelectedOptions());

        copyVm.UseArchiveXlPatchMesh = true;
        Assert.Equal([""], copyVm.GetAllSelectedOptions());

        // DeleteOrDuplicateComponentDialogViewModel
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

        // Verify the native library loads and exports both P/Invoke symbols.
        var handle = System.Runtime.InteropServices.NativeLibrary.Load(libPath);
        try
        {
            Assert.True(System.Runtime.InteropServices.NativeLibrary.TryGetExport(handle, "get_wem_to_ogg_size", out _));
            Assert.True(System.Runtime.InteropServices.NativeLibrary.TryGetExport(handle, "wem_to_ogg", out _));
        }
        finally
        {
            System.Runtime.InteropServices.NativeLibrary.Free(handle);
        }

        // Malformed WEM input must fail gracefully (return false) without aborting the process.
        Assert.False(WolvenKit.Core.Wwise.Wem.TryConvert([1, 2, 3, 4, 5, 6, 7, 8], out var ogg));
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

            // Offset past the end returns false cleanly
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
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20, 2), 1); // PCM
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
