using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.Interaction;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class AddInkatlasDialog : Window
{
    private static bool s_remember;
    private static string s_lastSourceDir = "";
    private static string s_lastRelativePath = "";
    private static string s_lastFileName = "";
    private static string s_lastWidth = "0";
    private static string s_lastHeight = "0";

    public AddInkatlasDialogViewModel ViewModel { get; }

    public AddInkatlasDialog()
    {
        ViewModel = null!;
        InitializeComponent();
    }

    public AddInkatlasDialog(Cp77Project project)
    {
        ViewModel = new AddInkatlasDialogViewModel(project);
        if (s_remember)
        {
            ViewModel.RememberValues = true;
            if (!string.IsNullOrEmpty(s_lastSourceDir))
            {
                ViewModel.PngSourceDir = s_lastSourceDir;
            }

            if (!string.IsNullOrEmpty(s_lastRelativePath))
            {
                ViewModel.RelativePath = s_lastRelativePath;
            }

            if (!string.IsNullOrEmpty(s_lastFileName))
            {
                ViewModel.InkatlasFileName = s_lastFileName;
            }

            ViewModel.TileWidth = s_lastWidth;
            ViewModel.TileHeight = s_lastHeight;
        }

        DataContext = ViewModel;
        InitializeComponent();

        SizePresetComboBox.ItemsSource = ViewModel.IconFileSizes.Keys.ToList();
        Opened += (_, _) => PngSourceDirBox.Focus();
    }

    private void BrowsePngFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        var picked = Interactions.ShowOpenFolderDialog(("Select PNG Source Folder", ViewModel.PngSourceDir));
        if (!string.IsNullOrWhiteSpace(picked))
        {
            ViewModel.PngSourceDir = picked;
        }
    }

    private void SizePresetComboBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SizePresetComboBox.SelectedItem is string key
            && ViewModel.IconFileSizes.TryGetValue(key, out var dims))
        {
            ViewModel.TileWidth = dims.Item1.ToString();
            ViewModel.TileHeight = dims.Item2.ToString();
        }
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e)
    {
        s_remember = ViewModel.RememberValues;
        if (s_remember)
        {
            s_lastSourceDir = ViewModel.PngSourceDir;
            s_lastRelativePath = ViewModel.RelativePath;
            s_lastFileName = ViewModel.InkatlasFileName;
            s_lastWidth = ViewModel.TileWidth;
            s_lastHeight = ViewModel.TileHeight;
        }

        Close(true);
    }
}
