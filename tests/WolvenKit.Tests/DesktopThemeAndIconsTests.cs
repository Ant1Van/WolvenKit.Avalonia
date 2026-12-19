using Avalonia.Input;
using Material.Icons;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.Common;
using WolvenKit.Desktop.Controls;
using WolvenKit.Desktop.Services;
using WolvenKit.Desktop.Views.Others;
using WolvenKit.Desktop.Views.Templates;
using Xunit;

namespace WolvenKit.Tests;

public sealed class DesktopThemeAndIconsTests
{
    [Fact]
    public void FileIconCatalog_NormalizesAliasesAndVectorFolders()
    {
        Assert.Equal("tweak", FileIconCatalog.NormalizeExtensionKey(".yaml"));
        Assert.Equal("tweak", FileIconCatalog.NormalizeExtensionKey("YML"));
        Assert.Equal("tweak", FileIconCatalog.NormalizeExtensionKey(".xl"));
        Assert.Equal("mesh", FileIconCatalog.NormalizeExtensionKey(".glb"));
        Assert.Equal("mesh", FileIconCatalog.NormalizeExtensionKey(".fbx"));
        Assert.Equal("xbm", FileIconCatalog.NormalizeExtensionKey(".dds"));
        Assert.Equal("xbm", FileIconCatalog.NormalizeExtensionKey("png"));
        Assert.Equal("wem", FileIconCatalog.NormalizeExtensionKey(".wav"));
        Assert.Equal("mlmask", FileIconCatalog.NormalizeExtensionKey("masklist"));
        Assert.Equal("default", FileIconCatalog.NormalizeExtensionKey(null));
        Assert.Equal("default", FileIconCatalog.NormalizeExtensionKey("   "));

        Assert.True(FileIconCatalog.TryResolveVectorIcon("archive", "archive", out var archiveKind, out var archiveBrush));
        Assert.Equal(MaterialIconKind.Archive, archiveKind);
        Assert.Equal("WolvenKitRed", archiveBrush);

        Assert.True(FileIconCatalog.TryResolveVectorIcon("ModDirectoryTop", "ModDirectoryTopOpen", out var modKind, out var modBrush));
        Assert.Equal(MaterialIconKind.FolderOpen, modKind);
        Assert.Equal("WolvenKitRed", modBrush);

        Assert.True(FileIconCatalog.TryResolveVectorIcon("ResourceDirectoryTop", "ResourceDirectoryTop", out var resKind, out var resBrush));
        Assert.Equal(MaterialIconKind.Folder, resKind);
        Assert.Equal("WolvenKitCyan", resBrush);

        Assert.True(FileIconCatalog.TryResolveVectorIcon(nameof(ECustomImageKeys.ClosedDirImageKey), nameof(ECustomImageKeys.ClosedDirImageKey), out var dirKind, out var dirBrush));
        Assert.Equal(MaterialIconKind.Folder, dirKind);
        Assert.Equal("WolvenKitTan", dirBrush);

        Assert.False(FileIconCatalog.TryResolveVectorIcon("mesh", "mesh", out _, out _));
    }

    [Fact]
    public void DesktopAssets_ContainAll204FileIconsBrandingAndSyntaxFiles()
    {
        var repoRoot = FindRepoRoot();
        var iconsDir = Path.Combine(repoRoot, "src", "WolvenKit.Desktop", "Assets", "Icons", "Files");
        var appAssetsDir = Path.Combine(repoRoot, "src", "WolvenKit.Desktop", "Assets", "Application");
        var syntaxDir = Path.Combine(repoRoot, "src", "WolvenKit.Desktop", "Assets", "SyntaxHighlighting");

        var pngs = Directory.GetFiles(iconsDir, "*.png");
        Assert.Equal(204, pngs.Length);

        foreach (var requiredIcon in new[] { "default.png", "mesh.png", "xbm.png", "ent.png", "app.png", "scene.png", "questphase.png", "inkatlas.png", "tweak.png", "reds.png", "wem.png", "mlsetup.png", "mlmask.png" })
        {
            Assert.True(File.Exists(Path.Combine(iconsDir, requiredIcon)), $"Missing file icon: {requiredIcon}");
        }

        foreach (var requiredBrand in new[] { "Sammy_Grayscale.png", "Sammy_Home.png", "Sammy_Alpha_Mask.png", "wkit_logo_text_singlestack_white.png", "CpProj.png" })
        {
            Assert.True(File.Exists(Path.Combine(appAssetsDir, requiredBrand)), $"Missing branding asset: {requiredBrand}");
        }

        Assert.True(File.Exists(Path.Combine(syntaxDir, "JavaScript-DarkMode.xshd")));
        Assert.True(File.Exists(Path.Combine(syntaxDir, "YAML.xshd")));
    }

