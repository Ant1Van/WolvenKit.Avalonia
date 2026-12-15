using System;
using WolvenKit.App.Interaction.Options;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.App.Interaction;

public static class Interactions
{
    public static Func<SceneInputDialogOptions, (string? primaryInput, bool enableSecondary, string? secondaryInput, string? dropdownValue)> AskForSceneInput { get; set; } =
        _ => (null, false, null, null);

    public static Func<DialogueImportDialogOptions, DialogueImportDialogViewModel?> ShowDialogueImport { get; set; } =
        _ => null;
}
