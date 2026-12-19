using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class AddPropFileDialog : Window
{
    private static bool s_remember;
    private static string s_lastParentFolder = "";
    private static string s_lastPropName = "";
    private static string s_lastAppearances = "";

    public AddPropFileDialogViewModel ViewModel { get; }

    public AddPropFileDialog()
    {
        ViewModel = null!;
        InitializeComponent();
    }

    public AddPropFileDialog(Cp77Project project)
    {
        ViewModel = new AddPropFileDialogViewModel(project);
        if (s_remember)
        {
            ViewModel.RememberSelection = true;
            ViewModel.ParentFolder = s_lastParentFolder;
            ViewModel.PropName = s_lastPropName;
        }

        DataContext = ViewModel;
        InitializeComponent();

        if (s_remember && !string.IsNullOrEmpty(s_lastAppearances))
        {
            AppearancesBox.Text = s_lastAppearances;
        }

        Opened += (_, _) => PropNameBox.Focus();
    }

    private void AppearancesBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        ViewModel.Appearances = string.IsNullOrWhiteSpace(AppearancesBox.Text)
            ? []
            : AppearancesBox.Text
                .Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
    }

    private void MoveMeshesCheckBox_OnClick(object? sender, RoutedEventArgs e)
    {
        ViewModel.HasMoveMeshBeenTouched = true;
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e)
    {
        s_remember = ViewModel.RememberSelection;
        if (s_remember)
        {
            s_lastParentFolder = ViewModel.ParentFolder;
            s_lastPropName = ViewModel.PropName;
            s_lastAppearances = AppearancesBox.Text ?? string.Empty;
        }

        Close(true);
    }
}
