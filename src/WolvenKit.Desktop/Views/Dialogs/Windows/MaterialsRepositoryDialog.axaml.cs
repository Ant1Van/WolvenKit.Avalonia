using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.Interaction;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class MaterialsRepositoryDialog : Window
{
    private readonly ISettingsManager? _settingsManager;

    public MaterialsRepositoryViewModel? ViewModel { get; }

    public MaterialsRepositoryDialog()
    {
        InitializeComponent();
    }

    public MaterialsRepositoryDialog(MaterialsRepositoryViewModel viewModel, ISettingsManager settingsManager) : this()
    {
        ViewModel = viewModel;
        _settingsManager = settingsManager;
        DataContext = viewModel;
    }

    private void OnBrowseDepotPathClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        var selected = Interactions.ShowOpenFolderDialog(("Select Material Depot Folder", ViewModel.MaterialsDepotPath));
        if (string.IsNullOrWhiteSpace(selected))
        {
            return;
        }

        ViewModel.MaterialsDepotPath = selected;
        if (_settingsManager is not null)
        {
            _settingsManager.MaterialRepositoryPath = selected;
            _settingsManager.Save();
        }
    }
}
