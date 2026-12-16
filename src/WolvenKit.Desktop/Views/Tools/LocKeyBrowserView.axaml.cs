using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using WolvenKit.App.Interaction;
using WolvenKit.App.ViewModels.Tools;

namespace WolvenKit.Desktop.Views.Tools;

public partial class LocKeyBrowserView : UserControl
{
    public LocKeyBrowserView()
    {
        InitializeComponent();
    }

    private LocKeyBrowserViewModel? ViewModel => DataContext as LocKeyBrowserViewModel;

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ViewModel is not null)
        {
            ViewModel.SearchText = SearchTextBox.Text ?? string.Empty;
        }
    }

    private void OnClearSearchClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.SearchText = string.Empty;
        }
    }

    private void OnCopyPrimaryKeyClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not null && !string.IsNullOrEmpty(ViewModel.SelectedPrimaryKey))
        {
            Interactions.SetClipboardText(ViewModel.SelectedPrimaryKey);
        }
    }

    private void OnCopySecondaryKeyClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not null && !string.IsNullOrEmpty(ViewModel.SelectedSecondaryKey))
        {
            Interactions.SetClipboardText(ViewModel.SelectedSecondaryKey);
        }
    }

    private void OnCopyContentClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not null && !string.IsNullOrEmpty(ViewModel.SelectedContent))
        {
            Interactions.SetClipboardText(ViewModel.SelectedContent);
        }
    }
}
