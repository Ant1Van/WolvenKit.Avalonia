using WolvenKit.Adapters;
using WolvenKit.Contracts;
using Xunit;

namespace WolvenKit.Tests;

public class CatalogTests
{
    private static CatalogIndex Index() => new([
        new(10,@"Base\Characters\a.ent",50,".ent"), new(11,"base/characters/b.mesh",60,".mesh"),
        new(12,"ep1/dialog.json",70,".json"),new(13,"base/characters/nested/c.ent",80,".ent")]);
    [Fact]
    public void ListsDirectoryPagesWithoutOpeningResourcePayloads()
    {
        var index = Index(); var root = index.Query(new(Limit: 1));
        Assert.Equal(4, root.TotalEntries); Assert.Single(root.Entries); Assert.Equal(4, root.MatchCount);
        Assert.Contains(root.Directories, d => d.Name == "base" && d.ResourceCount == 3);
        var folder = index.Query(new(Directory: @"BASE\characters", Recursive: false));
        Assert.Equal(2, folder.MatchCount); Assert.Single(folder.Directories); Assert.Equal("nested", folder.Directories[0].Name);
    }
    [Theory]
    [InlineData("BASE/CHARACTERS", 3)]
    [InlineData("h:11", 1)]
    [InlineData("hash:11", 1)]
    [InlineData("a.ent", 1)]
    public void SearchUsesOriginalPathNormalizationAndHashSemantics(string query, int expected)
        => Assert.Equal(expected, Index().Query(new(Text: query)).MatchCount);
    [Theory]
    [InlineData(@"path:base/characters > r:\.ent$", 2)]
    [InlineData("base characters a|b > !nested", 2)]
    [InlineData("archive:content/basegame > hash:10", 1)]
    public void AdvancedGrammarUsesStablePages(string query, int expected)
    {
        var index = new CatalogIndex(Index().Query(new()).Entries, "basegame");
        var first = index.Query(new(Text: query, Limit: 1, SourcePath: "archive/Mac/content/basegame.archive"));
        Assert.Equal(expected, first.MatchCount);
        var second = index.Query(new(Text: query, Offset: 1, Limit: 1, SourcePath: "archive/Mac/content/basegame.archive"));
        Assert.Equal(expected - 1, second.Entries.Count);
        if (expected > 1) Assert.NotEqual(first.Entries[0].Hash, second.Entries[0].Hash);
    }

    [Fact]
    public void InvalidRegexAndRegexTimeoutAreDistinct()
    {
        Assert.Throws<InvalidDataException>(() => Index().Query(new(Text: "r:[")));
        var index = new CatalogIndex([new(1, new string('a', 500) + "!", 1, "")]);
        Assert.Throws<TimeoutException>(() => index.Query(new(Text: "r:^(a+)+$")));
    }

    [Fact]
    public void SupportsExtensionAndKnownTypeHashFiltersWithoutParsingAllCr2w()
    {
        Assert.Equal(2, Index().Query(new(Extension: "ent")).MatchCount);
        Assert.Single(Index().Query(new(Hashes: [11])).Entries);
        Assert.Empty(Index().Query(new(Hashes: [])).Entries);
    }
    [Fact]
    public void QueryRejectsTraversalAndUnboundedPages()
    {
        Assert.Throws<InvalidDataException>(() => Index().Query(new(Directory: "../base")));
        Assert.Throws<ArgumentOutOfRangeException>(() => Index().Query(new(Limit: 201)));
    }
}
