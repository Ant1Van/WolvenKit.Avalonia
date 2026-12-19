using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class FolderPathInputDialogView : Window
{
    public FolderPathInputDialogViewModel? ViewModel { get; }

    public FolderPathInputDialogView()
    {
        InitializeComponent();
        Opened += (_, _) => PathTextBox.Focus();
    }

    public FolderPathInputDialogView(Cp77Project activeProject, string dialogTitle = "Enter folder path") : this()
    {
        ViewModel = new FolderPathInputDialogViewModel(activeProject, string.IsNullOrWhiteSpace(dialogTitle) ? "Enter folder path" : dialogTitle);
        DataContext = ViewModel;
    }

    private void OnPathTextChanged(object? sender, TextChangedEventArgs e) => ViewModel?.RefreshValiditiy();

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(false);
        }
        else if (e.Key == Key.Enter && ViewModel?.IsValid == true)
        {
            e.Handled = true;
            Close(true);
        }
    }

    private void OnFinishClick(object? sender, RoutedEventArgs e) => Close(true);
    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
