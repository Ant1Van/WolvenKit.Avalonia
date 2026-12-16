using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Material.Icons;
using Material.Icons.Avalonia;

namespace WolvenKit.Desktop.Views.Templates;

public enum IconPackType
{
    Empty,
    Material,
    MaterialDesign,
    Codicons,
    ForkAwesome,
    Unicons,
    Bootstrap,
    Vaadin,
    Octicons
}

public partial class IconBox : UserControl
{
    public static readonly StyledProperty<IconPackType> IconPackProperty =
        AvaloniaProperty.Register<IconBox, IconPackType>(nameof(IconPack), IconPackType.Material);

    public static readonly StyledProperty<string> KindProperty =
        AvaloniaProperty.Register<IconBox, string>(nameof(Kind), string.Empty);

    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<IconBox, double>(nameof(Size), 16.0);

    public static readonly StyledProperty<double> RotationAngleProperty =
        AvaloniaProperty.Register<IconBox, double>(nameof(RotationAngle), 0.0);

    private static readonly Dictionary<string, MaterialIconKind> s_aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        // Codicons & common upstream names -> MaterialIconKind
        ["NewFile"] = MaterialIconKind.FilePlusOutline,
        ["Save"] = MaterialIconKind.ContentSaveOutline,
        ["SaveAs"] = MaterialIconKind.ContentSaveEditOutline,
        ["SaveAll"] = MaterialIconKind.ContentSaveAllOutline,
        ["Extensions"] = MaterialIconKind.PuzzleOutline,
        ["Home"] = MaterialIconKind.HomeOutline,
        ["ArrowRight"] = MaterialIconKind.ArrowRight,
        ["ArrowLeft"] = MaterialIconKind.ArrowLeft,
        ["ArrowUp"] = MaterialIconKind.ArrowUp,
        ["Versions"] = MaterialIconKind.TagMultipleOutline,
        ["SettingsGear"] = MaterialIconKind.CogOutline,
        ["Settings"] = MaterialIconKind.CogOutline,
        ["Tune"] = MaterialIconKind.Tune,
        ["FolderOpened"] = MaterialIconKind.FolderOpenOutline,
        ["Folder"] = MaterialIconKind.FolderOutline,
        ["NewFolder"] = MaterialIconKind.FolderPlusOutline,
        ["Search"] = MaterialIconKind.Magnify,
        ["Refresh"] = MaterialIconKind.Refresh,
        ["Sync"] = MaterialIconKind.Sync,
        ["Update"] = MaterialIconKind.Update,
        ["DebugStart"] = MaterialIconKind.Play,
        ["DebugStop"] = MaterialIconKind.Stop,
        ["DebugRestart"] = MaterialIconKind.Restart,
        ["Play"] = MaterialIconKind.Play,
        ["Stop"] = MaterialIconKind.Stop,
        ["Trash"] = MaterialIconKind.TrashCanOutline,
        ["Delete"] = MaterialIconKind.DeleteOutline,
        ["Copy"] = MaterialIconKind.ContentCopy,
        ["Edit"] = MaterialIconKind.PencilOutline,
        ["Add"] = MaterialIconKind.Plus,
        ["Remove"] = MaterialIconKind.Minus,
        ["Close"] = MaterialIconKind.Close,
        ["ChevronRight"] = MaterialIconKind.ChevronRight,
        ["ChevronDown"] = MaterialIconKind.ChevronDown,
        ["CollapseAll"] = MaterialIconKind.CollapseAllOutline,
        ["ExpandAll"] = MaterialIconKind.ExpandAllOutline,
        ["TerminalTmux"] = MaterialIconKind.ViewGridPlusOutline,
        ["SymbolEvent"] = MaterialIconKind.LightningBoltOutline,
        ["SymbolMethod"] = MaterialIconKind.CubeOutline,
        ["Package"] = MaterialIconKind.PackageVariantClosed,
        ["Archive"] = MaterialIconKind.ArchiveOutline,
        ["Tools"] = MaterialIconKind.WrenchOutline,
        ["Rocket"] = MaterialIconKind.RocketLaunchOutline,
        ["Warning"] = MaterialIconKind.AlertOutline,
        ["Error"] = MaterialIconKind.AlertCircleOutline,
        ["Info"] = MaterialIconKind.InformationOutline,
        ["Check"] = MaterialIconKind.Check,
        ["Book"] = MaterialIconKind.BookOpenVariant,
        ["CommentDiscussion"] = MaterialIconKind.ForumOutline,
        ["Github"] = MaterialIconKind.Github,
        ["Discord"] = MaterialIconKind.ChatOutline,
        ["Pin"] = MaterialIconKind.PinOutline,
        ["Pinned"] = MaterialIconKind.Pin,
        ["ListFlat"] = MaterialIconKind.FormatListBulleted,
        ["ListTree"] = MaterialIconKind.FileTreeOutline,
        ["ClearAll"] = MaterialIconKind.Broom,
        ["GoToFile"] = MaterialIconKind.FileFindOutline,
        ["OpenInNew"] = MaterialIconKind.OpenInNew,
        ["Export"] = MaterialIconKind.Export,
        ["Import"] = MaterialIconKind.Import,
        ["Code"] = MaterialIconKind.CodeTags,
        ["FileCode"] = MaterialIconKind.FileCodeOutline,
        ["Radio"] = MaterialIconKind.Radio,
        ["ToyBrickPlus"] = MaterialIconKind.ToyBrickPlusOutline,
        ["GamepadVariant"] = MaterialIconKind.GamepadVariantOutline,
        ["Steam"] = MaterialIconKind.Steam,
        ["BlenderSoftware"] = MaterialIconKind.CubeScan,
        ["Heart"] = MaterialIconKind.HeartOutline,
        ["Patreon"] = MaterialIconKind.Heart,
        ["Web"] = MaterialIconKind.Web,
        ["Filter"] = MaterialIconKind.FilterOutline,
        ["Sort"] = MaterialIconKind.Sort,
        ["Eye"] = MaterialIconKind.EyeOutline,
        ["EyeOff"] = MaterialIconKind.EyeOffOutline,
        ["Lock"] = MaterialIconKind.LockOutline,
        ["Key"] = MaterialIconKind.KeyOutline,
        ["Pound"] = MaterialIconKind.Pound,
        ["Music"] = MaterialIconKind.MusicNoteOutline,
        ["VolumeHigh"] = MaterialIconKind.VolumeHigh,
        ["Image"] = MaterialIconKind.ImageOutline,
        ["Layers"] = MaterialIconKind.LayersOutline,
        ["Graph"] = MaterialIconKind.GraphOutline,
        ["Sitemap"] = MaterialIconKind.SitemapOutline,
        ["ScriptText"] = MaterialIconKind.ScriptTextOutline,
        ["FileDocument"] = MaterialIconKind.FileDocumentOutline,
    };

    static IconBox()
    {
        IconPackProperty.Changed.AddClassHandler<IconBox>((x, _) => x.UpdateIcon());
        KindProperty.Changed.AddClassHandler<IconBox>((x, _) => x.UpdateIcon());
        SizeProperty.Changed.AddClassHandler<IconBox>((x, _) => x.UpdateIcon());
        RotationAngleProperty.Changed.AddClassHandler<IconBox>((x, _) => x.UpdateIcon());
        ForegroundProperty.Changed.AddClassHandler<IconBox>((x, _) => x.UpdateIcon());
    }

    public IconBox()
    {
        InitializeComponent();
        UpdateIcon();
    }

    public IconPackType IconPack
    {
        get => GetValue(IconPackProperty);
        set => SetValue(IconPackProperty, value);
    }

    public string Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public double RotationAngle
    {
        get => GetValue(RotationAngleProperty);
        set => SetValue(RotationAngleProperty, value);
    }

    public static MaterialIconKind? ResolveMaterialKind(IconPackType pack, string? kind)
    {
        if (pack == IconPackType.Empty || string.IsNullOrWhiteSpace(kind))
        {
            return null;
        }

        var trimmed = kind.Trim();
        if (s_aliases.TryGetValue(trimmed, out var aliased))
        {
            return aliased;
        }

        if (Enum.TryParse<MaterialIconKind>(trimmed, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        if (Enum.TryParse<MaterialIconKind>(trimmed + "Outline", ignoreCase: true, out var outlineParsed))
        {
            return outlineParsed;
        }

        return MaterialIconKind.CircleSmall;
    }

    private void UpdateIcon()
    {
        if (PART_Icon is null)
        {
            return;
        }

        var resolvedSize = Size > 0 ? Size : 16.0;
        Width = resolvedSize;
        Height = resolvedSize;
        PART_Icon.Width = resolvedSize;
        PART_Icon.Height = resolvedSize;

        var resolvedKind = ResolveMaterialKind(IconPack, Kind);
        if (resolvedKind is null)
        {
            PART_Icon.IsVisible = false;
            return;
        }

        PART_Icon.IsVisible = true;
        PART_Icon.Kind = resolvedKind.Value;
        PART_Icon.Foreground = Foreground;
        PART_Icon.RenderTransform = Math.Abs(RotationAngle) > 0.001
            ? new RotateTransform(RotationAngle)
            : null;
    }
}
