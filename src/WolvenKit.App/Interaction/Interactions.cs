using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WolvenKit.App.Helpers;
using WolvenKit.App.Interaction.Options;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.Scripting;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.App.Interaction;

public static class Interactions
{
    #region Wrappers

    public static async Task<WMessageBoxResult> ShowMessageBoxAsync(
        string text,
        string caption,
        WMessageBoxButtons messageBoxButtons = WMessageBoxButtons.OkCancel,
        WMessageBoxImage image = WMessageBoxImage.Question)
    {
        var result = WMessageBoxResult.None;
        DispatcherHelper.RunOnMainThread(() => result = ShowConfirmation((text, caption, image, messageBoxButtons)));
        return await Task.FromResult(result);
    }

    public static WMessageBoxResult ShowMessageBox(
        string text,
        string caption,
        WMessageBoxButtons messageBoxButtons = WMessageBoxButtons.OkCancel,
        WMessageBoxImage image = WMessageBoxImage.Question)
    {
        var result = WMessageBoxResult.None;
        DispatcherHelper.RunOnMainThread(() => result = ShowConfirmation((text, caption, image, messageBoxButtons)));
        return result;
    }

    public static async Task<WMessageBoxResult> ShowSaveDialogueAsync(string fileName)
    {
        var result = WMessageBoxResult.None;
        DispatcherHelper.RunOnMainThread(() => result = ShowSaveUnsavedChangesDialog(fileName));
        return await Task.FromResult(result);
    }

    public static WMessageBoxResult ShowSaveDialogue(string fileName)
    {
        var result = WMessageBoxResult.None;
        DispatcherHelper.RunOnMainThread(() => result = ShowSaveUnsavedChangesDialog(fileName));
        return result;
    }

    public static async Task<string> ShowInputBoxAsync(string title, string originalValue)
    {
        var result = "";
        DispatcherHelper.RunOnMainThread(() => result = AskForTextInput((title, originalValue)));
        return await Task.FromResult(result);
    }

    public static async Task<string> ShowRenameBoxAsync(string originalName)
    {
        var result = "";
        DispatcherHelper.RunOnMainThread(() => result = Rename(originalName));
        return await Task.FromResult(result);
    }

    public static async Task<WMessageBoxResult> ShowPopupAsync(string title, string message)
    {
        var result = WMessageBoxResult.None;
        DispatcherHelper.RunOnMainThread(() =>
            result = ShowMessageBoxAsync(title, message, WMessageBoxButtons.Ok, WMessageBoxImage.Information).Result);
        return await Task.FromResult(result);
    }

    public static WMessageBoxResult ShowPopup(string title, string message) =>
        ShowMessageBoxAsync(title, message, WMessageBoxButtons.Ok, WMessageBoxImage.Information).GetAwaiter().GetResult();

    public static async Task<WMessageBoxResult> ShowPopupWithWeblinkAsync(
        string title,
        string message,
        string hyperlink,
        string buttonText = "Open Wiki",
        WMessageBoxImage image = WMessageBoxImage.Information)
    {
        var result = WMessageBoxResult.None;
        DispatcherHelper.RunOnMainThread(() =>
            result = ShowPopupWithWeblink((title, message, hyperlink, buttonText, image)));
        return await Task.FromResult(result);
    }

    #endregion

    #region Core Dialog Delegates (30 upstream delegates)

    public static Func<
        (string text, string caption, WMessageBoxImage image, WMessageBoxButtons buttons),
        WMessageBoxResult
    > ShowConfirmation { get; set; } = args =>
        args.buttons is WMessageBoxButtons.YesNo or WMessageBoxButtons.YesNoCancel
            ? WMessageBoxResult.Yes
            : WMessageBoxResult.OK;

    public static Func<string, WMessageBoxResult> ShowSaveUnsavedChangesDialog { get; set; } =
        _ => WMessageBoxResult.Cancel;

    public static Func<(string text, string title, string link, string buttonText, WMessageBoxImage image), WMessageBoxResult>
        ShowPopupWithWeblink { get; set; } = _ => WMessageBoxResult.OK;

    public static Func<(string text, string caption), bool> ShowQuestionYesNo { get; set; } =
        args => ShowConfirmation((args.text, args.caption, WMessageBoxImage.Question, WMessageBoxButtons.YesNo))
            is WMessageBoxResult.Yes or WMessageBoxResult.OK;

    public static Func<(string text, string caption), bool?> ShowQuestionYesNoCancel { get; set; } =
        args => ShowConfirmation((args.text, args.caption, WMessageBoxImage.Question, WMessageBoxButtons.YesNoCancel)) switch
        {
            WMessageBoxResult.Yes or WMessageBoxResult.OK => true,
            WMessageBoxResult.No => false,
            _ => null,
        };

    public static Func<(string text, string caption), bool> ShowErrorPopup { get; set; } =
        args => ShowConfirmation((args.text, args.caption, WMessageBoxImage.Error, WMessageBoxButtons.Ok))
            is WMessageBoxResult.OK or WMessageBoxResult.Yes;

    public static Func<IEnumerable<string>, bool> DeleteFiles { get; set; } = _ => false;

