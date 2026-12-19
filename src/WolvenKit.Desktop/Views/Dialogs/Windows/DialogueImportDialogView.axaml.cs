using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using WolvenKit.App.Helpers;
using WolvenKit.App.Interaction;
using WolvenKit.App.Interaction.Options;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class DialogueImportDialogView : Window
{
    private readonly ISettingsManager? _settingsManager;

    public DialogueImportDialogViewModel ViewModel { get; }

    public DialogueImportDialogView() : this(new DialogueImportDialogOptions("", [], [], []), null)
    {
    }

    public DialogueImportDialogView(DialogueImportDialogOptions dialogOptions, ISettingsManager? settingsManager)
    {
        _settingsManager = settingsManager;
        ViewModel = new DialogueImportDialogViewModel(dialogOptions);
        DataContext = ViewModel;
        InitializeComponent();

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        UpdateDynamicIndicators();
        LoadClipboardIfItLooksLikeAnExport();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DialogueImportDialogViewModel.IsStatusError)
            or nameof(DialogueImportDialogViewModel.SelectedCount)
            or nameof(DialogueImportDialogViewModel.EntryCount)
            or nameof(DialogueImportDialogViewModel.DuplicateCount))
        {
            UpdateDynamicIndicators();
        }
    }

    private void UpdateDynamicIndicators()
    {
        StatusTextBlock.Foreground = ViewModel.IsStatusError
            ? Brush.Parse("#DF2935")
            : Brush.Parse("#9A9A9A");

        CountsText.Text =
            $"{ViewModel.SelectedCount} of {ViewModel.EntryCount} selected, {ViewModel.DuplicateCount} already in the scene";
    }

    private void LoadClipboardIfItLooksLikeAnExport()
    {
        try
        {
            var text = Interactions.GetClipboardText();
            if (!string.IsNullOrWhiteSpace(text) && DialogueImportHelper.LooksLikePayload(text))
            {
                ViewModel.SetPayload(text, "the clipboard");
            }
        }
        catch
        {
            // Ignore clipboard errors; user can paste or load file manually.
        }
    }

    private void OnLoadFileClick(object? sender, RoutedEventArgs e)
    {
        string? initialDir = null;
        try
        {
            if (_settingsManager is not null)
            {
                var dir = DialogueImportHelper.GetExportDirectory(_settingsManager.GetRED4GameRootDir());
                if (Directory.Exists(dir))
                {
                    initialDir = dir;
                }
            }
        }
        catch
        {
            // Ignore unset game path.
        }

        var files = Interactions.ShowOpenFileDialog((
            "Select a dialogue export",
            "Dialogue export (*.json)|*.json|All files (*.*)|*.*",
            false,
            initialDir));

        if (files.Length > 0 && !string.IsNullOrEmpty(files[0]))
        {
            ViewModel.LoadFile(files[0]);
        }
    }

    private void OnOpenDialogueBrowserRepoClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/Akiway/Dialogue-Browser") { UseShellExecute = true });
        }
        catch
        {
            // Ignore browser launch failures.
        }
    }

    private void OnFinishClick(object? sender, RoutedEventArgs e) => Close(true);
    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
