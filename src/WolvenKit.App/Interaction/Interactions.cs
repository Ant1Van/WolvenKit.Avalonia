using System;
using System.Threading.Tasks;
using WolvenKit.App.Interaction.Options;
using WolvenKit.App.Scripting;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.App.Interaction;

public static class Interactions
{
    public static Func<SceneInputDialogOptions, (string? primaryInput, bool enableSecondary, string? secondaryInput, string? dropdownValue)> AskForSceneInput { get; set; } =
        _ => (null, false, null, null);

    public static Func<DialogueImportDialogOptions, DialogueImportDialogViewModel?> ShowDialogueImport { get; set; } =
        _ => null;

    public static Func<(string text, string caption, WMessageBoxImage image, WMessageBoxButtons buttons), WMessageBoxResult> ShowConfirmation { get; set; } =
        _ => WMessageBoxResult.OK;

    public static Func<(string text, string caption), bool> ShowQuestionYesNo { get; set; } =
        args => ShowConfirmation((args.text, args.caption, WMessageBoxImage.Question, WMessageBoxButtons.YesNo)) is WMessageBoxResult.Yes or WMessageBoxResult.OK;

    public static Func<(string text, string caption), bool?> ShowQuestionYesNoCancel { get; set; } =
        args => ShowConfirmation((args.text, args.caption, WMessageBoxImage.Question, WMessageBoxButtons.YesNoCancel)) switch
        {
            WMessageBoxResult.Yes or WMessageBoxResult.OK => true,
            WMessageBoxResult.No => false,
            _ => null,
        };

    public static Func<string, string, WMessageBoxButtons, WMessageBoxImage, Task<WMessageBoxResult>> ShowMessageBoxHandler { get; set; } =
        (_, _, buttons, _) => Task.FromResult(buttons is WMessageBoxButtons.YesNo or WMessageBoxButtons.YesNoCancel ? WMessageBoxResult.Yes : WMessageBoxResult.OK);

    public static Task<WMessageBoxResult> ShowMessageBoxAsync(
        string text,
        string caption,
        WMessageBoxButtons buttons = WMessageBoxButtons.Ok,
        WMessageBoxImage image = WMessageBoxImage.None) =>
        ShowMessageBoxHandler(text, caption, buttons, image);

    public static Func<ScriptSettingsDictionary, bool> ShowScriptSettingsView { get; set; } =
        _ => false;
}
