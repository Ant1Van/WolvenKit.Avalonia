using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class AddArchiveXlFilesDialog : Window
{
    public AddArchiveXlFilesDialogViewModel ViewModel { get; }

    public AddArchiveXlFilesDialog()
    {
        ViewModel = null!;
        InitializeComponent();
    }

    public AddArchiveXlFilesDialog(Cp77Project currentProject)
    {
        ViewModel = new AddArchiveXlFilesDialogViewModel(currentProject);
        DataContext = ViewModel;
        InitializeComponent();

        HidingTagsChecklist.Options = (ViewModel.HidingTagsSource ?? [])
            .ToDictionary(tag => tag.ToString(), _ => false);
        HidingTagsChecklist.SelectionChanged += (_, selected) =>
        {
            ViewModel.HidingTags = selected
                .Select(name => Enum.TryParse<ArchiveXlHidingTags>(name, out var tag) ? (ArchiveXlHidingTags?)tag : null)
                .Where(t => t.HasValue)
                .Select(t => t!.Value)
                .ToList();
        };

        ExistingMeshesChecklist.Options = (ViewModel.ExistingFilesSource ?? [])
            .ToDictionary(path => path, _ => false);
        ExistingMeshesChecklist.SelectionChanged += (_, selected) =>
        {
            ViewModel.ExistingFiles = selected;
            ViewModel.SelectedMeshes = selected;
        };

        Opened += (_, _) => ItemNameBox.Focus();
    }

    private void SlotComboBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SlotComboBox.SelectedItem is EquipmentItemSlot slot)
        {
            ViewModel.SetItemSlot(slot);
        }
    }

    private void VariantsBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        ViewModel.Variants = ParseCsv(VariantsBox.Text);
    }

    private void SecondaryVariantsBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        ViewModel.SecondaryVariants = ParseCsv(SecondaryVariantsBox.Text);
    }

    private void TogglesBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        ViewModel.Toggles = ParseCsv(TogglesBox.Text);
    }

    private static List<string> ParseCsv(string? input) =>
        string.IsNullOrWhiteSpace(input)
            ? []
            : input
                .Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.IsFormValid != true)
        {
            return;
        }

        Close(true);
    }
}
