using System.Linq;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models;
using WolvenKit.Desktop.Views.Templates;
using WolvenKit.Desktop.Views.Tools;
using Xunit;

namespace WolvenKit.Tests;

public class UiSprint2BatchBTests
{
    [Fact]
    public void LogCodeHelper_ResolvesKnownWikiUrls()
    {
        var generic = LogCodeHelper.GetUrl(0);
        var resources = LogCodeHelper.GetUrl(0x3002);
        var missing = LogCodeHelper.GetUrl(0x9999);

        Assert.NotNull(generic);
        Assert.Contains("wiki.redmodding.org", generic!.Host);
        Assert.NotNull(resources);
        Assert.Null(missing);
    }

    [Fact]
    public void PropertiesView_InspectObjectProperties_RespectsBrowsableAndDisplayAttributes()
    {
        var dir = new FileSystemModel(null, "source", "/tmp/fake-project", isDirectory: true);
        var entries = PropertiesView.InspectObjectProperties(dir);

        Assert.Contains(entries, e => e.Name == "Name" && e.Value == "source");
        Assert.Contains(entries, e => e.Name == "System Path");
        Assert.Contains(entries, e => e.Name == "Relative Path");
        Assert.DoesNotContain(entries, e => e.Name is "Parent" or "Children" or "IsDirectory" or "RawRelativePath");
    }

    [Fact]
    public void IconBox_ResolvesAllBatch2BLogAndPropertiesIcons()
    {
        string[] requiredKinds =
        [
            "AlphaEBox",
            "AlphaWBox",
            "AlphaSBox",
            "AlphaIBox",
            "AlphaDBox",
            "ClipboardArrowRightOutline",
            "Repeat",
            "VerticalAlignBottom",
            "Pause",
            "MagnifyExpand",
        ];

        foreach (var kind in requiredKinds)
        {
            Assert.NotNull(IconBox.ResolveMaterialKind(IconPackType.Material, kind));
        }
    }
}
