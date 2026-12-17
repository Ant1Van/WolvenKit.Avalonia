using System;
using System.IO;
using System.Xml;
using WolvenKit.App.ViewModels.GraphEditor.Nodes;
using WolvenKit.Desktop;
using WolvenKit.Desktop.Docking;
using WolvenKit.Desktop.Views.Controls;
using WolvenKit.Desktop.Views.Documents;
using WolvenKit.Desktop.Views.GraphEditor;
using WolvenKit.Desktop.Views.Templates;
using WolvenKit.Desktop.Views.Timeline;
using WolvenKit.RED4.Types;
using Dock.Model.Core;
using Dock.Settings;
using Xunit;

namespace WolvenKit.Tests;

public class UiSprint3DocumentTests
{
    [Fact]
    public void IconBox_ResolvesAllSprint3ChunkExtensionAndDocumentIcons()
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
    public void Sprint3Views_AllOneToOneDocumentEditorsAndGraphComponentsExist()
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
}
