using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class SearchAndReplaceDialogView : Window
{
    private static string s_lastSearch = "";
    private static string s_lastReplace = "";
    private static bool s_lastWholeWord;
    private static bool s_lastRegex;

    public static bool IsInstanceOpen { get; private set; }

    public SearchAndReplaceDialogViewModel ViewModel { get; }

    public SearchAndReplaceDialogView() : this(new SearchAndReplaceDialogViewModel())
    {
    }

    public SearchAndReplaceDialogView(SearchAndReplaceDialogViewModel viewModel)
    {
        ViewModel = viewModel;
        LoadLastSelection();
        DataContext = ViewModel;
        InitializeComponent();

        IsInstanceOpen = true;
        Opened += (_, _) =>
        {
            if (!string.IsNullOrEmpty(ViewModel.ReplaceText))
            {
                ReplaceTextBox.Focus();
                ReplaceTextBox.SelectAll();
            }
            else
            {
                SearchTextBox.Focus();
                SearchTextBox.SelectAll();
            }
        };
    }

    private void LoadLastSelection()
    {
        ViewModel.IsRegex = s_lastRegex;
        ViewModel.IsWholeWord = s_lastWholeWord;

        if (!string.IsNullOrEmpty(s_lastSearch))
        {
            ViewModel.SearchText = s_lastSearch;
            ViewModel.RememberValues = true;
        }

        if (!string.IsNullOrEmpty(s_lastReplace))
        {
            ViewModel.ReplaceText = s_lastReplace;
            ViewModel.RememberValues = true;
        }
    }

    private void SaveLastSelection()
    {
        if (!ViewModel.RememberValues)
        {
            s_lastRegex = false;
            s_lastWholeWord = false;
            s_lastSearch = "";
            s_lastReplace = "";
            return;
        }

        s_lastRegex = ViewModel.IsRegex;
        s_lastWholeWord = ViewModel.IsWholeWord;
        s_lastSearch = ViewModel.SearchText ?? "";
        s_lastReplace = ViewModel.ReplaceText ?? "";
    }

    private void OnSwapFieldsClick(object? sender, RoutedEventArgs e) => ViewModel.SwapFields();

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SaveLastSelection();
            Close(true);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(false);
        }
    }

    private void OnFinishClick(object? sender, RoutedEventArgs e)
    {
        SaveLastSelection();
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    protected override void OnClosed(EventArgs e)
    {
        IsInstanceOpen = false;
        base.OnClosed(e);
    }
}
