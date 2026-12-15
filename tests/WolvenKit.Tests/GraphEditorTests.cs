using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.Factories;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.GraphEditor;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Codec;
using WolvenKit.Common;
using WolvenKit.Common.Services;
using WolvenKit.Desktop;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.CR2W;
using Xunit;

namespace WolvenKit.Tests;

[Collection("GenericHost")]
public sealed class GraphEditorTests
{
    [Fact]
    public void GraphServices_ResolveFromGenericHostDi()
    {
        using var host = GenericHost.CreateHostBuilder([]).Build();
        Assert.NotNull(host.Services.GetRequiredService<INodeWrapperFactory>());
        Assert.NotNull(host.Services.GetRequiredService<INodeSelectionService>());
        Assert.NotNull(host.Services.GetRequiredService<NodePropertiesSelectionService>());
        Assert.NotNull(host.Services.GetRequiredService<IConverterCacheService>());
        Assert.NotNull(host.Services.GetRequiredService<TimelineService>());
        Assert.NotNull(host.Services.GetRequiredService<RedTypeTemplateService>());
    }

    [Fact]
    public async Task RealSteamQuestSceneAndBehavior_BuildGraphsAndArrangeNodes()
    {
        var steamArchives = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", "Steam", "steamapps", "common",
            "Cyberpunk 2077", "archive", "Mac");
        if (!Directory.Exists(steamArchives))
            return;

        var gamedataArchive = Path.Combine(steamArchives, "content", "basegame_4_gamedata.archive");
        if (!File.Exists(gamedataArchive))
            return;

        NativeCodecBackendFactory.CreateCurrent().EnsureInstalled();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var hashService = host.Services.GetRequiredService<IHashService>();
        if (hashService is HashServiceExt ext)
            ext.Load();

        var archiveManager = host.Services.GetRequiredService<IArchiveManager>();
        var parser = host.Services.GetRequiredService<Red4ParserService>();
        var docFactory = host.Services.GetRequiredService<IDocumentViewmodelFactory>();
        var appVm = host.Services.GetRequiredService<AppViewModel>();

        archiveManager.LoadArchive(gamedataArchive);

        var allFiles = archiveManager.Archives.Items
            .SelectMany(a => a.Files.Values)
            .OfType<FileEntry>()
            .ToList();

        // 1. Real .questphase -> QuestPhaseGraphViewModel
        var questEntry = allFiles.FirstOrDefault(f =>
            f.Extension.Equals(".questphase", StringComparison.OrdinalIgnoreCase) && f.Size > 2048 && f.Size < 256 * 1024);
        Assert.NotNull(questEntry);
        {
            await using var ms = new MemoryStream();
            await questEntry.ExtractAsync(ms);
            ms.Position = 0;
            Assert.True(parser.TryReadRed4File(ms, out var cr2w));

            var doc = docFactory.RedDocumentViewModel(cr2w!, questEntry.FileName, appVm, isReadOnly: true);
            var questTab = doc.TabItemViewModels.OfType<QuestPhaseGraphViewModel>().FirstOrDefault();
            Assert.NotNull(questTab);
            Assert.NotNull(questTab.MainGraph);
            Assert.Equal(RedGraphType.Quest, questTab.MainGraph.GraphType);
            Assert.NotEmpty(questTab.MainGraph.Nodes);
            var bounds = questTab.MainGraph.ArrangeNodes();
            Assert.True(bounds.Width >= 0 && bounds.Height >= 0);

            // Verify live graph editing mutations: Create, Duplicate, Connect, Disconnect, Comment, Remove
            var g = questTab.MainGraph;
            var initialNodes = g.Nodes.Count;
            var nodeTypes = g.GetQuestNodeTypes();
            Assert.NotEmpty(nodeTypes);
            var pauseType = nodeTypes.First(t => t.Name == "questPauseConditionNodeDefinition" || t.Name == "questLogicalAndNodeDefinition");

            var createdId = g.CreateQuestNode(pauseType, new Avalonia.Point(100, 100));
            var createdNode = Assert.Single(g.Nodes, n => n.UniqueId == createdId);
            Assert.Equal(initialNodes + 1, g.Nodes.Count);

            var beforeDup = new HashSet<uint>(g.Nodes.Select(n => n.UniqueId));
            g.DuplicateNode(createdNode);
            var dupNode = Assert.Single(g.Nodes, n => !beforeDup.Contains(n.UniqueId));
            Assert.Equal(initialNodes + 2, g.Nodes.Count);

            if (createdNode.Output.Count > 0 && dupNode.Input.Count > 0)
            {
                var connsBefore = g.Connections.Count;
                g.PendingConnection.Source = createdNode.Output[0];
                g.PendingConnection.Target = dupNode.Input[0];
                g.Connect();
                Assert.True(g.Connections.Count > connsBefore);

                g.DisconnectCommand.Execute(createdNode.Output[0]);
                Assert.Equal(connsBefore, g.Connections.Count);
            }

            var comment = g.AddComment(new Avalonia.Point(50, 50), new object[] { createdNode });
            Assert.Contains(comment, g.Comments);
            g.RemoveCommentCommand.Execute(comment);
            Assert.DoesNotContain(comment, g.Comments);

            g.RemoveNode(dupNode);
            g.RemoveNode(createdNode);
            Assert.Equal(initialNodes, g.Nodes.Count);
        }

