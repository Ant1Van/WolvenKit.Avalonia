using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class DeleteOrDuplicateComponentDialog : Window
{
    private static bool s_remember;
    private static string? s_lastComponentName;
    private static string? s_lastNewComponentName;

    public DeleteOrDuplicateComponentDialogViewModel ViewModel { get; }

    public DeleteOrDuplicateComponentDialog()
    {
        ViewModel = null!;
        InitializeComponent();
    }

    public DeleteOrDuplicateComponentDialog(List<string> componentNames, bool isDeleting)
    {
        ViewModel = new DeleteOrDuplicateComponentDialogViewModel(componentNames, isDeleting);
        if (s_remember)
        {
            ViewModel.RememberValues = true;
            if (!string.IsNullOrEmpty(s_lastComponentName) && ViewModel.ComponentNames.ContainsKey(s_lastComponentName))
            {
                ViewModel.ComponentName = s_lastComponentName;
            }

            if (!isDeleting && !string.IsNullOrEmpty(s_lastNewComponentName))
            {
                ViewModel.NewComponentName = s_lastNewComponentName;
            }
        }

        DataContext = ViewModel;
        InitializeComponent();

        if (isDeleting)
        {
            Title = "Delete Component by Name";
            HeaderTitle.Text = "Delete Component Across Appearances";
            HeaderSubtitle.Text = "Select the component name to remove from all selected appearances (or the entire .app).";
            NewNameRow.IsVisible = false;
            FinishButton.Content = "Delete";
        }
        else
        {
            Title = "Create New Component from Existing";
            HeaderTitle.Text = "Duplicate Component Across Appearances";
            HeaderSubtitle.Text = "Select an existing component to duplicate and assign a new name.";
            NewNameRow.IsVisible = true;
            FinishButton.Content = "Duplicate";
        }
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.IsDeleting && string.IsNullOrEmpty(ViewModel.NewComponentName))
        {
            ViewModel.NewComponentName = ViewModel.ComponentName;
        }

        s_remember = ViewModel.RememberValues;
        if (s_remember)
        {
            s_lastComponentName = ViewModel.ComponentName;
            s_lastNewComponentName = ViewModel.NewComponentName;
        }

        Close(true);
    }
}
