using WolvenKit.Adapters;
using WolvenKit.Contracts;
using WolvenKit.Application;
using WolvenKit.RED4.Types;
using Xunit;
namespace WolvenKit.Tests;

public class DocumentModelTests
{
    [Fact]
    public void A04SearchesParsedPackageChunksAndKeepsReaderPaths()
    {
        var root = new DynamicBaseClass();
        var package = new WolvenKit.RED4.Archive.Buffer.RedPackage();
        var area = new gameCookedAreaData { Radius = 42 };
        package.Chunks.Add(area);
        root.AddDynamicProperty("package", typeof(DataBuffer));
        root.SetProperty("package", new DataBuffer { Data = package });
        var file = new WolvenKit.RED4.Archive.CR2W.CR2WFile { RootChunk = root };
        using var document = new LazyDocument(file, new("fixture", "DynamicBaseClass", [], [], 0, 0));

        var hit = Assert.Single(document.Search("radius").Hits);
        Assert.Equal("root.package[0].radius", hit.Path);
        Assert.Equal("root.package:0.radius", hit.Metadata?.ReaderPath);
        Assert.Equal((true, (IRedType?)area.Radius), file.GetFromXPath(hit.Metadata!.ReaderPath!));
        var chunks = Assert.Single(document.Page("root", 0, 100).Nodes);
        var chunk = Assert.Single(document.Page(chunks.NodeId, 0, 100).Nodes);
        Assert.Contains(document.Page(chunk.NodeId, 0, 100).Nodes, node => node.NodeId == hit.NodeId);
    }

    [Fact]
    public void A04NavigationUsesStructuralIdAndRejectsWrongBranchOrContinuation()
    {
        var first = new PropertyNode("radius", "Float", "3", [], NodeId: "root/0/0");
        var second = first with { NodeId = "root/1/0" };
        var marker = first with { NodeId = "page:0:root/1" };
        Assert.False(DocumentNavigation.TryGetChild([first], second.NodeId, 0, out _));
        Assert.False(DocumentNavigation.TryGetChild([marker], second.NodeId, 0, out _));
        Assert.True(DocumentNavigation.TryGetChild([second], second.NodeId, 0, out var actual));
        Assert.Same(second, actual);
    }

    [Fact]
    public void A04SearchMarksDepthLimitedResultsAsPartialEvenWithoutMatches()
    {
        var root = new DynamicBaseClass();
        var parent = root;
        for (var i = 0; i < 33; i++)
        {
            var child = new DynamicBaseClass();
            parent.AddDynamicProperty("next", typeof(CHandle<DynamicBaseClass>));
            parent.SetProperty("next", new CHandle<DynamicBaseClass>(child));
            parent = child;
        }
        using var document = new LazyDocument(
            new WolvenKit.RED4.Archive.CR2W.CR2WFile { RootChunk = root },
            new("fixture", "DynamicBaseClass", [], [], 0, 0));
        var result = document.Search("unreachable");
        Assert.Equal(PropertySearchState.Partial, result.State);
        Assert.Empty(result.Hits);
        Assert.Contains("depth", result.Detail);
    }

    [Fact]
    public void A04FindsUnloadedArrayEntriesWithDistinctStructuralIds()
    {
        var root = new gameAreaResource();
        for (var i = 0; i < 180; i++) root.CookedData.Add(new gameCookedAreaData());
        var file = new WolvenKit.RED4.Archive.CR2W.CR2WFile { RootChunk = root };
        using var document = new LazyDocument(file, new("fixture", "gameAreaResource", [], [], 0, 0));
        var result = document.Search("radius");
        var hit = Assert.Single(result.Hits, node => node.Path == "root.cookedData[120].radius");
        Assert.Equal("root.cookedData:120.radius", hit.Metadata?.ReaderPath);
        Assert.True(file.GetFromXPath(hit.Metadata!.ReaderPath!).Item1);
        Assert.Contains(result.Hits, node => node.Name == hit.Name && node.NodeId != hit.NodeId);
        Assert.Equal(PropertySearchState.Completed, result.State);
        Assert.Equal(PropertySearchState.Partial, document.Search("float").State);
        Assert.Equal(PropertySearchState.Completed, document.Search("no-such-property").State);
    }

