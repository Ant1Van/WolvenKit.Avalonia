using WolvenKit.Adapters;
using WolvenKit.Contracts;
using WolvenKit.Application;
using WolvenKit.RED4.Types;
using Xunit;
namespace WolvenKit.Tests;

public class DocumentModelTests
{
    [Fact]
    public void PropertySearchFindsEnglishHandleLabelWithoutChangingItsIdentity()
    {
        var handle = new PropertyProjection().Project("handle", new CHandle<gameAreaResource>(new gameAreaResource()));
        var child = Assert.Single(DocumentNavigation.Search([handle], "Object"));
        Assert.Equal("Object", child.Name);
        Assert.Equal("0/handle", child.NodeId);
        Assert.Equal("root", child.Metadata?.ReaderPath);
    }

    [Fact]
    public void ReferenceMetadataUsesOriginalResourcePathHashAndResolvedText()
    {
        ResourcePath path = "base/test.mesh";
        var node = new PropertyProjection().Project("reference", new CResourceReference<CMesh>(path));
        Assert.Equal(PropertyKind.Reference, node.Kind); Assert.Equal(path.GetRedHash(), node.Metadata!.ReferenceHash);
        Assert.Equal(path.GetResolvedText(), node.Metadata.ReferencePath); Assert.False(node.Metadata.CanEdit);
    }
    [Fact]
    public void ProjectionUsesOriginalRedPropertyMetadataAndTypedKinds()
    {
        var root = new PropertyProjection().Project("Root", new gameAreaResource());
        var cooking = root.Children.Single(p => p.Name == "cookingPlatform");
        Assert.Equal(PropertyKind.Enum, cooking.Kind); Assert.Equal("root.cookingPlatform", cooking.Path);
        Assert.NotNull(cooking.Metadata); Assert.True(cooking.Metadata.Ordinal >= 0); Assert.NotEmpty(cooking.Metadata.RedType);
        Assert.Equal(nameof(CResource), cooking.Metadata.DeclaringType);
        Assert.False(cooking.Metadata.CanEdit);
        var array = root.Children.Single(p => p.Name == "cookedData"); Assert.Equal(PropertyKind.Array, array.Kind);
    }
    [Fact]
    public void ExtractedXpathComposerPreservesOriginalRules()
    {
        Assert.Equal("root", PropertyPath.Append(null, "", false));
        Assert.Equal("root.entries[0]", PropertyPath.Append("root.entries", "0", true));
        Assert.Equal("root.root", PropertyPath.Append("root.root", "", false));
    }
    [Fact]
    public void NavigationAndSearchUseBoundedSnapshotWithoutReparsing()
    {
        var root = new PropertyProjection().Project("Root", new gameAreaResource());
        var results = DocumentNavigation.Search(root.Children, "cooking", 10);
        Assert.Single(results); Assert.Same(results[0], DocumentNavigation.Find(root.Children, results[0].NodeId));
        Assert.Empty(DocumentNavigation.Search(root.Children, "absent", 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentNavigation.Search(root.Children, "", 1001));
    }
}
