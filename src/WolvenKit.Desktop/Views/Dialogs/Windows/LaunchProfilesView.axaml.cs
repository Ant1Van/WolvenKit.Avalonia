using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.Interaction;
using WolvenKit.App.Models;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class LaunchProfilesView : Window
{
    private readonly Dictionary<string, Func<string?, Task<string?>>> _fieldPickers;

    public LaunchProfilesViewModel? ViewModel { get; }

    public LaunchProfilesView()
    {
        InitializeComponent();
        _fieldPickers = BuildFieldPickers();
    }

    public LaunchProfilesView(LaunchProfilesViewModel viewModel) : this()
    {
        ViewModel = viewModel;
        DataContext = viewModel;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        RefreshPropertyGrid();
    }

    private Dictionary<string, Func<string?, Task<string?>>> BuildFieldPickers() =>
        new()
        {
            [nameof(LaunchProfile.LoadSaveName)] = currentSave =>
            {
                var picked = Interactions.ShowSelectSaveView(currentSave);
                if (picked is not null && ViewModel is not null)
                {
                    ViewModel.SetLaunchProfileSaveName(picked);
                }

                return Task.FromResult(picked);
            },
        };

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LaunchProfilesViewModel.SelectedLaunchProfile))
        {
            RefreshPropertyGrid();
            ViewModel?.PositionUpCommand.NotifyCanExecuteChanged();
            ViewModel?.PositionDownCommand.NotifyCanExecuteChanged();
        }
    }

    private void RefreshPropertyGrid()
    {
        ProfilePropertyGrid.SetObject(
            ViewModel?.SelectedLaunchProfile?.Profile,
            customFieldPickers: _fieldPickers);
    }

    private void OnFinishClick(object? sender, RoutedEventArgs e) => Close(true);
    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