    [Fact]
    public void A04FormatsRedValuesAndPreservesUnknownReferenceHash()
    {
        var projection = new PropertyProjection();
        const ulong hash = 18446744073709551614UL;
        var unresolved = projection.Project("ref", new CResourceReference<CMesh>((ResourcePath)hash));
        Assert.Equal("18446744073709551614", unresolved.Value);
        Assert.Equal(hash, unresolved.Metadata!.ReferenceHash);
        Assert.Equal("18446744073709551614.mesh", new PropertyProjection(_ => ".mesh")
            .Project("ref", new CResourceReference<CMesh>((ResourcePath)hash)).Value);
        Assert.Null(unresolved.Metadata.ReferencePath);
        Assert.Equal("null", projection.Project("empty", new CResourceReference<CMesh>(ResourcePath.Empty)).Value);
        Assert.Equal("null", projection.Project("handle", new CHandle<gameAreaResource>()).Value);
        Assert.Equal("gameAreaResource", projection.Project("handle",
            new CHandle<gameAreaResource>(new gameAreaResource())).Value);
        Assert.Equal("", projection.Project("array", new CArray<CInt32>()).Value);
        var array = new CArray<CInt32>();
        array.Add(1);
        Assert.Equal("[1]", projection.Project("array", array).Value);
        Assert.Equal("root", projection.Project("null", null).Metadata?.ReaderPath);
    }

    [Fact]
    public void A03LargeArrayPagesAndEmbeddedNodesDoNotProjectDescendants()
    {
        var root = new gameAreaResource();
        for (var i = 0; i < 517; i++) root.CookedData.Add(new gameCookedAreaData());
        var file = new WolvenKit.RED4.Archive.CR2W.CR2WFile { RootChunk = root };
        file.EmbeddedFiles.Add(new WolvenKit.RED4.Archive.CR2W.CR2WEmbedded
            { Content = new gameAreaResource(), FileName = "embedded/test.areas" });
        using var document = new LazyDocument(file, new("fixture", "gameAreaResource", [], [], 0, 0));
        var headers = document.Page("root", 0, 100);
        var array = headers.Nodes.Single(node => node.Name == "cookedData");
        Assert.Contains(headers.Nodes, node => node.Name.StartsWith("Embedded [0]", StringComparison.Ordinal));
        Assert.Equal(517, array.ChildCount);
        Assert.Empty(array.Children);
        var visited = new List<string>();
        int? offset = 0;
        while (offset is { } start)
        {
            var page = document.Page(array.NodeId, start, 200);
            visited.AddRange(page.Nodes.Select(node => node.Name));
            offset = page.NextOffset;
        }
        Assert.Equal(Enumerable.Range(0, 517).Select(index => $"[{index}]"), visited);
    }

    [Fact]
    public void A03DistinguishesSharedHandlesFromAncestorCycles()
    {
        var root = new DynamicBaseClass();
        var shared = new DynamicBaseClass();
        void Add(DynamicBaseClass owner, string name, DynamicBaseClass target)
        {
            owner.AddDynamicProperty(name, typeof(CHandle<DynamicBaseClass>));
            owner.SetProperty(name, new CHandle<DynamicBaseClass>(target));
        }
        Add(root, "left", shared);
        Add(root, "right", shared);
        Add(shared, "back", root);
        using var document = new LazyDocument(
            new WolvenKit.RED4.Archive.CR2W.CR2WFile { RootChunk = root },
            new("fixture", "DynamicBaseClass", [], [], 0, 0));
        var handles = document.Page("root", 0, 100).Nodes.Where(n => n.Kind == PropertyKind.Handle).ToArray();
        Assert.Equal(2, handles.Length);
        var search = document.Search("Cycle");
        Assert.Equal(PropertySearchState.Completed, search.State);
        Assert.Equal(2, search.Hits.Count);
        Assert.NotEqual(search.Hits[0].NodeId, search.Hits[1].NodeId);
        foreach (var handle in handles)
        {
            var target = Assert.Single(document.Page(handle.NodeId, 0, 100).Nodes);
            Assert.True(target.ChildCount > 0);
            var back = document.Page(target.NodeId, 0, 100).Nodes.Single(n => n.Name == "back");
            var cycle = Assert.Single(document.Page(back.NodeId, 0, 100).Nodes);
            Assert.Equal(0, cycle.ChildCount);
            Assert.Contains("Cycle", cycle.Value);
            Assert.Throws<InvalidDataException>(() => document.Page(cycle.NodeId, 0, 100));
        }
    }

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
