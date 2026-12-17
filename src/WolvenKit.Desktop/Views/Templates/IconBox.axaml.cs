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
    BoxIcons,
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

    private static readonly Dictionary<string, string> s_geometryResourceAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LogosDiscord"] = "WolvenKitDiscordGeometry",
        ["Discord"] = "WolvenKitDiscordGeometry",
    };

    private static readonly Dictionary<string, MaterialIconKind> s_aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        // Codicons & BoxIcons & common upstream names -> MaterialIconKind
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
        ["ChromeClose"] = MaterialIconKind.Close,
        ["StarEmpty"] = MaterialIconKind.StarOutline,
        ["StarFull"] = MaterialIconKind.Star,
        ["ChevronRight"] = MaterialIconKind.ChevronRight,
        ["ChevronDown"] = MaterialIconKind.ChevronDown,
        ["CollapseAll"] = MaterialIconKind.CollapseAllOutline,
        ["ExpandAll"] = MaterialIconKind.ExpandAllOutline,
        ["TerminalTmux"] = MaterialIconKind.ViewGridPlusOutline,
        ["SymbolEvent"] = MaterialIconKind.LightningBoltOutline,
        ["SymbolMethod"] = MaterialIconKind.CubeOutline,
        ["Package"] = MaterialIconKind.PackageVariantClosed,
        ["Archive"] = MaterialIconKind.ArchiveOutline,
        ["ArchiveCheckOutline"] = MaterialIconKind.ArchiveCheckOutline,
        ["ArchiveSyncOutline"] = MaterialIconKind.ArchiveSyncOutline,
        ["Fire"] = MaterialIconKind.Fire,
        ["TriangleDown"] = MaterialIconKind.MenuDown,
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
        ["LogosDiscord"] = MaterialIconKind.ChatOutline,
        ["LogosYoutube"] = MaterialIconKind.Youtube,
        ["LogosPatreon"] = MaterialIconKind.Patreon,
        ["RegularNetworkChart"] = MaterialIconKind.HubOutline,
        ["RegularDonateHeart"] = MaterialIconKind.HandHeartOutline,
        ["SolidDonateHeart"] = MaterialIconKind.HandHeart,
        ["Pin"] = MaterialIconKind.PinOutline,
        ["Pinned"] = MaterialIconKind.Pin,
        ["ListFlat"] = MaterialIconKind.FormatListBulleted,
        ["ListTree"] = MaterialIconKind.FileTreeOutline,
        ["ClearAll"] = MaterialIconKind.Broom,
        ["GoToFile"] = MaterialIconKind.FileMoveOutline,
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
        ["Patreon"] = MaterialIconKind.Patreon,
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
        ["CodeJson"] = MaterialIconKind.CodeJson,
        ["CopyOutline"] = MaterialIconKind.ContentCopy,
        ["ArrowCircleRight"] = MaterialIconKind.ArrowRightCircleOutline,
        ["ArrowCircleDown"] = MaterialIconKind.ArrowDownCircleOutline,
        ["ArrowCircleLeft"] = MaterialIconKind.ArrowLeftCircleOutline,
        ["RootFolderOpened"] = MaterialIconKind.FolderOpenOutline,
        ["FoldUp"] = MaterialIconKind.ArrowCollapseUp,
        ["CrosshairsQuestion"] = MaterialIconKind.CrosshairsQuestion,
        ["FileEye"] = MaterialIconKind.FileEyeOutline,
        ["FileTree"] = MaterialIconKind.FileTree,
        ["ViewList"] = MaterialIconKind.ViewList,
        ["FileSearch"] = MaterialIconKind.FileSearchOutline,
        ["DatabaseSearch"] = MaterialIconKind.DatabaseSearchOutline,
        ["TabPlus"] = MaterialIconKind.TabPlus,
        ["Recycle"] = MaterialIconKind.Recycle,
        ["FolderPlus"] = MaterialIconKind.FolderPlusOutline,
        ["FolderOpen"] = MaterialIconKind.FolderOpenOutline,
        ["Pencil"] = MaterialIconKind.PencilOutline,
        ["ContentCopy"] = MaterialIconKind.ContentCopy,
        ["ContentPaste"] = MaterialIconKind.ContentPaste,
        ["ArrowExpandVertical"] = MaterialIconKind.ArrowExpandVertical,
        ["ArrowCollapseVertical"] = MaterialIconKind.ArrowCollapseVertical,
        ["AlphaEBox"] = MaterialIconKind.AlphaEBox,
        ["AlphaWBox"] = MaterialIconKind.AlphaWBox,
        ["AlphaSBox"] = MaterialIconKind.AlphaSBox,
        ["AlphaIBox"] = MaterialIconKind.AlphaIBox,
        ["AlphaDBox"] = MaterialIconKind.AlphaDBox,
        ["ClipboardArrowRightOutline"] = MaterialIconKind.ClipboardArrowRightOutline,
        ["Repeat"] = MaterialIconKind.Repeat,
        ["VerticalAlignBottom"] = MaterialIconKind.FormatVerticalAlignBottom,
        ["Pause"] = MaterialIconKind.Pause,
        ["MagnifyExpand"] = MaterialIconKind.MagnifyExpand,
        ["RunAll"] = MaterialIconKind.FastForward,
        ["Upload"] = MaterialIconKind.Upload,
        // ChunkViewModel.Extension Codicons & Sprint 3 Document icons
        ["FileSymlinkFile"] = MaterialIconKind.FileLinkOutline,
        ["SymbolNumeric"] = MaterialIconKind.Numeric,
        ["SymbolString"] = MaterialIconKind.FormatText,
        ["SymbolArray"] = MaterialIconKind.CodeBrackets,
        ["SymbolEnum"] = MaterialIconKind.FormatListBulletedType,
        ["SymbolBoolean"] = MaterialIconKind.ToggleSwitchOutline,
        ["References"] = MaterialIconKind.LinkVariant,
        ["GroupByRefType"] = MaterialIconKind.PackageVariant,
        ["RepoPull"] = MaterialIconKind.SourcePull,
        ["DebugBreakpointConditionalUnverified"] = MaterialIconKind.RhombusOutline,
        ["DebugBreakpointDataUnverified"] = MaterialIconKind.CircleOutline,
        ["Compass"] = MaterialIconKind.CompassOutline,
        ["Move"] = MaterialIconKind.CursorMove,
        ["IssueReopened"] = MaterialIconKind.RotateOrbit,
        ["SymbolColor"] = MaterialIconKind.PaletteOutline,
        ["SymbolClass"] = MaterialIconKind.CubeOutline,
        ["FileArrowLeftRight"] = MaterialIconKind.FileSwapOutline,
        ["SwitchAccessShortcut"] = MaterialIconKind.LightningBolt,
        ["OctagramEditOutline"] = MaterialIconKind.PencilBoxOutline,
        ["Delete..."] = MaterialIconKind.DeleteSweepOutline,
        ["_123"] = MaterialIconKind.Numeric,
        ["SelectColor"] = MaterialIconKind.FormatListNumbered,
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
        if (PART_Icon is null || PART_GeometryPath is null)
        {
            return;
        }

        var resolvedSize = Size > 0 ? Size : 16.0;
        Width = resolvedSize;
        Height = resolvedSize;
        var transform = Math.Abs(RotationAngle) > 0.001
            ? new RotateTransform(RotationAngle)
            : null;

        var trimmedKind = Kind?.Trim() ?? string.Empty;
        if (IconPack != IconPackType.Empty
            && s_geometryResourceAliases.TryGetValue(trimmedKind, out var resourceKey)
            && Avalonia.Application.Current?.TryGetResource(resourceKey, ActualThemeVariant, out var res) == true
            && res is Geometry geometry)
        {
            PART_Icon.IsVisible = false;
            PART_GeometryPath.IsVisible = true;
            PART_GeometryPath.Data = geometry;
            PART_GeometryPath.Width = resolvedSize;
            PART_GeometryPath.Height = resolvedSize;
            PART_GeometryPath.Fill = Foreground;
            PART_GeometryPath.RenderTransform = transform;
            return;
        }

        PART_GeometryPath.IsVisible = false;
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
        PART_Icon.RenderTransform = transform;
    }
}
