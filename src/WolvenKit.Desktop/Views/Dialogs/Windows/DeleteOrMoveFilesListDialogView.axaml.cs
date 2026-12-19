using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.Interaction;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class DeleteOrMoveFilesListDialogView : Window
{
    private readonly Cp77Project? _currentProject;

    public DeleteOrMoveFilesListDialogViewModel ViewModel { get; }

    public DeleteOrMoveFilesListDialogView() : this("Unused Files", [], null)
    {
    }

    public DeleteOrMoveFilesListDialogView(string title, List<string> files, Cp77Project? currentProject)
    {
        _currentProject = currentProject;
        ViewModel = new DeleteOrMoveFilesListDialogViewModel(title, files);
        DataContext = ViewModel;
        InitializeComponent();

        ContentTextBox.Text = string.Join(Environment.NewLine, files);
        UpdateHeader();
    }

    private void OnContentTextChanged(object? sender, TextChangedEventArgs e)
    {
        var lines = (ContentTextBox.Text ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        ViewModel.Files = lines;
        ViewModel.HasFiles = lines.Count > 0;
        UpdateHeader();
    }

    private void UpdateHeader()
    {
        FilesHeaderText.Text = $"The following {ViewModel.Files.Count} files don't seem to be used by anything:";
    }

    private void OnMoveToFolderClick(object? sender, RoutedEventArgs e)
    {
        if (_currentProject is null)
        {
            return;
        }

        var path = Interactions.AskForFolderPathInput(("Enter a folder path", _currentProject));
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        ViewModel.MoveToPath = path;
        Close(true);
    }

    private void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        ViewModel.MoveToPath = null;
        Close(true);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        ViewModel.Files.Clear();
        Close(false);
    }
}
