using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class CopyMeshAppearancesDialog : Window
{
    private static List<string> s_previousSelection = [];
    private static string s_lastSelectedOption = "";

    public CopyMeshAppearancesDialogViewModel ViewModel { get; }

    public CopyMeshAppearancesDialog()
    {
        ViewModel = null!;
        InitializeComponent();
    }

    public CopyMeshAppearancesDialog(List<string> options, string filterDefaultValue = "")
    {
        ViewModel = new CopyMeshAppearancesDialogViewModel(options, s_previousSelection, s_lastSelectedOption);
        DataContext = ViewModel;
        InitializeComponent();

        MeshChecklist.Options = ViewModel.OptionsDict;
        if (!string.IsNullOrEmpty(filterDefaultValue))
        {
            MeshChecklist.FilterText = filterDefaultValue;
        }

        ViewModel.SelectedOptions = MeshChecklist.SelectedOptions;
        ManualPathBox.Text = ViewModel.SelectedOption ?? string.Empty;
        ViewModel.SetSaveButtonState();

        MeshChecklist.SelectionChanged += (_, selected) =>
        {
            ViewModel.SelectedOptions = selected;
            ViewModel.SetSaveButtonState();
        };
    }

    private void ManualPathBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        ViewModel.SelectedOption = ManualPathBox.Text?.Trim();
        ViewModel.SetSaveButtonState();
    }

    private void ArchiveXlPatchButton_OnClick(object? sender, RoutedEventArgs e)
    {
        ViewModel.UseArchiveXlPatchMesh = true;
        Close(true);
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e)
    {
        s_previousSelection = ViewModel.SelectedOptions;
        s_lastSelectedOption = ViewModel.SelectedOption ?? string.Empty;
        Close(true);
    }
}
