using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs;

public partial class ProjectWizardView : UserControl
{
    private bool _syncModName = true;
    private bool _autoUpdate;

    public ProjectWizardView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) => ProjectNameTextBox.Focus();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is not ProjectWizardViewModel vm)
        {
            return;
        }

        _syncModName = true;
        _autoUpdate = false;

        vm.ReadDefaultValuesFromSettings();
        if (string.IsNullOrWhiteSpace(vm.Version))
        {
            vm.Version = "1.0.0";
        }

        // Validate default project path silently; wait until user types before flagging empty Name/ModName fields
        vm.ValidateProjectPath();
        vm.OkCommand.NotifyCanExecuteChanged();
    }

    private void ProjectNameTextBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (!_syncModName || DataContext is not ProjectWizardViewModel vm)
        {
            return;
        }

        _autoUpdate = true;
        try
        {
            vm.ModName = ProjectNameTextBox.Text ?? string.Empty;
        }
        finally
        {
            _autoUpdate = false;
        }
    }

    private void ModNameTextBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (!_autoUpdate)
        {
            _syncModName = false;
        }
    }

    private void AuthorTextBox_OnLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ProjectWizardViewModel vm)
        {
            vm.SaveAuthorToSettingsIfNeeded();
        }
    }
}
