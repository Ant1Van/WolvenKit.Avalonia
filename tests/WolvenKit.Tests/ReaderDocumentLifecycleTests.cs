using DynamicData;
using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.Factories;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Common;
using WolvenKit.Desktop;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Types;
using Xunit;

namespace WolvenKit.Tests;

[Collection(ReaderTestProfile.CollectionName)]
public sealed class ReaderDocumentLifecycleTests
{
    private const ulong DepotHash = 7339834297750940952UL;

    [Fact]
    public void PopulateItemsRetainsTheRootAndRecreatesDataTabsInEmbeddedFileOrder()
    {
        using var profile = new ReaderTestProfile();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var shell = host.Services.GetRequiredService<AppViewModel>();
        var factory = host.Services.GetRequiredService<IDocumentViewmodelFactory>();
        var root = new worldStreamingBlock();
        var first = new gameAreaResource();
        var second = new entEntityTemplate();
        using var file = new CR2WFile
        {
            RootChunk = root,
            EmbeddedFiles =
            {
                new CR2WEmbedded { FileName = "first.area", Content = first },
                new CR2WEmbedded { FileName = "second.ent", Content = second }
            }
        };

        using var document = factory.RedDocumentViewModel(file, "example.streamingblock", shell, true);

        Assert.Same(file, document.Cr2wFile);
        var tabs = document.TabItemViewModels.Cast<RDTDataViewModel>().ToArray();
        Assert.Equal(new IRedType[] { root, first, second }, tabs.Select(tab => tab.GetData()));
        Assert.All(tabs.Skip(1), tab => Assert.True(tab.IsEmbeddedFile));
        Assert.Equal(new[] { "first.area", "second.ent" }, tabs.Skip(1).Select(tab => tab.FilePath));
        Assert.Same(tabs[0], document.SelectedTabItemViewModel);
        Assert.Same(root, tabs[0].GetRootChunk()?.ResolvedData);

        document.PopulateItems(keepRootTab: true);

        Assert.Same(tabs[0], document.GetMainFile());
        Assert.Same(tabs[0], document.SelectedTabItemViewModel);
        Assert.NotSame(tabs[1], document.TabItemViewModels[1]);
        Assert.Same(first, Assert.IsType<RDTDataViewModel>(document.TabItemViewModels[1]).GetData());
    }

    [Fact]
    public async Task OpensTwoArchiveEntriesThroughTheOriginalShellAndKeepsTheirTypedGraphs()
    {
        using var profile = new ReaderTestProfile();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var shell = host.Services.GetRequiredService<AppViewModel>();
        var manager = host.Services.GetRequiredService<IArchiveManager>();
        var firstPath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "windows-smoke.archive");
        var directory = Directory.CreateTempSubdirectory("wk-documents-");
        var secondPath = Path.Combine(directory.FullName, "second.archive");
        File.Copy(firstPath, secondPath);
        try
        {
            manager.LoadArchive(firstPath, EArchiveSource.Base);
            manager.LoadArchive(secondPath, EArchiveSource.Mod);
            var firstEntry = Assert.IsType<FileEntry>(manager.Archives.Lookup(firstPath).Value.Files[DepotHash]);
            var secondEntry = Assert.IsType<FileEntry>(manager.Archives.Lookup(secondPath).Value.Files[DepotHash]);

            await shell.OpenRedFileCommand.ExecuteAsync(firstEntry);
            var first = Assert.IsType<RedDocumentViewModel>(shell.ActiveDocument);
            var firstRoot = Assert.IsType<RDTDataViewModel>(first.GetMainFile()).GetRootChunk()!;
            await shell.OpenRedFileCommand.ExecuteAsync(secondEntry);
            var second = Assert.IsType<RedDocumentViewModel>(shell.ActiveDocument);
            Assert.NotSame(first.Cr2wFile, second.Cr2wFile);
            Assert.Equal(2, shell.DockedViews.Count);

            shell.ActiveDocument = first;
            Assert.Same(firstRoot, Assert.IsType<RDTDataViewModel>(first.GetMainFile()).GetRootChunk());
            Assert.IsType<gameAreaResource>(firstRoot.ResolvedData);
            firstRoot.CalculateProperties();
            Assert.NotEmpty(firstRoot.Properties);
            Assert.All(firstRoot.Properties, property => Assert.Same(firstRoot, property.Parent));

            var child = firstRoot.Properties.First(node => node.ResolvedData is not (RedDummy or CName));
            Assert.Same(child, firstRoot.GetPropertyChild(child.Name));
            var firstTab = Assert.IsType<RDTDataViewModel>(first.GetMainFile());
            firstTab.OnSearchChanged(child.PropertyType.Name);
            Assert.False(child.IsHiddenBySearch);
            firstTab.ScrollToNode(child);
            Assert.Same(child, firstTab.SelectedChunk);

            shell.CloseFile(first);
            Assert.DoesNotContain(first, shell.DockedViews);
            Assert.Contains(second, shell.DockedViews);
            await shell.OpenRedFileCommand.ExecuteAsync(firstEntry);
            Assert.NotSame(first, shell.ActiveDocument);
        }
        finally
        {
            foreach (var document in shell.DockedViews.OfType<IDocumentViewModel>().ToArray())
                shell.CloseFile(document);
            foreach (var archive in manager.Archives.Items.OfType<Archive>())
                archive.Dispose();
            directory.Delete(recursive: true);
        }
    }
}
