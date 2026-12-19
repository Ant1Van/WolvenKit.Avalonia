using System;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class AddItemsToStoreDialog : Window
{
    private static readonly Regex s_itemCodeRegex = new(@"Items\.\w+", RegexOptions.Compiled);

    private static bool s_remember;
    private static string s_prevYamlPath = "";
    private static string s_prevRedsPath = "";

    public AddItemsToStoreDialogViewModel ViewModel { get; }

    public AddItemsToStoreDialog()
    {
        ViewModel = null!;
        InitializeComponent();
    }

    public AddItemsToStoreDialog(Cp77Project project)
    {
        ViewModel = new AddItemsToStoreDialogViewModel(project, s_remember, s_prevYamlPath, s_prevRedsPath);
        DataContext = ViewModel;
        InitializeComponent();

        YamlDropdown.SelectedOptionChanged += (_, _) => ViewModel.Validate();
        RedsDropdown.SelectedOptionChanged += (_, _) => ViewModel.Validate();

        Opened += (_, _) => ItemCodesBox.Focus();
    }

    private void ItemCodesBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        var text = ItemCodesBox.Text ?? string.Empty;
        var codes = s_itemCodeRegex.Matches(text)
            .Select(m => m.Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        ViewModel.ItemCodes = codes;
        ViewModel.Validate();
        ParsedCountText.Text = $"{codes.Count} item code(s) detected";
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e)
    {
        s_remember = ViewModel.RememberValues;
        if (s_remember)
        {
            s_prevYamlPath = ViewModel.YamlPath;
            s_prevRedsPath = ViewModel.RedsPath;
        }

        Close(true);
    }
}