    public static Func<string, string> Rename { get; set; } = _ => "";

    public static Func<(string currentPath, bool showCheckbox), Tuple<string, bool>> RenameAndRefactor { get; set; } =
        _ => Tuple.Create("", false);

    public static Func<(string title, List<string> files, Cp77Project currentProject), (List<string>, string? moveToPath)>
        ShowDeleteOrMoveFilesList { get; set; } = _ => ([], null);

    public static Func<(List<string> componentNames, bool isDeleting), DeleteOrDuplicateComponentDialogViewModel?>
        ShowDeleteOrDuplicateComponentDialogue { get; set; } = _ => null;

    public static Func<ShowDictAsCopyableListDialogOptions, bool> ShowDictionaryAsCopyableList { get; set; } =
        _ => false;

    public static Func<(string dialogueTitle, string defaultValue), string> AskForTextInput { get; set; } =
        _ => "";

    public static Func<SceneInputDialogOptions, (string? primaryInput, bool enableSecondary, string? secondaryInput, string? dropdownValue)>
        AskForSceneInput { get; set; } = _ => (null, false, null, null);

    public static Func<DialogueImportDialogOptions, DialogueImportDialogViewModel?> ShowDialogueImport { get; set; } =
        _ => null;

    public static Func<(string, Cp77Project), string> AskForFolderPathInput { get; set; } =
        _ => "";

    public static Func<(List<string> options, string? title, string? text, string? helpLink, bool? showInputBar, string? buttonText), string>
        AskForDropdownOption { get; set; } = _ => "";

    public static Func<bool> ShowFirstTimeSetup { get; set; } = () => false;

    public static Func<bool> ShowLaunchProfilesView { get; set; } = () => false;

    public static Func<Cp77Project, ArchiveXlClothingItem?> ShowArchiveXlFilesView { get; set; } =
        _ => null;

    public static Func<bool> ShowMaterialRepositoryView { get; set; } = () => false;

    public static Func<(IEnumerable<IDisplayable>? availableItems, IEnumerable<IDisplayable>? selectedItems), IEnumerable<IDisplayable>>
        ShowCollectionView { get; set; } = args => args.selectedItems ?? [];

    public static Func<string?, string?> ShowSelectSaveView { get; set; } = _ => null;

    public static Func<(Cp77Project activeProject, ISettingsManager settingsManager), CreatePhotoModeAppViewModel?>
        ShowPhotoModeDialogue { get; set; } = _ => null;

    public static Func<(List<string> options, string filterDefaultValue), CopyMeshAppearancesDialogViewModel?>
        ShowCopyMeshAppearancesDialogue { get; set; } = _ => null;

    public static Func<ScriptSettingsDictionary, bool> ShowScriptSettingsView { get; set; } =
        _ => false;

    public static Func<Cp77Project, AddInkatlasDialogViewModel> ShowGenerateInkatlasDialogue { get; set; } =
        project => new AddInkatlasDialogViewModel(project);

    public static Func<Cp77Project, AddPropFileDialogViewModel> ShowGeneratePropFileModel { get; set; } =
        project => new AddPropFileDialogViewModel(project);

    public static Func<ChecklistDialogOptions, ShowChecklistDialogViewModel?> ShowChecklistDialogue { get; set; } =
        _ => null;

    public static Func<Cp77Project, AddQuestDialogViewModel> ShowGenerateQuestDialogue { get; set; } =
        project => new AddQuestDialogViewModel(project);

    public static Func<Cp77Project, LocalizationStringViewModel> ShowGenerateTranslationEntry { get; set; } =
        _ => new LocalizationStringViewModel();

    public static Func<Cp77Project, AddItemsToStoreDialogViewModel> AddItemsToStore { get; set; } =
        project => new AddItemsToStoreDialogViewModel(project, false, "", "");

    public static Func<PlayerHeadDialogViewModel> ShowNewPlayerHeadView { get; set; } =
        () => new PlayerHeadDialogViewModel();

    public static Func<Cp77Project, AddRadioExtFilesDialogViewModel?> CreateOrEditRadioDialog { get; set; } =
        _ => null;

    #endregion

    #region Cross-Platform Desktop Hooks (Clipboard & File Pickers)

    public static Action<string> SetClipboardText { get; set; } = _ => { };

    public static Func<string?> GetClipboardText { get; set; } = () => null;

    public static Func<(string title, string filter, string? defaultFileName, string? initialDirectory), string?>
        ShowSaveFileDialog { get; set; } = _ => null;

    public static Func<(string title, string filter, bool multiSelect, string? initialDirectory), string[]>
        ShowOpenFileDialog { get; set; } = _ => [];

    public static Func<(string title, string? initialDirectory), string?>
        ShowOpenFolderDialog { get; set; } = _ => null;

    public static Action<string> MoveToTrash { get; set; } = path =>
    {
        if (System.IO.Directory.Exists(path))
        {
            System.IO.Directory.Delete(path, true);
        }
        else if (System.IO.File.Exists(path))
        {
            System.IO.File.Delete(path);
        }
    };

    #endregion
}