        // 2. Real .scene -> SceneGraphViewModel
        var sceneEntry = allFiles.FirstOrDefault(f =>
            f.Extension.Equals(".scene", StringComparison.OrdinalIgnoreCase) && f.Size > 2048 && f.Size < 256 * 1024);
        Assert.NotNull(sceneEntry);
        {
            await using var ms = new MemoryStream();
            await sceneEntry.ExtractAsync(ms);
            ms.Position = 0;
            Assert.True(parser.TryReadRed4File(ms, out var cr2w));

            var doc = docFactory.RedDocumentViewModel(cr2w!, sceneEntry.FileName, appVm, isReadOnly: true);
            var sceneTab = doc.TabItemViewModels.OfType<SceneGraphViewModel>().FirstOrDefault();
            Assert.NotNull(sceneTab);
            Assert.NotNull(sceneTab.MainGraph);
            Assert.Equal(RedGraphType.Scene, sceneTab.MainGraph.GraphType);
            Assert.NotEmpty(sceneTab.MainGraph.Nodes);
            var bounds = sceneTab.MainGraph.ArrangeNodes();
            Assert.True(bounds.Width >= 0 && bounds.Height >= 0);
        }

        // 3. Real .behavior -> BehaviorGraphViewModel
        var behaviorEntry = allFiles.FirstOrDefault(f =>
            f.Extension.Equals(".behavior", StringComparison.OrdinalIgnoreCase) && f.Size > 1024 && f.Size < 256 * 1024);
        if (behaviorEntry is not null)
        {
            await using var ms = new MemoryStream();
            await behaviorEntry.ExtractAsync(ms);
            ms.Position = 0;
            Assert.True(parser.TryReadRed4File(ms, out var cr2w));

            var doc = docFactory.RedDocumentViewModel(cr2w!, behaviorEntry.FileName, appVm, isReadOnly: true);
            var behaviorTab = doc.TabItemViewModels.OfType<BehaviorGraphViewModel>().FirstOrDefault();
            Assert.NotNull(behaviorTab);
            Assert.NotNull(behaviorTab.MainGraph);
            Assert.Equal(RedGraphType.Behavior, behaviorTab.MainGraph.GraphType);
            Assert.NotEmpty(behaviorTab.MainGraph.Nodes);
            var bounds = behaviorTab.MainGraph.ArrangeNodes();
            Assert.True(bounds.Width >= 0 && bounds.Height >= 0);
        }
    }
}
