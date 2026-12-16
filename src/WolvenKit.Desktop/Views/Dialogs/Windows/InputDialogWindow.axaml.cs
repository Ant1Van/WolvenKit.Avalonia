using System;
using Avalonia.Controls;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class InputDialogWindow : Window
{
    public InputDialogWindow()
    {
        InitializeComponent();
    }

    public InputDialogWindow(string title, string prompt, string defaultValue = "", bool showRefactorCheckbox = false)
        : this()
    {
        Title = string.IsNullOrWhiteSpace(title) ? "Input" : title;
        PART_Prompt.Text = string.IsNullOrWhiteSpace(prompt) ? Title : prompt;
        PART_TextBox.Text = defaultValue ?? string.Empty;
        PART_RefactorCheckBox.IsVisible = showRefactorCheckbox;

        Opened += (_, _) =>
        {
            PART_TextBox.Focus();
            PART_TextBox.SelectAll();
        };

        PART_OkButton.Click += (_, _) =>
            Close(Tuple.Create(PART_TextBox.Text ?? string.Empty, PART_RefactorCheckBox.IsChecked == true));

        PART_CancelButton.Click += (_, _) =>
            Close(Tuple.Create(string.Empty, false));
    }
}
