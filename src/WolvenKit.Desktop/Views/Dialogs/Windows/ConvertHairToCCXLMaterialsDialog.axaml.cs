using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class ConvertHairToCCXLMaterialsDialog : Window
{
    public ConvertHairToCCXLMaterialsDialogViewModel ViewModel { get; }

    public ConvertHairToCCXLMaterialsDialog()
    {
        ViewModel = null!;
        InitializeComponent();
    }

    public ConvertHairToCCXLMaterialsDialog(Cp77Project activeProject)
    {
        ViewModel = new ConvertHairToCCXLMaterialsDialogViewModel(activeProject);
        DataContext = ViewModel;
        InitializeComponent();
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e) => Close(true);
}
