using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class SelectFacialAnimationPathDialog : Window
{
    public SelectAnimationPathViewModel ViewModel { get; }

    public SelectFacialAnimationPathDialog()
    {
        ViewModel = null!;
        InitializeComponent();
    }

    public SelectFacialAnimationPathDialog(List<string> facialSetupPaths)
    {
        ViewModel = new SelectAnimationPathViewModel(facialSetupPaths);
        DataContext = ViewModel;
        InitializeComponent();

        var entryKeys = new List<string> { "(Keep existing)" };
        entryKeys.AddRange(ViewModel.AnimEntryOptions.Keys);
        AnimEntriesComboBox.ItemsSource = entryKeys;
        AnimEntriesComboBox.SelectedIndex = 0;

        FacialAnimDropdown.SelectedOptionChanged += (_, selected) =>
        {
            if (AnimEntriesComboBox.SelectedItem is string key && key == "Photomode")
            {
                ApplySelectedEntries(key);
            }
        };
    }

    private void AnimEntriesComboBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (AnimEntriesComboBox.SelectedItem is string key)
        {
            ApplySelectedEntries(key);
        }
    }

    private void ApplySelectedEntries(string key)
    {
        if (key == "(Keep existing)")
        {
            ViewModel.SelectedAnimEntries = null;
            EntriesSummaryText.Text = "Existing facial animation entries will not be replaced.";
            return;
        }

        if (key == "Photomode" && ViewModel.SelectedFacialAnim == SelectAnimationPathViewModel.FacialAnimPathMale)
        {
            ViewModel.SelectedAnimEntries = SelectAnimationPathViewModel.PhotomodeAnimEntriesMaleDefault.ToList();
        }
        else if (ViewModel.AnimEntryOptions.TryGetValue(key, out var list))
        {
            ViewModel.SelectedAnimEntries = list.ToList();
        }

        var count = ViewModel.SelectedAnimEntries?.Count ?? 0;
        EntriesSummaryText.Text = $"{count} animation entries selected ({key}).";
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e) => Close(true);
}
