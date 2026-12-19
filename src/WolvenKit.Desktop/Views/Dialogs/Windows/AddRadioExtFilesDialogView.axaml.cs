using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.Helpers;
using WolvenKit.App.Interaction;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class AddRadioExtFilesDialogView : Window
{
    public AddRadioExtFilesDialogViewModel ViewModel { get; }

    public AddRadioExtFilesDialogView()
    {
        ViewModel = null!;
        InitializeComponent();
    }

    public AddRadioExtFilesDialogView(Cp77Project project, TemplateFileTools templateFileTools)
    {
        ViewModel = AddRadioExtFilesDialogViewModel.GetInstance(project, templateFileTools);
        DataContext = ViewModel;
        InitializeComponent();

        SyncStreamVisibility();
        Opened += (_, _) => StationNameBox.Focus();
    }

    private void SyncStreamVisibility()
    {
        StreamUrlBox.IsVisible = ViewModel.UseStream;
        SongsPanel.IsVisible = !ViewModel.UseStream;
    }

    private void UseStreamCheckBox_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        SyncStreamVisibility();
    }

    private void BrowseIcon_OnClick(object? sender, RoutedEventArgs e)
    {
        var files = Interactions.ShowOpenFileDialog((
            "Select Station Icon",
            "PNG Images (*.png)|*.png|All Files (*.*)|*.*",
            false,
            null));
        if (files.Length > 0 && !string.IsNullOrWhiteSpace(files[0]))
        {
            ViewModel.IconFilePath = files[0];
        }
    }

    private void AddSongs_OnClick(object? sender, RoutedEventArgs e)
    {
        var files = Interactions.ShowOpenFileDialog((
            "Select Audio Files",
            "Audio Files|*.mp3;*.wav;*.ogg;*.flac;*.mp2|All Files|*.*",
            true,
            null));

        foreach (var file in files)
        {
            if (!string.IsNullOrWhiteSpace(file))
            {
                ViewModel.AddSong(new RadioSongItem(file, ViewModel.SongItems.Count));
            }
        }

        ViewModel.MusicFiles = ViewModel.SongItems.Select(s => s.FilePath).ToList();
    }

    private void MoveUp_OnClick(object? sender, RoutedEventArgs e)
    {
        if (SongsListBox.SelectedItem is not RadioSongItem item)
        {
            return;
        }

        var idx = ViewModel.SongItems.IndexOf(item);
        if (idx > 0)
        {
            ViewModel.MoveSongOrder(item, idx - 1);
            SongsListBox.SelectedItem = item;
            ViewModel.MusicFiles = ViewModel.SongItems.Select(s => s.FilePath).ToList();
        }
    }

    private void MoveDown_OnClick(object? sender, RoutedEventArgs e)
    {
        if (SongsListBox.SelectedItem is not RadioSongItem item)
        {
            return;
        }

        var idx = ViewModel.SongItems.IndexOf(item);
        if (idx >= 0 && idx < ViewModel.SongItems.Count - 1)
        {
            ViewModel.MoveSongOrder(item, idx + 1);
            SongsListBox.SelectedItem = item;
            ViewModel.MusicFiles = ViewModel.SongItems.Select(s => s.FilePath).ToList();
        }
    }

    private void RemoveSong_OnClick(object? sender, RoutedEventArgs e)
    {
        if (SongsListBox.SelectedItem is not RadioSongItem item)
        {
            return;
        }

        ViewModel.RemoveSong(item);
        ViewModel.MusicFiles = ViewModel.SongItems.Select(s => s.FilePath).ToList();
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e)
    {
        ViewModel.MusicFiles = ViewModel.SongItems.Select(s => s.FilePath).ToList();
        Close(true);
    }
}
