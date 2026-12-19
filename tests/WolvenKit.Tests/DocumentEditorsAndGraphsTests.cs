using System;
using System.IO;
using System.Xml;
using WolvenKit.App.ViewModels.GraphEditor.Nodes;
using WolvenKit.Desktop;
using WolvenKit.Desktop.Docking;
using WolvenKit.Desktop.Views.Controls;
using WolvenKit.Desktop.Views.Documents;
using WolvenKit.Desktop.Views.Tools;
using WolvenKit.Desktop.Views.GraphEditor;
using WolvenKit.Desktop.Views.Templates;
using WolvenKit.Desktop.Views.Timeline;
using WolvenKit.RED4.Types;
using Dock.Model.Core;
using Dock.Settings;
using Xunit;

namespace WolvenKit.Tests;

public class DocumentEditorsAndGraphsTests
{
    [Fact]
    public void IconBox_ResolvesAllChunkExtensionAndDocumentIcons()
    {
        string[] requiredKinds =
        [
            "FileSymlinkFile",
            "SymbolNumeric",
            "SymbolString",
            "SymbolArray",
            "SymbolEnum",
            "SymbolBoolean",
            "References",
            "GroupByRefType",
            "RepoPull",
            "DebugBreakpointConditionalUnverified",
            "DebugBreakpointDataUnverified",
            "Compass",
            "Move",
            "IssueReopened",
            "SymbolColor",
            "SymbolClass",
            "FileArrowLeftRight",
            "SwitchAccessShortcut",
            "OctagramEditOutline",
            "Delete...",
            "_123",
            "SelectColor",
            "ChartBellCurve",
            "EyeSettings",
            "StarThreePoints",
            "StarFourPoints",
            "Palette",
            "SizeXl",
            "PaletteSwatch",
            "MovieOpen",
            "AccountVoice",
            "TextSearch",
            "BookSearch",
            "TimelineClockOutline",
            "ArrowExpandHorizontal",
            "MagnifyMinusOutline",
            "MagnifyPlusOutline",
            "FitToScreenOutline",
            "InformationOutline",
            "Brain",
            "CubeOutline",
            "SelectionEllipseArrowInside",
            "LinkOff",
            "PackageUp",
            "ContentDuplicate",
            "ContentSaveOutline",
            "CommentTextOutline",
            "ViewDashboard",
            "FitToPageOutline",
            "BugPlay",
            "FileReplaceOutline",
            "Undo",
            "Redo",
            "ContentCut",
            "ContentCopy",
            "ContentPaste",
        ];

        foreach (var kind in requiredKinds)
        {
            Assert.NotNull(IconBox.ResolveMaterialKind(IconPackType.Material, kind));
        }
    }

    [Fact]
    public void RedPropertyEditor_ParsesAndFormatsCoreRed4EditableTypes()
    {
        var cname = (CName)"player_head";
        Assert.True(RedPropertyEditor.IsEditableType(cname));
        Assert.Equal("player_head", RedPropertyEditor.FormatEditableText(cname));
        Assert.True(RedPropertyEditor.TryParseEditableValue(cname, "v_jacket", out var parsedCName));
        Assert.Equal("v_jacket", RedPropertyEditor.FormatEditableText(parsedCName));

        var color = new CColor { Red = 0xDF, Green = 0x29, Blue = 0x35, Alpha = 0xFF };
        Assert.True(RedPropertyEditor.IsEditableType(color));
        Assert.Equal("#DF2935FF", RedPropertyEditor.FormatEditableText(color));
        Assert.True(RedPropertyEditor.TryParseEditableValue(color, "#52F1FF80", out var parsedColor));
        Assert.Equal("#52F1FF80", RedPropertyEditor.FormatEditableText(parsedColor));

        var curve = new CLegacySingleChannelCurve<CFloat>();
        curve.Add((CFloat)0f, (CFloat)1f);
        curve.Add((CFloat)1f, (CFloat)2.5f);
        Assert.Equal(2, curve.Count);
        Assert.False(RedPropertyEditor.IsEditableType(curve));

        var texRef = new CResourceAsyncReference<CBitmapTexture>(@"ep1\gameplay\gui\common\icons\codex\assets_ep1_fullscreen12.xbm");
        var formattedRef = RedPropertyEditor.FormatEditableText(texRef);
        Assert.DoesNotContain("<raRef:", formattedRef);
        Assert.Equal(@"ep1\gameplay\gui\common\icons\codex\assets_ep1_fullscreen12.xbm", formattedRef);
        Assert.True(RedPropertyEditor.TryParseEditableValue(texRef, @"base\test\icon.xbm", out var parsedRef));
        Assert.Equal(@"base\test\icon.xbm", RedPropertyEditor.FormatEditableText(parsedRef));
    }

    [Fact]
    public void WolvenDockFactory_MatchesUpstreamDockStatesDefault_AndNativeFloatSettings()
    {
        WolvenDockFactory.ConfigureGlobalDockSettings();

        Assert.Equal(DockFloatingWindowHostMode.Native, DockSettings.FloatingWindowHostMode);
        Assert.False(DockSettings.UseManagedWindows);
        Assert.False(DockSettings.UseOwnerForFloatingWindows);
        Assert.True(DockSettings.CloseFloatingWindowsOnMainWindowClose);
        Assert.False(DockSettings.UsePinnedDockWindow);

        var def = WolvenDockFactory.CreateUpstreamDefaultSnapshot();
        Assert.Equal(2, def.Version);
        Assert.Equal("AutoHidden", def.Panes["TweakBrowserViewModel"].State);
        Assert.Equal("Right", def.Panes["TweakBrowserViewModel"].PinnedEdge);
        Assert.Equal("AutoHidden", def.Panes["LocKeyBrowserViewModel"].State);
        Assert.Equal("Right", def.Panes["LocKeyBrowserViewModel"].PinnedEdge);
        Assert.Equal("Dock", def.Panes["ExportViewModel"].State);
        Assert.Equal("Dock", def.Panes["ImportViewModel"].State);
    }

