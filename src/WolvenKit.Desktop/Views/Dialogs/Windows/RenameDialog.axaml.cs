using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.Interfaces.Extensions;
using WolvenKit.RED4.Types;
using Window = Avalonia.Controls.Window;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class RenameDialog : Window
{
    private static bool? s_lastShowRefactorCheckbox;

    private readonly bool _showRefactorCheckbox;
    private readonly bool _refactorDefaultState;
    private bool _refactoringStateChanged;
    private bool _initializing = true;

    public RenameDialogViewModel ViewModel { get; }

    public RenameDialog() : this(new RenameDialogViewModel(), showRefactorCheckbox: false, settingsManager: null)
    {
    }

    public RenameDialog(RenameDialogViewModel viewModel, bool showRefactorCheckbox, ISettingsManager? settingsManager)
    {
        ViewModel = viewModel;
        _showRefactorCheckbox = showRefactorCheckbox;

        if (showRefactorCheckbox && s_lastShowRefactorCheckbox is null)
        {
            s_lastShowRefactorCheckbox = settingsManager?.RefactoringCheckboxDefaultValue ?? false;
        }

        _refactorDefaultState = s_lastShowRefactorCheckbox ?? false;
        if (showRefactorCheckbox)
        {
            ViewModel.EnableRefactoring = _refactorDefaultState;
        }

        DataContext = ViewModel;
        InitializeComponent();
        RefactoringPanel.IsVisible = showRefactorCheckbox;
        _initializing = false;

        Opened += (_, _) => SelectFileStem();
    }

    private void SelectFileStem()
    {
        var text = NameTextBox.Text;
        if (string.IsNullOrEmpty(text))
        {
            NameTextBox.Focus();
            return;
        }

        var sepIdx = Math.Max(text.LastIndexOf('\\'), text.LastIndexOf('/'));
        var start = sepIdx < 0 ? 0 : sepIdx + 1;
        var dotIdx = text.IndexOf('.', start);
        var end = dotIdx < 0 || text.EndsWith(ResourcePath.DirectorySeparatorChar) ? text.Length : dotIdx;

        NameTextBox.SelectionStart = start;
        NameTextBox.SelectionEnd = end;
        NameTextBox.Focus();
    }

    private void OnNameTextChanged(object? sender, TextChangedEventArgs e)
    {
        var text = NameTextBox.Text;
        if (string.IsNullOrEmpty(text) || !text.Contains('/'))
        {
            return;
        }

        var caret = NameTextBox.CaretIndex;
        var normalized = text.ToArchiveFilePath();
        if (normalized != text)
        {
            NameTextBox.Text = normalized;
            NameTextBox.CaretIndex = Math.Min(caret, normalized.Length);
        }
    }

    private void OnRefactoringCheckboxChanged(object? sender, RoutedEventArgs e)
    {
        if (!_initializing)
        {
            _refactoringStateChanged = true;
        }
    }

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(false);
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SaveRefactoringPreference();
            Close(true);
            return;
        }

        if (!_refactoringStateChanged && _showRefactorCheckbox &&
            e.Key is Key.LeftShift or Key.RightShift &&
            e.KeyModifiers == KeyModifiers.Shift)
        {
            ViewModel.EnableRefactoring = !_refactorDefaultState;
        }
    }

    private void OnDialogKeyUp(object? sender, KeyEventArgs e)
    {
        if (!_refactoringStateChanged && _showRefactorCheckbox &&
            e.Key is Key.LeftShift or Key.RightShift)
        {
            ViewModel.EnableRefactoring = _refactorDefaultState;
        }
    }

    private void SaveRefactoringPreference()
    {
        if (!_showRefactorCheckbox)
        {
            return;
        }

        s_lastShowRefactorCheckbox = ViewModel.EnableRefactoring == true;
    }

    private void OnFinishClick(object? sender, RoutedEventArgs e)
    {
        SaveRefactoringPreference();
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
