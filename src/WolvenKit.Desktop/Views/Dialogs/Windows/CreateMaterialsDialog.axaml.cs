using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class CreateMaterialsDialog : Window
{
    private static bool s_remember;
    private static string? s_lastBaseMaterial = "";
    private static bool s_lastIsLocal = true;
    private static bool s_lastResolveSubstitutions;

    public CreateMaterialsDialogViewModel ViewModel { get; }

    public CreateMaterialsDialog()
    {
        ViewModel = new CreateMaterialsDialogViewModel();
        if (s_remember)
        {
            ViewModel.RememberValues = true;
            ViewModel.BaseMaterial = s_lastBaseMaterial;
            ViewModel.IsLocalMaterial = s_lastIsLocal;
            ViewModel.ResolveSubstitutions = s_lastResolveSubstitutions;
        }

        DataContext = ViewModel;
        InitializeComponent();
        Opened += (_, _) => BaseMaterialBox.Focus();
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e)
    {
        s_remember = ViewModel.RememberValues;
        if (s_remember)
        {
            s_lastBaseMaterial = ViewModel.BaseMaterial;
            s_lastIsLocal = ViewModel.IsLocalMaterial;
            s_lastResolveSubstitutions = ViewModel.ResolveSubstitutions;
        }

        Close(true);
    }
}