    [Fact]
    public void DocumentEditorsAndGraphViews_AllExpectedTypesExist()
    {
        Type[] requiredViews =
        [
            typeof(RedDocumentView),
            typeof(RedDocumentViewMenuBar),
            typeof(RDTDataView),
            typeof(RDTTextureView),
            typeof(RDTInkAtlasView),
            typeof(RDTLayeredTextureView),
            typeof(RDTWidgetView),
            typeof(WScriptDocumentView),
            typeof(SceneGraphView),
            typeof(QuestPhaseGraphView),
            typeof(BehaviorGraphView),
            typeof(RDTGraphView2),
            typeof(NodePropertiesView),
            typeof(SectionTimelineView),
            typeof(GraphEditorView),
            typeof(GraphActionPalette),
            typeof(ImageCanvas),
        ];

        foreach (var t in requiredViews)
        {
            Assert.NotNull(t);
            Assert.False(t.IsAbstract);
        }

        Assert.Equal("🎬", GraphNodeStyling.GetIconForNodeTitle("Section"));
        Assert.Equal("📁", GraphNodeStyling.GetIconForNodeTitle("Phase"));
        Assert.Equal("🔀", GraphNodeStyling.GetIconForNodeTitle("Choice"));
    }

    [Fact]
    public void WScript_BundledJavaScriptDarkModeXshd_IsValidXml()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var xshdPath = Path.Combine(repoRoot, "src", "WolvenKit.Desktop", "Assets", "SyntaxHighlighting", "JavaScript-DarkMode.xshd");
        Assert.True(File.Exists(xshdPath), $"Missing syntax file at {xshdPath}");

        var doc = new XmlDocument();
        doc.Load(xshdPath);
        Assert.Equal("SyntaxDefinition", doc.DocumentElement?.LocalName);
    }

    [Fact]
    public void RedColorPicker_HdrDecomposeAndCompose_RoundTripsSdrBrightHdrAndNegativeExposure()
    {
        // 1. SDR color stays at 0 EV
        var (sdrBase, sdrEv) = RedColorPicker.DecomposeHdrColor(0.5f, 0.25f, 1.0f, 0.8f);
        Assert.Equal(0f, sdrEv, precision: 3);
        var (sr, sg, sb, sa) = RedColorPicker.ComposeHdrColor(sdrBase, sdrEv);
        Assert.InRange(MathF.Abs(sr - 0.5f), 0f, 0.01f);
        Assert.InRange(MathF.Abs(sg - 0.25f), 0f, 0.01f);
        Assert.InRange(MathF.Abs(sb - 1.0f), 0f, 0.01f);
        Assert.InRange(MathF.Abs(sa - 0.8f), 0f, 0.01f);

        // 2. Bright emissive HDR color (R=8.0, G=2.0, B=0.5) -> EV = log2(8) = 3.0
        var (hdrBase, hdrEv) = RedColorPicker.DecomposeHdrColor(8.0f, 2.0f, 0.5f, 1.0f);
        Assert.InRange(MathF.Abs(hdrEv - 3.0f), 0f, 0.001f);
        Assert.Equal(255, hdrBase.R);
        var (hr, hg, hb, ha) = RedColorPicker.ComposeHdrColor(hdrBase, hdrEv);
        Assert.InRange(MathF.Abs(hr - 8.0f), 0f, 0.05f);
        Assert.InRange(MathF.Abs(hg - 2.0f), 0f, 0.05f);
        Assert.InRange(MathF.Abs(hb - 0.5f), 0f, 0.05f);
        Assert.InRange(MathF.Abs(ha - 1.0f), 0f, 0.01f);

        // 3. Negative exposure scales down cleanly (white @ -2 EV -> 0.25)
        var (nr, ng, nb, na) = RedColorPicker.ComposeHdrColor(Avalonia.Media.Colors.White, -2.0f);
        Assert.Equal(0.25f, nr, precision: 3);
        Assert.Equal(0.25f, ng, precision: 3);
        Assert.Equal(0.25f, nb, precision: 3);
        Assert.Equal(1.0f, na, precision: 3);

        // 4. Black / zero stays at 0 EV
        var (blackBase, blackEv) = RedColorPicker.DecomposeHdrColor(0f, 0f, 0f, 1f);
        Assert.Equal(0f, blackEv, precision: 3);
        Assert.Equal(0, blackBase.R);
        Assert.Equal(0, blackBase.G);
        Assert.Equal(0, blackBase.B);

        // 5. CColor <-> Avalonia Color conversion
        var ccolor = new WolvenKit.RED4.Types.CColor { Red = 12, Green = 34, Blue = 56, Alpha = 200 };
        var avColor = RedColorPicker.ToAvaloniaColor(ccolor);
        Assert.Equal(12, avColor.R);
        Assert.Equal(34, avColor.G);
        Assert.Equal(56, avColor.B);
        Assert.Equal(200, avColor.A);
        var roundTripped = RedColorPicker.ToCColor(avColor);
        Assert.Equal((byte)12, (byte)roundTripped.Red);
        Assert.Equal((byte)34, (byte)roundTripped.Green);
        Assert.Equal((byte)56, (byte)roundTripped.Blue);
        Assert.Equal((byte)200, (byte)roundTripped.Alpha);
    }
}
