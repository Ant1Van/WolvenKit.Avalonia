using System.IO;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using WolvenKit.App.Interaction;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.Interfaces.Extensions;

namespace WolvenKit.Desktop.Views.Dialogs;

public partial class ExtractEmbeddedFileDialog : UserControl
{
    public ExtractEmbeddedFileDialog()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) =>
        {
            PathTextBox.Focus();
            PathTextBox.SelectAll();
        };
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ExtractEmbeddedFileDialogViewModel vm)
        {
            return;
        }

        vm.UserCanceled = true;
        vm.Close();
    }

    private void OnExtractClick(object? sender, RoutedEventArgs e) => ExecuteExtract();

    private void OnPathKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ExecuteExtract();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            OnCancelClick(sender, e);
        }
    }

    private void ExecuteExtract()
    {
        if (DataContext is not ExtractEmbeddedFileDialogViewModel vm)
        {
            return;
        }

        vm.NewFilePath = vm.NewFilePath.ToArchiveFilePath();

        if (File.Exists(Path.Join(vm.ProjectPath, vm.NewFilePath)))
        {
            var result = Interactions.ShowConfirmation((
                "The file already exists in the project. Do you want to overwrite it?",
                "File Already Exists",
                WMessageBoxImage.Question,
                WMessageBoxButtons.YesNo));
            if (result != WMessageBoxResult.Yes)
            {
                return;
            }
        }

        if (vm.NewFilePath == vm.EmbeddedFilePath)
        {
            vm.NotificationService?.Warning(
                "The archive file path is the same as the embedded file path, this may conflict with a vanilla or mod file.");
        }

        vm.Close();
    }
}
