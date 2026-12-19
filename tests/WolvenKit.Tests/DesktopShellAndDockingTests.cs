using System.Globalization;
using Avalonia.Media;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.ViewModels.Exporters;
using WolvenKit.App.ViewModels.HomePage;
using WolvenKit.App.ViewModels.HomePage.Pages;
using WolvenKit.App.ViewModels.Importers;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Desktop;
using WolvenKit.Desktop.Docking;
using WolvenKit.Desktop.Views.HomePage.Pages;
using WolvenKit.Desktop.Views.Templates;
using Xunit;

namespace WolvenKit.Tests;

[Collection("GenericHost")]
public sealed class DesktopShellAndDockingTests
{
    [Fact]
    public void WolvenDockFactory_CreatesAll8DefaultPanes_AndSyncsVisibilityTwoWay()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var sp = host.Services;
        var appVm = sp.GetRequiredService<AppViewModel>();
        var menuBarVm = sp.GetRequiredService<MenuBarViewModel>();
        var factory = new WolvenDockFactory(appVm);

        var root = factory.BuildWorkspaceLayout();
        Assert.NotNull(root);
        Assert.NotNull(factory.DocumentsDock);
        Assert.Equal(8, factory.ToolDockables.Count);

        var expectedIds = new[]
        {
            nameof(ProjectExplorerViewModel),
            nameof(PropertiesViewModel),
            nameof(AssetBrowserViewModel),
            nameof(LogViewModel),
            nameof(ExportViewModel),
            nameof(ImportViewModel),
            nameof(TweakBrowserViewModel),
            nameof(LocKeyBrowserViewModel),
        };

        foreach (var id in expectedIds)
        {
            Assert.True(factory.ToolDockables.ContainsKey(id), $"Missing docked tool: {id}");
        }

        // Toggle visibility via MenuBarViewModel checkbox -> updates IDockElement.IsVisible
        var logVm = appVm.GetToolViewModel<LogViewModel>();
        Assert.True(logVm.IsVisible);
        menuBarVm.LogCheckbox = false;
        Assert.False(logVm.IsVisible);

        menuBarVm.LogCheckbox = true;
        Assert.True(logVm.IsVisible);

        // Closing via Dock factory updates IDockElement.IsVisible -> false
        var logDockable = factory.ToolDockables[nameof(LogViewModel)];
        factory.CloseDockable(logDockable);
        Assert.False(logVm.IsVisible);

        var snapshot = factory.CaptureSnapshot();
        Assert.False(snapshot.ToolVisibility[nameof(LogViewModel)]);
        Assert.True(snapshot.ToolVisibility[nameof(ProjectExplorerViewModel)]);

