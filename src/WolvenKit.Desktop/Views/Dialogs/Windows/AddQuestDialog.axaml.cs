using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class AddQuestDialog : Window
{
    public AddQuestDialogViewModel ViewModel { get; }

    public AddQuestDialog()
    {
        ViewModel = null!;
        InitializeComponent();
    }

    public AddQuestDialog(Cp77Project project)
    {
        ViewModel = new AddQuestDialogViewModel(project);
        DataContext = ViewModel;
        InitializeComponent();
        Opened += (_, _) =>
        {
            ModNameBox.Focus();
            ModNameBox.SelectAll();
        };
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e) => Close(true);
}
