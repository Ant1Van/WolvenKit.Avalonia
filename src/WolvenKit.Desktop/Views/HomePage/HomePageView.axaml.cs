using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Splat;
using WolvenKit.App.ViewModels.HomePage;
using WolvenKit.App.ViewModels.HomePage.Pages;

namespace WolvenKit.Desktop.Views.HomePage;

public partial class HomePageView : UserControl
{
    public HomePageView()
    {
        InitializeComponent();
        AttachedToVisualTree += OnAttachedToVisualTree;
    }

    private void OnAttachedToVisualTree(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (DataContext is not HomePageViewModel)
        {
            DataContext = Locator.Current.GetService<HomePageViewModel>();
        }

        // Child pages inherit HomePageViewModel by default; assign each page its own ViewModel.
        if (WlcmPage.DataContext is not WelcomePageViewModel)
        {
            WlcmPage.DataContext = Locator.Current.GetService<WelcomePageViewModel>();
        }

        if (PluginsPage.DataContext is not PluginsToolViewModel)
        {
            PluginsPage.DataContext = Locator.Current.GetService<PluginsToolViewModel>();
        }

        if (SettingsPage.DataContext is not SettingsPageViewModel)
        {
            SettingsPage.DataContext = Locator.Current.GetService<SettingsPageViewModel>();
        }
    }

    private void OnContinueToEditorClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is HomePageViewModel vm && vm.CloseHomePageCommand.CanExecute(null))
        {
            vm.CloseHomePageCommand.Execute(null);
        }
    }

    private void OnCheckForUpdatesClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is HomePageViewModel vm && vm.CheckForUpdatesCommand.CanExecute(null))
        {
            vm.CheckForUpdatesCommand.Execute(null);
        }
    }
}
