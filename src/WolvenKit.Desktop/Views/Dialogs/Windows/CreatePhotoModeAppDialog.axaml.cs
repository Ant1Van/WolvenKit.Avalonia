using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class CreatePhotoModeAppDialog : Window
{
    private static string s_lastApp = "";
    private static string s_lastEnt = "";
    private static string s_lastNpcName = "";
    private static string s_lastFolder = "";
    private static string s_lastYaml = "";
    private static string s_lastXl = "";
    private static string s_lastJson = "";
    private static string s_lastInkatlas = "";
    private static PhotomodeBodyGender s_lastGender = PhotomodeBodyGender.Female;

    public CreatePhotoModeAppViewModel ViewModel { get; }

    public CreatePhotoModeAppDialog()
    {
        ViewModel = null!;
        InitializeComponent();
    }

    public CreatePhotoModeAppDialog(
        Cp77Project activeProject,
        ISettingsManager settingsManager,
        ProjectResourceTools projectResourceTools)
    {
        ViewModel = new CreatePhotoModeAppViewModel(activeProject, settingsManager, projectResourceTools);

        if (!string.IsNullOrEmpty(s_lastApp) && ViewModel.PhotomodeAppOptions.Contains(s_lastApp))
        {
            ViewModel.SelectedApp = s_lastApp;
        }

        if (!string.IsNullOrEmpty(s_lastEnt) && ViewModel.PhotomodeEntOptions.Contains(s_lastEnt))
        {
            ViewModel.SelectedEnt = s_lastEnt;
        }

        if (!string.IsNullOrEmpty(s_lastNpcName))
        {
            ViewModel.NpcName = s_lastNpcName;
        }

        if (!string.IsNullOrEmpty(s_lastFolder))
        {
            ViewModel.PhotomodeRelativeFolder = s_lastFolder;
        }

        if (!string.IsNullOrEmpty(s_lastYaml))
        {
            ViewModel.YamlFileName = s_lastYaml;
        }

        if (!string.IsNullOrEmpty(s_lastXl))
        {
            ViewModel.XlFileName = s_lastXl;
        }

        if (!string.IsNullOrEmpty(s_lastJson))
        {
            ViewModel.JsonFileName = s_lastJson;
        }

        if (!string.IsNullOrEmpty(s_lastInkatlas))
        {
            ViewModel.InkatlasFileName = s_lastInkatlas;
        }

        ViewModel.SelectedBodyGender = s_lastGender;
        ViewModel.AutoSetValues();

        DataContext = ViewModel;
        InitializeComponent();

        Opened += (_, _) => NpcNameBox.Focus();
    }

    private void NpcNameBox_OnLostFocus(object? sender, RoutedEventArgs e)
    {
        ViewModel.IsNpcNameTouched = true;
        ViewModel.PreselectAppAndEntFromNpcName(ViewModel.NpcName);
        ViewModel.AutoSetValues();
    }

    private void PhotomodeFolderBox_OnLostFocus(object? sender, RoutedEventArgs e)
    {
        ViewModel.IsPhotoModeDirectoryTouched = true;
    }

    private void AppFileNameBox_OnLostFocus(object? sender, RoutedEventArgs e)
    {
        ViewModel.IsAppNameTouched = true;
        ViewModel.AppFileName = EnsureExtension(ViewModel.AppFileName, ".app");
    }

    private void EntFileNameBox_OnLostFocus(object? sender, RoutedEventArgs e)
    {
        ViewModel.IsEntNameTouched = true;
        ViewModel.EntFileName = EnsureExtension(ViewModel.EntFileName, ".ent");
    }

    private void JsonFileNameBox_OnLostFocus(object? sender, RoutedEventArgs e)
    {
        ViewModel.IsJsonNameTouched = true;
        ViewModel.JsonFileName = EnsureExtension(ViewModel.JsonFileName, ".json");
    }

    private void InkatlasFileNameBox_OnLostFocus(object? sender, RoutedEventArgs e)
    {
        ViewModel.IsInkatlasNameTouched = true;
        ViewModel.InkatlasFileName = EnsureExtension(ViewModel.InkatlasFileName, ".inkatlas");
    }

    private void YamlFileNameBox_OnLostFocus(object? sender, RoutedEventArgs e)
    {
        ViewModel.IsYamlNameTouched = true;
        ViewModel.YamlFileName = EnsureExtension(ViewModel.YamlFileName, ".yaml");
    }

    private void XlFileNameBox_OnLostFocus(object? sender, RoutedEventArgs e)
    {
        ViewModel.IsXlNameTouched = true;
        if (!string.IsNullOrWhiteSpace(ViewModel.XlFileName)
            && !ViewModel.XlFileName.EndsWith(".xl", StringComparison.OrdinalIgnoreCase))
        {
            ViewModel.XlFileName = ViewModel.XlFileName.Trim() + ".archive.xl";
        }
    }

    private static string EnsureExtension(string value, string extension)
    {
        var trimmed = (value ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        return trimmed.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : trimmed + extension;
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e)
    {
        s_lastApp = ViewModel.SelectedApp;
        s_lastEnt = ViewModel.SelectedEnt;
        s_lastNpcName = ViewModel.NpcName;
        s_lastFolder = ViewModel.PhotomodeRelativeFolder;
        s_lastYaml = ViewModel.YamlFileName;
        s_lastXl = ViewModel.XlFileName;
        s_lastJson = ViewModel.JsonFileName;
        s_lastInkatlas = ViewModel.InkatlasFileName;
        s_lastGender = ViewModel.SelectedBodyGender;

        Close(true);
    }
}
