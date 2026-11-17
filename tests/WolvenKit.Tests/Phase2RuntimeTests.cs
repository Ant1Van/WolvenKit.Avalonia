using WolvenKit.Sandbox;
using WolvenKit.Application;
using WolvenKit.Contracts;
using Xunit;
namespace WolvenKit.Tests;

public class Phase2RuntimeTests
{
    [Fact]
    public async Task ResolvedInlineBuffersAreIncludedInDocumentMetadata()
    {
        var worker = Environment.GetEnvironmentVariable("WK_TEST_WORKER")!; var game = Environment.GetEnvironmentVariable("WK_GAME_ROOT")!;
        await using var service = new WorkerClient(DeploymentValidator.CreateCurrent(worker), SandboxPlatformFactory.CreateCurrent());
        var path = Path.Combine(game, "content/basegame_2_mainmenu.archive"); await service.QueryAsync(path, new(Limit: 1), CancellationToken.None);
        var doc = await service.ReadAsync(path, 16119896865554321166UL, CancellationToken.None);
        Assert.True(doc.Metadata!.Buffers.Count > 0, $"Resolved buffer count={doc.BufferCount}; header metadata buffers={doc.Metadata.Buffers.Count}; imports={doc.Metadata.Imports.Count}");
    }
    [Fact]
    public async Task OriginalTwoArchiveCatalogsAndTypedDocumentsWorkWithinUnchangedSandbox()
    {
        var worker = Environment.GetEnvironmentVariable("WK_TEST_WORKER") ?? throw new InvalidOperationException("WK_TEST_WORKER required");
        var game = Environment.GetEnvironmentVariable("WK_GAME_ROOT") ?? throw new InvalidOperationException("WK_GAME_ROOT required");
        await using var workspace = new ArchiveWorkspace(new WorkerClient(DeploymentValidator.CreateCurrent(worker), SandboxPlatformFactory.CreateCurrent()));
        var a = await workspace.AddAsync(Path.Combine(game, "content/basegame_2_mainmenu.archive"));
        var b = await workspace.AddAsync(Path.Combine(game, "ep1/lang_en_text.archive"));
        Assert.Equal(53, a.EntryCount); Assert.Equal(717, b.EntryCount);
        var all = await workspace.BrowseAllAsync(new(Limit: 20)); Assert.Equal(770, all.MatchCount); Assert.Equal(20, all.Entries.Count);
        var areaPage = await workspace.BrowseAsync(a.Id, new(Text: "h:3455029899320304452")); var area = Assert.Single(areaPage.Entries);
        Assert.EndsWith("04_main_menu.areas", area.Entry.Name);
        var one = await workspace.OpenDocumentAsync(a.Id, area.Entry);
        Assert.Equal("gameAreaResource", one.Content!.RootType); Assert.True(one.Content.Metadata!.VerifiedNavigationPaths > 0);
        var jsonPage = await workspace.BrowseAsync(b.Id, new(Text: "h:15467194099957894677"));
        var two = await workspace.OpenDocumentAsync(b.Id, Assert.Single(jsonPage.Entries).Entry);
        Assert.Equal("JsonResource", two.Content!.RootType);
        var pet = Assert.Single(DocumentNavigation.Search(two.Content.Properties, "[Pet]"));
        Assert.Equal(PropertyKind.Scalar, pet.Kind); Assert.Contains("[0]", pet.Path); Assert.Contains(":0", pet.Metadata!.ReaderPath);
        Assert.True(two.Content.Metadata!.VerifiedNavigationPaths > 0);
        var typed = await workspace.BrowseAsync(b.Id, new(), "JsonResource"); Assert.Single(typed.Entries);
        var sectorPage = await workspace.BrowseAsync(a.Id, new(Text: "h:16119896865554321166"));
        var sector = await workspace.OpenDocumentAsync(a.Id, Assert.Single(sectorPage.Entries).Entry);
        Assert.Equal("worldStreamingSector", sector.Content!.RootType); Assert.NotEmpty(sector.Content.Metadata!.Buffers);
        Assert.Equal(19, sector.Content.ImportCount);
        Assert.Equal(19, sector.Content.Metadata.UnsetReferenceCount);
        Assert.Equal(0, sector.Content.Metadata.HeaderImportCount);
        Assert.Empty(sector.Content.Metadata.Imports);
        Assert.Contains("worldStreamingSector", sector.Content.Metadata.ClassHierarchy);
        Assert.Equal(3, workspace.Documents.Count);
        await workspace.RemoveAsync(a.Id); Assert.Single(workspace.Documents); Assert.Null(one.Content); Assert.Null(sector.Content);
        Assert.Single(workspace.Archives);
    }
}
