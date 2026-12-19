using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class LocalizationStringPopup : Window
{
    public LocalizationStringViewModel ViewModel { get; }

    public LocalizationStringPopup()
    {
        ViewModel = new LocalizationStringViewModel();
        DataContext = ViewModel;
        InitializeComponent();
        Opened += (_, _) => SecondaryKeyBox.Focus();
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsValid)
        {
            return;
        }

        Close(true);
    }
}