    [Fact]
    public void IconBox_ResolvesCodiconsMaterialEmptyAndFallback()
    {
        Assert.Null(IconBox.ResolveMaterialKind(IconPackType.Empty, "Save"));
        Assert.Equal(MaterialIconKind.FilePlusOutline, IconBox.ResolveMaterialKind(IconPackType.Codicons, "NewFile"));
        Assert.Equal(MaterialIconKind.ContentSaveOutline, IconBox.ResolveMaterialKind(IconPackType.Codicons, "Save"));
        Assert.Equal(MaterialIconKind.Tune, IconBox.ResolveMaterialKind(IconPackType.Material, "Tune"));
        Assert.Equal(MaterialIconKind.CircleSmall, IconBox.ResolveMaterialKind(IconPackType.Material, "DefinitelyNonExistentGlyphName123"));
    }

    [Fact]
    public void PlatformHotkeyHelper_UsesOsAppropriateModifiers()
    {
        var expectedMod = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        Assert.Equal(expectedMod, PlatformHotkeyHelper.CommandModifiers);

        var saveGesture = PlatformHotkeyHelper.CreateCommandGesture(Key.S);
        Assert.Equal(Key.S, saveGesture.Key);
        Assert.Equal(expectedMod, saveGesture.KeyModifiers);

        var saveAllGesture = PlatformHotkeyHelper.CreateCommandGesture(Key.S, shift: true);
        Assert.Equal(expectedMod | KeyModifiers.Shift, saveAllGesture.KeyModifiers);

        if (OperatingSystem.IsMacOS())
        {
            Assert.True(PlatformHotkeyHelper.IsDragDuplicateModifier(KeyModifiers.Alt));
            Assert.Equal("⌘", PlatformHotkeyHelper.PrimaryModifierLabel);
        }
        else
        {
            Assert.True(PlatformHotkeyHelper.IsDragDuplicateModifier(KeyModifiers.Control));
            Assert.Equal("Ctrl+", PlatformHotkeyHelper.PrimaryModifierLabel);
        }
    }

    [Fact]
    public void DesktopInteractionsRegistrar_ParsesWindowsStyleFilters_And_ModalBridgeReturnsFallbackHeadless()
    {
        var filters = DesktopInteractionsRegistrar.ParseFilterString("Cyberpunk 2077|Cyberpunk2077;*.app;*.exe|All files|*.*");
        Assert.Equal(2, filters.Count);
        Assert.Equal("Cyberpunk 2077", filters[0].Name);
        Assert.Equal(["Cyberpunk2077", "*.app", "*.exe"], filters[0].Patterns);
        Assert.Equal("All files", filters[1].Name);
        Assert.Equal(["*.*"], filters[1].Patterns);

        var emptyFilters = DesktopInteractionsRegistrar.ParseFilterString(null);
        Assert.Single(emptyFilters);

        // Headless safety when Application.Current is null
        var result = AvaloniaModalBridge.RunSync(_ => Task.FromResult(42), fallback: -1);
        Assert.Equal(-1, result);

        // FlatTreeRow indentation & depth
        var row = new FlatTreeRow("node", depth: 3, hasChildren: true, isExpanded: false);
        Assert.Equal(48.0, row.IndentMargin.Left);
        Assert.True(row.HasChildren);
    }

    [Fact]
    public void FirstSetupViewModel_AcceptsMacAppBundleOnMacOS()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        var tempApp = Path.Combine(Path.GetTempPath(), $"wk-test-{Guid.NewGuid():N}", "Cyberpunk2077.app");
        Directory.CreateDirectory(tempApp);
        try
        {
            var vm = new FirstSetupViewModel(new SettingsManager(), new SerilogWrapper());
            vm.CP77ExePath = tempApp;
            Assert.False(vm.HasErrors);
        }
        finally
        {
            var parent = Path.GetDirectoryName(tempApp)!;
            if (Directory.Exists(parent))
            {
                Directory.Delete(parent, true);
            }
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WolvenKit.Avalonia.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate WolvenKit.Avalonia repository root.");
    }
}
