using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using WolvenKit.App.Interaction.Options;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class SceneInputDialogView : Window
{
    public SceneInputDialogViewModel ViewModel { get; }

    public SceneInputDialogView() : this(new SceneInputDialogOptions("Input", "Value:"))
    {
    }

    public SceneInputDialogView(SceneInputDialogOptions dialogOptions)
    {
        ViewModel = new SceneInputDialogViewModel(dialogOptions);
        DataContext = ViewModel;
        InitializeComponent();

        Opened += (_, _) =>
        {
            PrimaryInputTextBox.Focus();
            PrimaryInputTextBox.SelectAll();
        };
    }

    public string? PrimaryInput => ViewModel.PrimaryInputValue;
    public bool EnableSecondaryInput => ViewModel.EnableSecondaryInput;
    public string? SecondaryInput => ViewModel.SecondaryInputValue;
    public string? DropdownValue => ViewModel.SelectedDropdownValue;

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(false);
        }
    }

    private void OnFinishClick(object? sender, RoutedEventArgs e) => Close(true);
    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