        factory.DetachSync();
    }

    [Fact]
    public void WolvenDockLayoutStore_RoundTripsAvaloniaJson_AndIgnoresCorruptFile()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"wk-dock-layout-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var layoutPath = WolvenDockLayoutStore.GetProjectLayoutPath(tempDir);
            Assert.EndsWith("layout.avalonia.json", layoutPath, StringComparison.Ordinal);

            var original = new WolvenDockLayoutSnapshot
            {
                LeftProportion = 0.25,
                CenterProportion = 0.50,
                RightProportion = 0.25,
                ToolVisibility = new Dictionary<string, bool>
                {
                    [nameof(LogViewModel)] = false,
                    [nameof(ProjectExplorerViewModel)] = true,
                },
            };

            WolvenDockLayoutStore.Save(layoutPath, original);
            Assert.True(File.Exists(layoutPath));
            Assert.False(File.Exists(Path.Combine(tempDir, "layout.xml")));

            var loaded = WolvenDockLayoutStore.TryLoad(layoutPath);
            Assert.NotNull(loaded);
            Assert.Equal(0.25, loaded!.LeftProportion, precision: 3);
            Assert.Equal(0.50, loaded.CenterProportion, precision: 3);
            Assert.False(loaded.ToolVisibility[nameof(LogViewModel)]);
            Assert.True(loaded.ToolVisibility[nameof(ProjectExplorerViewModel)]);

            File.WriteAllText(layoutPath, "{ invalid json");
            Assert.Null(WolvenDockLayoutStore.TryLoad(layoutPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public void GenericHost_ResolvesAllShellAndHomePageViewModels()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var sp = host.Services;

        Assert.NotNull(sp.GetRequiredService<AppViewModel>());
        Assert.NotNull(sp.GetRequiredService<MenuBarViewModel>());
        Assert.NotNull(sp.GetRequiredService<RibbonViewModel>());
        Assert.NotNull(sp.GetRequiredService<StatusBarViewModel>());
        Assert.NotNull(sp.GetRequiredService<HomePageViewModel>());
        Assert.NotNull(sp.GetRequiredService<WelcomePageViewModel>());
        Assert.NotNull(sp.GetRequiredService<PluginsToolViewModel>());
        Assert.NotNull(sp.GetRequiredService<SettingsPageViewModel>());

        // CommonFunctions.GetAssemblyVersion must never throw FileNotFoundException for WolvenKit.dll
        var version = WolvenKit.Core.CommonFunctions.GetAssemblyVersion("WolvenKit.dll");
        Assert.NotNull(version);
    }

    [Fact]
    public void HomePageAndWelcomePage_UpstreamPaletteAndIconsMatch1To1()
    {
        var conv = ProjectColorToBrushConverter.Instance;
        Assert.Equal(Color.Parse("#FFEA0A"), ((ISolidColorBrush)conv.Convert("1", typeof(IBrush), null, CultureInfo.InvariantCulture)).Color);
        Assert.Equal(Color.Parse("#52F1FF"), ((ISolidColorBrush)conv.Convert("2", typeof(IBrush), null, CultureInfo.InvariantCulture)).Color);
        Assert.Equal(Color.Parse("#DF2935"), ((ISolidColorBrush)conv.Convert("3", typeof(IBrush), null, CultureInfo.InvariantCulture)).Color);
        Assert.Equal(Color.Parse("#DF2935"), ((ISolidColorBrush)conv.Convert("4", typeof(IBrush), null, CultureInfo.InvariantCulture)).Color);
        Assert.Equal(Color.Parse("#6495ED"), ((ISolidColorBrush)conv.Convert("5", typeof(IBrush), null, CultureInfo.InvariantCulture)).Color);
        Assert.Equal(Color.Parse("#D0A467"), ((ISolidColorBrush)conv.Convert("6", typeof(IBrush), null, CultureInfo.InvariantCulture)).Color);
        Assert.Equal(Color.Parse("#FFEA0A"), ((ISolidColorBrush)conv.Convert("0", typeof(IBrush), null, CultureInfo.InvariantCulture)).Color);

        Assert.Equal(MaterialIconKind.StarOutline, IconBox.ResolveMaterialKind(IconPackType.Codicons, "StarEmpty"));
        Assert.Equal(MaterialIconKind.Star, IconBox.ResolveMaterialKind(IconPackType.Codicons, "StarFull"));
        Assert.Equal(MaterialIconKind.Close, IconBox.ResolveMaterialKind(IconPackType.Codicons, "ChromeClose"));
        Assert.Equal(MaterialIconKind.FileMoveOutline, IconBox.ResolveMaterialKind(IconPackType.Codicons, "GoToFile"));
        Assert.Equal(MaterialIconKind.HubOutline, IconBox.ResolveMaterialKind(IconPackType.BoxIcons, "RegularNetworkChart"));
        Assert.Equal(MaterialIconKind.HandHeartOutline, IconBox.ResolveMaterialKind(IconPackType.BoxIcons, "RegularDonateHeart"));
        Assert.Equal(MaterialIconKind.HandHeart, IconBox.ResolveMaterialKind(IconPackType.BoxIcons, "SolidDonateHeart"));
        Assert.Equal(MaterialIconKind.Youtube, IconBox.ResolveMaterialKind(IconPackType.BoxIcons, "LogosYoutube"));
        Assert.Equal(MaterialIconKind.Patreon, IconBox.ResolveMaterialKind(IconPackType.BoxIcons, "LogosPatreon"));
    }
}
