using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Desktop.Views.Templates;

namespace WolvenKit.Desktop.Views.Shell;

public partial class RibbonView : UserControl
{
    public const string LaunchProfilesString = "Launch Profiles";

    private readonly MenuFlyout _launchProfileFlyout = new()
    {
        Placement = PlacementMode.BottomEdgeAlignedLeft,
    };

    public RibbonView()
    {
        InitializeComponent();
        LaunchProfileDropdownButton.Flyout = _launchProfileFlyout;
        DataContextChanged += (_, _) => RefreshLaunchProfiles();
        _launchProfileFlyout.Opening += (_, _) => RefreshLaunchProfiles();
    }

    public void RefreshLaunchProfiles()
    {
        if (DataContext is not RibbonViewModel vm)
        {
            return;
        }

        var profiles = vm.MainViewModel.SettingsManager.LaunchProfiles?.Keys.ToList() ?? [];
        if (string.IsNullOrEmpty(vm.LaunchProfileText) && profiles.Count > 0)
        {
            vm.LaunchProfileText = profiles[0];
        }

        _launchProfileFlyout.Items.Clear();

        foreach (var profileName in profiles)
        {
            var captured = profileName;
            var item = new MenuItem
            {
                Header = captured,
                Icon = new IconBox
                {
                    IconPack = IconPackType.Material,
                    Kind = "Play",
                    Size = 14,
                    Foreground = SolidColorBrush.Parse("#28DE55"),
                },
            };
            item.Click += (_, _) =>
            {
                vm.LaunchProfileText = captured;
                if (vm.LaunchProfileCommand.CanExecute(null))
                {
                    vm.LaunchProfileCommand.Execute(null);
                }
            };
            _launchProfileFlyout.Items.Add(item);
        }

        if (profiles.Count > 0)
        {
            _launchProfileFlyout.Items.Add(new Separator());
        }

        var optionsItem = new MenuItem
        {
            Header = LaunchProfilesString,
            Command = vm.MainViewModel.LaunchOptionsCommand,
            Icon = new IconBox
            {
                IconPack = IconPackType.Codicons,
                Kind = "SettingsGear",
                Size = 14,
                Foreground = Brushes.White,
            },
        };
        _launchProfileFlyout.Items.Add(optionsItem);
    }
}
