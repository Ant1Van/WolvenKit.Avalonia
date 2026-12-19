using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App;
using WolvenKit.App.Helpers;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class ShowNewPlayerHeadDialog : Window
{
    public PlayerHeadDialogViewModel ViewModel { get; }

    public ShowNewPlayerHeadDialog()
    {
        ViewModel = new PlayerHeadDialogViewModel();
        DataContext = ViewModel;
        InitializeComponent();
        UpdateCountLabel();
    }

    private void GenderRadio_OnChanged(object? sender, RoutedEventArgs e)
    {
        if (MaleRadio?.IsChecked == true)
        {
            ViewModel.SetBodyGender(PhotomodeBodyGender.Male);
        }
        else if (FemaleRadio?.IsChecked == true)
        {
            ViewModel.SetBodyGender(PhotomodeBodyGender.Female);
        }

        UpdateCountLabel();
    }

    private void UpdateCountLabel()
    {
        if (FileCountText is not null)
        {
            FileCountText.Text = $"{ViewModel.SelectedFiles.Count} base head .mesh and .morphtarget files will be added.";
        }
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e) => Close(true);
}
