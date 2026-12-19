using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.Core.Services;

namespace WolvenKit.Desktop.Views.Dialogs;

public partial class CreateTemplateFromChunkDialog : UserControl
{
    public CreateTemplateFromChunkDialog()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => TemplateNameTextBox.Focus();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is CreateTemplateFromChunkDialogViewModel vm)
        {
            vm.Cancel();
        }
    }

    private async void OnCreateClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is CreateTemplateFromChunkDialogViewModel vm)
        {
            await vm.Create();
        }
    }

    private void OnTemplateNameTextChanged(object? sender, TextChangedEventArgs e)
    {
        var text = TemplateNameTextBox.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            TemplateNameErrorTextBlock.Text = "Template name cannot be empty";
            TemplateNameErrorTextBlock.IsVisible = true;
            return;
        }

        if (!FilepathValidationTools.IsOsFileNameValid(text.TrimEnd()))
        {
            TemplateNameErrorTextBlock.Text = "Template name must be a valid operating system file name";
            TemplateNameErrorTextBlock.IsVisible = true;
            return;
        }

        TemplateNameErrorTextBlock.IsVisible = false;
    }
}
