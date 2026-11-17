using WolvenKit.Contracts;
using WolvenKit.Sandbox;
using System.Security.Cryptography;
using WolvenKit.Application;
using Xunit;
namespace WolvenKit.Tests;

public class WorkerIntegrationTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static string Worker => Environment.GetEnvironmentVariable("WK_TEST_WORKER") ?? throw new InvalidOperationException("Set WK_TEST_WORKER to the built worker DLL.");
    private static string Game => Environment.GetEnvironmentVariable("WK_GAME_ROOT") ?? throw new InvalidOperationException("Set WK_GAME_ROOT to archive/Mac for integration tests.");
    [Fact]
    public async Task ReadsNamedResourcesAndDifferentCr2wRootsWithoutWritingGameFiles()
    {
        var path = Path.Combine(Game, "content/basegame_2_mainmenu.archive"); var before = Fingerprint(path);
        await using var service = new WorkerClient(DeploymentValidator.CreateCurrent(Worker), SandboxPlatformFactory.CreateCurrent());
        var listing = await service.OpenAsync(path, CancellationToken.None);
        Assert.Equal(53, listing.Entries.Count);
        var area = listing.Entries.Single(e => e.Hash == 3455029899320304452UL);
        Assert.EndsWith("04_main_menu.areas", area.Name);
        var a = await service.ReadAsync(path, area.Hash, CancellationToken.None);
        Assert.Equal("gameAreaResource", a.RootType);
        Assert.Contains(a.Properties, p => p.Name == "cookingPlatform" && p.Value == "PLATFORM_Mac");
        var b = await service.ReadAsync(path, 16119896865554321166UL, CancellationToken.None);
        Assert.Equal("worldStreamingSector", b.RootType); Assert.True(b.BufferCount >= 2);
        Assert.Equal(before, Fingerprint(path));
    }
    [Fact]
    public async Task CancellationReapsWorkerAndNextRequestStartsFreshSession()
    {
        var path = Path.Combine(Game, "ep1/lang_en_text.archive"); await using var service = new WorkerClient(DeploymentValidator.CreateCurrent(Worker), SandboxPlatformFactory.CreateCurrent());
        using (var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100)))
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.OpenAsync(path, cancel.Token));
        var listing = await service.OpenAsync(path, CancellationToken.None); Assert.Equal(717, listing.Entries.Count);
        var doc = await service.ReadAsync(path, 15467194099957894677UL, CancellationToken.None);
        Assert.Equal("JsonResource", doc.RootType);
        Assert.Contains(Flatten(doc.Properties), p => p.Name == "femaleVariant" && p.Value == "[Pet]");
    }
    [Fact]
    public async Task WorkerRejectsBadArchiveAndDoesNotCrashCallingApplication()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "inputs", "bad.archive"); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, new byte[256]);
        await using var service = new WorkerClient(DeploymentValidator.CreateCurrent(Worker), SandboxPlatformFactory.CreateCurrent());
        await Assert.ThrowsAsync<InvalidDataException>(() => service.OpenAsync(path, CancellationToken.None));
    }
    [Fact]
    public async Task A01InstallationDiscoversRealArchivesAndReadsExplicitSource()
    {
        var path = Path.Combine(Game, "content/basegame_2_mainmenu.archive");
        var install = Directory.GetParent(Game)!.Parent!.FullName;
        var before = Fingerprint(path);
        await using var workspace = new ArchiveWorkspace(new WorkerClient(DeploymentValidator.CreateCurrent(Worker), SandboxPlatformFactory.CreateCurrent()));
        var sources = await workspace.AddInstallationAsync(install);
        var source = sources.Single(item => item.Path == path);
        Assert.Equal(ArchiveSourceKind.Base, source.Source);
        var page = await workspace.BrowseAsync(source.Id, new(Text: "h:3455029899320304452"));
        Assert.Equal(source.Id, Assert.Single(page.Entries).Archive.Id);
        Assert.Equal(before, Fingerprint(path));
    }

    [Fact]
    public async Task A02AdvancedSearchAndCancellationUseTheCurrentWorker()
    {
        var path = Path.Combine(Game, "content/basegame_2_mainmenu.archive");
        var deployment = DeploymentValidator.CreateCurrent(Worker);
        var launcher = new ObserveSearchResponseLauncher(SandboxPlatformFactory.CreateCurrent());
        await using var service = new WorkerClient(deployment, launcher);
        var page = await service.QueryAsync(path, new(Text: @"archive:content/basegame > r:\.areas$ > hash:3455029899320304452",
            SourcePath: "archive/Mac/content/basegame_2_mainmenu.archive"), CancellationToken.None);
        Assert.Equal(3455029899320304452UL, Assert.Single(page.Entries).Hash);
        using var cancel = new CancellationTokenSource();
        launcher.HoldNext = true;
        var pending = service.QueryAsync(Path.Combine(Game, "ep1/lang_en_text.archive"), new(Text: "regex:pet"), cancel.Token);
        await launcher.ResponseStarted.Task.WaitAsync(TimeSpan.FromSeconds(25));
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        var next = await service.QueryAsync(path, new(Text: "hash:3455029899320304452"), CancellationToken.None);
        Assert.Single(next.Entries);
    }

    [Fact]
    public async Task A03DocumentIdsExpireWithoutDiscardingHealthySessions()
    {
        var path = Path.Combine(Game, "content/basegame_2_mainmenu.archive");
        var other = Path.Combine(Game, "ep1/lang_en_text.archive");
        await using var client = new WorkerClient(DeploymentValidator.CreateCurrent(Worker), SandboxPlatformFactory.CreateCurrent());
        var token = CancellationToken.None;
        var original = await client.OpenDocumentAsync(path, 3455029899320304452UL, token);
        var second = await client.OpenDocumentAsync(path, 16119896865554321166UL, token);
        Assert.NotEqual(original.Id, second.Id);
        Assert.Empty(original.Summary.Properties);
        Assert.True(second.Summary.BufferCount > 0);
        Assert.All(original.Root.Nodes, node => Assert.Empty(node.Children));
        var first = await client.GetDocumentPageAsync(path, original.Id, "root", 0, 1, token);
        var next = await client.GetDocumentPageAsync(path, original.Id, "root", first.NextOffset!.Value, 1, token);
        Assert.NotEqual(first.Nodes[0].NodeId, next.Nodes[0].NodeId);
        var generation = client.SessionGeneration;
        await client.CloseDocumentAsync(path, original.Id, token);
        await Assert.ThrowsAsync<DocumentOperationRejectedException>(() =>
            client.GetDocumentPageAsync(path, original.Id, "root", 0, 1, token));
        Assert.Equal(generation, client.SessionGeneration);
        Assert.NotEmpty((await client.GetDocumentPageAsync(path, second.Id, "root", 0, 1, token)).Nodes);
        await client.QueryAsync(other, new(Limit: 1), token);
        var afterSwitch = client.SessionGeneration;
        await Assert.ThrowsAsync<DocumentOperationRejectedException>(() =>
            client.GetDocumentPageAsync(path, second.Id, "root", 0, 1, token));
        Assert.Equal(afterSwitch, client.SessionGeneration);
        var reloaded = await client.OpenDocumentAsync(path, 3455029899320304452UL, token);
        Assert.NotEqual(original.Id, reloaded.Id);
        Assert.Equal(original.Summary.RootType, reloaded.Summary.RootType);
        var open = new List<OpenedDocument> { reloaded };
        for (var index = 1; index < 8; index++)
            open.Add(await client.OpenDocumentAsync(path, 3455029899320304452UL, token));
        var fullGeneration = client.SessionGeneration;
        await Assert.ThrowsAsync<DocumentOperationRejectedException>(() =>
            client.OpenDocumentAsync(path, 3455029899320304452UL, token));
        Assert.Equal(fullGeneration, client.SessionGeneration);
        foreach (var page in open)
        {
            Assert.NotEmpty((await client.GetDocumentPageAsync(path, page.Id, "root", 0, 1, token)).Nodes);
            await client.CloseDocumentAsync(path, page.Id, token);
        }
        var afterClose = await client.OpenDocumentAsync(path, 3455029899320304452UL, token);
        Assert.NotEqual(reloaded.Id, afterClose.Id);
        Assert.Equal(fullGeneration, client.SessionGeneration);
    }

    [Fact]
    public async Task A05RealDependenciesUseBothDirectionsAndKeepArchiveIdentity()
    {
        var path = Path.Combine(Game, "content/basegame_2_mainmenu.archive");
        var before = Fingerprint(path);
        var pathCopy = Path.Combine(AppContext.BaseDirectory, "phase3a-a05", Guid.NewGuid().ToString(), Path.GetFileName(path));
        Directory.CreateDirectory(Path.GetDirectoryName(pathCopy)!);
        File.Copy(path, pathCopy);
        try
        {
            var indexing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var holdIndex = false;
            await using var worker = new WorkerClient(DeploymentValidator.CreateCurrent(Worker), SandboxPlatformFactory.CreateCurrent(),
                beforeResponse: async (_, request, token) =>
                {
                    if (!holdIndex || request.Operation != WorkerOperation.IndexDependencies) return;
                    indexing.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                });
            await using var workspace = new ArchiveWorkspace(worker);
            var first = await workspace.AddAsync(path);
            var second = await workspace.AddAsync(pathCopy);
            var index = await worker.IndexDependenciesAsync(path, CancellationToken.None);
            var listing = await worker.OpenAsync(path, CancellationToken.None);
            var hashes = listing.Entries.Select(item => item.Hash).ToHashSet();
            var edge = index.Rows.SelectMany(row => row.Targets.Where(hashes.Contains)
                .Select(target => (row.Source, Target: target))).FirstOrDefault();
            Assert.True(edge.Source != 0, $"Expected an in-archive dependency. Indexed {index.Scanned}/{index.Total} with {index.Rows.Count} nonempty rows. {index.Limitation}");
            var source = edge.Source;
            var hash = edge.Target;
            holdIndex = true;
            using (var cancellation = new CancellationTokenSource())
            {
                var pending = workspace.BrowseAsync(first.Id, new(Text: $"using:{hash}"), token: cancellation.Token);
                await indexing.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await cancellation.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            }
            holdIndex = false;
            var reverse = await workspace.BrowseAllAsync(new(Text: $"using:{hash} > h:{source}"));
            Assert.Equal(new[] { first.Id, second.Id }, reverse.Entries.Select(item => item.Archive.Id));
            Assert.Equal(index.Limitation is null ? DependencyAvailability.Complete : DependencyAvailability.Partial,
                reverse.Dependencies!.Availability);
            Assert.Equal("All connected archives", reverse.Dependencies.Scope);
            Assert.Equal(first.Id, (await workspace.ResolveAsync(source))?.Archive.Id);

            var selected = reverse.Entries[1];
            var doc = await workspace.OpenDocumentAsync(second.Id, selected.Entry);
            var tree = doc.Content;
            var imports = await worker.ReadDependenciesAsync(pathCopy, source, CancellationToken.None);
            Assert.Contains(imports.Entries, x => x.Hash == hash);
            var direct = await workspace.BrowseAllAsync(new(Text: $"used_by:{source} > h:{hash}"));
            Assert.Equal(new[] { first.Id, second.Id }, direct.Entries.Select(item => item.Archive.Id));
            if (imports.Entries.First(item => item.Hash == hash).Path is { } depotPath &&
                depotPath != hash.ToString())
            {
                var byPath = await workspace.BrowseAsync(first.Id, new(Text: $"using:{depotPath} > h:{source}"));
                Assert.Equal(source, Assert.Single(byPath.Entries).Entry.Hash);
            }
            Console.WriteLine($"A05 fixture: source={source}, target={hash}, indexed={index.Scanned}/{index.Total}, limit={index.Limitation}");
            var fromInspector = await workspace.BrowseDocumentDependenciesAsync(doc.Id, doc.TreeVersion, DependencyDirection.UsedBy);
            Assert.Contains(second.Name, fromInspector.Dependencies!.Detail);
            Assert.Same(tree, doc.Content);

            var missing = await workspace.BrowseAllAsync(new(Text: "used_by:18446744073709551614"));
            Assert.Equal(DependencyAvailability.NoData, missing.Dependencies!.Availability);
            Assert.Empty(missing.Entries);
            var absent = await workspace.BrowseAsync(first.Id, new(Text: "using:18446744073709551614"));
            Assert.Empty(absent.Entries);
            Assert.NotEqual(DependencyAvailability.NoData, absent.Dependencies!.Availability);
            Assert.Equal(before, Fingerprint(path));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(pathCopy)!, recursive: true);
        }
    }

    [Fact]
    public async Task A05SqliteGenerationUsesRealReaderAndSingleArchiveDoesNotResolveOutsideScope()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var path = Path.Combine(Game, "content/basegame_2_mainmenu.archive");
        var otherPath = Path.Combine(Game, "ep1/lang_en_text.archive");
        var root = Directory.CreateTempSubdirectory("wk-a05-sqlite-live-");
        try
        {
            var store = new WolvenKit.Relationships.RelationshipSnapshotStore(root.FullName, new byte[32]);
            var launches = 0;
            var dependencyCalls = 0;
            var reverseCalls = 0;
            var client = new WorkerClient(DeploymentValidator.CreateCurrent(Worker), SandboxPlatformFactory.CreateCurrent(), trace: line =>
            {
                if (line.StartsWith("start ", StringComparison.Ordinal)) launches++;
                if (line.StartsWith("request ", StringComparison.Ordinal) && line.Contains("op=ReadDependencies ", StringComparison.Ordinal))
                    dependencyCalls++;
                if (line.StartsWith("request ", StringComparison.Ordinal) && line.Contains("op=IndexDependencies ", StringComparison.Ordinal))
                    reverseCalls++;
            });
            await using var workspace = new ArchiveWorkspace(client, relationships: store);
            var sourceArchive = await workspace.AddAsync(path);
            var other = await workspace.AddAsync(otherPath);
            const ulong parent = 3297851158410536662UL;
            const ulong target = 17346902777860759867UL;
            var missing = await workspace.BrowseAsync(other.Id, new(Text: $"used_by:{parent}"));
            Assert.Equal(DependencyAvailability.NoData, missing.Dependencies!.Availability);
            Assert.Contains("source is missing", missing.Dependencies.Detail);
            var start = System.Diagnostics.Stopwatch.StartNew();
            var generated = await store.GenerateAsync(sourceArchive.Id, workspace.GenerateRelationshipsAsync, null, default);
            var generationMs = start.Elapsed.TotalMilliseconds;
            Assert.Equal(generated.Total, generated.Read);
            Assert.True(generated.Total > 1);
            var before = launches;
            var origin = RelationshipArchive.From(sourceArchive,
                $"wk-a05-live-imports-v3:{sourceArchive.Stamp}:{sourceArchive.Path}");
            using (var snapshot = Assert.IsAssignableFrom<IRelationshipSnapshot>(await store.OpenAsync(default)))
            {
                Assert.Contains(target, snapshot.Outgoing(origin, parent, default)!.Hashes);
                Assert.Contains(parent, snapshot.Incoming(origin, target, default)!.Hashes);
                Assert.Null(snapshot.Incoming(origin with { Version = "changed" }, target, default));
            }
            var found = await workspace.BrowseAsync(sourceArchive.Id, new(Text: $"using:{target} > h:{parent}"));
            Assert.Equal(parent, Assert.Single(found.Entries).Entry.Hash);
            Assert.Contains("Verified SQLite data", found.Dependencies!.Detail);
            var filesBefore = dependencyCalls;
            var warm = await workspace.BrowseAsync(sourceArchive.Id, new(Text: $"used_by:{parent} > h:{target}"));
            Assert.Equal(target, Assert.Single(warm.Entries).Entry.Hash);
            Assert.Contains("Verified SQLite data", warm.Dependencies!.Detail);
            var parentEntry = Assert.Single(found.Entries).Entry;
            var document = await workspace.OpenDocumentAsync(sourceArchive.Id, parentEntry);
            await workspace.BrowseDocumentDependenciesAsync(document.Id, document.TreeVersion, DependencyDirection.Using,
                scope: ArchiveBrowserScope.Archive, archiveId: sourceArchive.Id, liveOnly: true);
            var firstRetry = reverseCalls;
            await workspace.BrowseDocumentDependenciesAsync(document.Id, document.TreeVersion, DependencyDirection.Using,
                scope: ArchiveBrowserScope.Archive, archiveId: sourceArchive.Id, liveOnly: true);
            Assert.Equal(firstRetry + 1, reverseCalls);
            output.WriteLine($"A05 SQLite generated={generated.Read}/{generated.Total} incomplete={generated.Incomplete} " +
                $"generation_ms={generationMs:F1} additional_starts={launches-before} outgoing_worker_requests={dependencyCalls-filesBefore}");
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task A05PersistedUpdateOnlyReadsTheReplacedArchiveAfterReopening()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "phase3a-a05-incremental", Guid.NewGuid().ToString("N")));
        try
        {
            var first = Path.Combine(root.FullName, "first.archive");
            var second = Path.Combine(root.FullName, "second.archive");
            var original = Path.Combine(Game, "content/basegame_2_mainmenu.archive");
            File.Copy(original, first);
            File.Copy(original, second);
            var before = RelationshipArchive.LocalFileVersion(first);
            var storage = Path.Combine(root.FullName, "relationships");
            var store = new WolvenKit.Relationships.RelationshipSnapshotStore(storage, new byte[32]);
            await using (var workspace = new ArchiveWorkspace(
                new WorkerClient(DeploymentValidator.CreateCurrent(Worker), SandboxPlatformFactory.CreateCurrent()), relationships: store))
            {
                await workspace.AddAsync(first);
                await workspace.AddAsync(second);
                var built = await store.GenerateInstallationAsync(workspace.RelationshipSources, workspace.GenerateRelationshipsAsync, null, default);
                Assert.Equal(2, built.Built);
            }
            var replacement = Path.Combine(root.FullName, "replacement.archive");
            File.Copy(original, replacement);
            File.Move(replacement, first, overwrite: true);
            Assert.NotEqual(before, RelationshipArchive.LocalFileVersion(first));
            store = new(storage, new byte[32]);
            await using var reopened = new ArchiveWorkspace(
                new WorkerClient(DeploymentValidator.CreateCurrent(Worker), SandboxPlatformFactory.CreateCurrent()), relationships: store);
            var changed = await reopened.AddAsync(first);
            await reopened.AddAsync(second);
            var reads = new List<string>();
            var updated = await store.GenerateInstallationAsync(reopened.RelationshipSources,
                (id, begin, save, progress, token) =>
                {
                    reads.Add(id);
                    return reopened.GenerateRelationshipsAsync(id, begin, save, progress, token);
                }, null, default);
            Assert.Equal(1, updated.Built);
            Assert.Equal(1, updated.Reused);
            Assert.Equal([changed.Id], reads);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task A05RelationshipGenerationCancelRetainsPublishedOrigins()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var root = Directory.CreateTempSubdirectory("wk-a05-generation-cancel-");
        try
        {
            var store = new WolvenKit.Relationships.RelationshipSnapshotStore(root.FullName, new byte[32]);
            await store.PublishLocalAsync((database, _) =>
            {
                database.AddArchive("prior", "Base", "v1", true, [new(1, [2])]);
                return Task.CompletedTask;
            }, default);
            await using var workspace = new ArchiveWorkspace(
                new WorkerClient(DeploymentValidator.CreateCurrent(Worker), SandboxPlatformFactory.CreateCurrent()), relationships: store);
            var archive = await workspace.AddAsync(Path.Combine(Game, "content/basegame_2_mainmenu.archive"));
            using var cancel = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                store.GenerateAsync(archive.Id, workspace.GenerateRelationshipsAsync, (_, _) => cancel.Cancel(), cancel.Token));
            using var snapshot = (await store.OpenAsync(default))!;
            Assert.Equal([2UL], snapshot.Outgoing(new("prior", "Base", "v1"), 1, default)!.Hashes);
            Assert.Empty(root.GetFiles("*.stage"));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task A05RelationshipBatchesMatchLiveImportsAndSurviveWorkerSwitch()
    {
        var path = Path.Combine(Game, "content/basegame_2_mainmenu.archive");
        var other = Path.Combine(Game, "ep1/lang_en_text.archive");
        await using var worker = new WorkerClient(DeploymentValidator.CreateCurrent(Worker), SandboxPlatformFactory.CreateCurrent());
        var batch = await worker.ReadRelationshipBatchAsync(path, 0, default);
        Assert.Equal(0, batch.Offset);
        Assert.True(batch.NextOffset > 0);
        Assert.Equal(batch.NextOffset, batch.Rows.Count);
        foreach (var row in batch.Rows.Take(8))
        {
            var imports = await worker.ReadDependenciesAsync(path, row.Hash, default);
            Assert.Equal(imports.Partial, row.Incomplete);
            Assert.Equal(imports.Entries.Select(item => item.Hash).Order(), row.Targets.Order());
        }
        await worker.ReadCatalogPageAsync(other, 0, default);
        if (batch.NextOffset < batch.Total)
        {
            var next = await worker.ReadRelationshipBatchAsync(path, batch.NextOffset, default);
            Assert.Equal(batch.NextOffset, next.Offset);
            Assert.Equal(batch.Total, next.Total);
            Assert.DoesNotContain(next.Rows, row => batch.Rows.Any(previous => previous.Hash == row.Hash));
        }
    }

    [Fact]
    public async Task A05RelationshipGenerationRetriesAFailedBatchWithoutLosingOwners()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var path = Path.Combine(Game, "content/basegame_2_mainmenu.archive");
        var root = Directory.CreateTempSubdirectory("wk-a05-batch-retry-");
        try
        {
            var failed = false;
            var retriedOne = false;
            var client = new WorkerClient(DeploymentValidator.CreateCurrent(Worker), SandboxPlatformFactory.CreateCurrent(),
                beforeResponse: (_, request, _) =>
                {
                    if (request.Operation == WorkerOperation.ReadRelationshipBatch)
                    {
                        if (!failed)
                        {
                            failed = true;
                            throw new IOException("Fixture transport failure after sending a batch.");
                        }
                        retriedOne |= request.Limit == 1;
                    }
                    return Task.CompletedTask;
                });
            await using var workspace = new ArchiveWorkspace(client);
            var archive = await workspace.AddAsync(path);
            var store = new WolvenKit.Relationships.RelationshipSnapshotStore(root.FullName, new byte[32]);
            var result = await store.GenerateAsync(archive.Id, workspace.GenerateRelationshipsAsync, null, default);
            Assert.True(failed);
            Assert.True(retriedOne);
            Assert.Equal(archive.EntryCount, result.Read);
            using var snapshot = (await store.OpenAsync(default))!;
            var origin = RelationshipArchive.From(archive, $"wk-a05-live-imports-v3:{archive.Stamp}:{archive.Path}");
            Assert.Contains(3297851158410536662UL, snapshot.Incoming(origin, 17346902777860759867UL, default)!.Hashes);
        }
        finally { root.Delete(recursive: true); }
    }

    [A04ArchiveFact]
    public async Task A04SearchRevealsUnloadedPropertyAndRecoversAfterCancellation()
    {
        var path = Environment.GetEnvironmentVariable("WK_TEST_A04_ARCHIVE")
            ?? throw new InvalidOperationException("Set WK_TEST_A04_ARCHIVE to the synthetic phase3a-large.archive.");
        var before = Fingerprint(path);
        var requestSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holdSearch = false;
        var deployment = DeploymentValidator.CreateCurrent(Worker);
        var client = new WorkerClient(deployment, SandboxPlatformFactory.CreateCurrent(),
            beforeResponse: async (_, request, token) =>
            {
                if (!holdSearch || request.Operation != WorkerOperation.SearchDocument) return;
                requestSent.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            });
        await using var workspace = new ArchiveWorkspace(client);
        var archive = await workspace.AddAsync(path);
        var entries = await workspace.BrowseAsync(archive.Id, new(Text: "h:4635350985773666628"));
        var entry = Assert.Single(entries.Entries).Entry;
        var document = await workspace.OpenDocumentAsync(archive.Id, entry);
        var snapshot = document.Content!;
        var array = Assert.Single(snapshot.Properties, node => node.Name == "cookedData");
        Assert.StartsWith("page:0:", Assert.Single(array.Children).NodeId);

        var generation = client.SessionGeneration;
        var invalid = await workspace.SearchDocumentAsync(document.Id, document.TreeVersion, "  ");
        Assert.Equal(PropertySearchState.Error, invalid.State);
        Assert.Equal(generation, client.SessionGeneration);

        var search = await workspace.SearchDocumentAsync(document.Id, document.TreeVersion, "radius");
        Assert.True(search.State is PropertySearchState.Partial or PropertySearchState.Completed, search.Detail);
        var first = Assert.Single(search.Hits, node => node.Path == "root.cookedData[0].radius");
        var deep = Assert.Single(search.Hits, node => node.Path == "root.cookedData[120].radius");
        Assert.NotEqual(first.NodeId, deep.NodeId);
        Assert.Equal("root.cookedData:120.radius", deep.Metadata?.ReaderPath);
        Assert.StartsWith("page:0:", Assert.Single(array.Children).NodeId);
        Assert.All(search.Hits, hit => Assert.Empty(hit.Children));

        holdSearch = true;
        using (var cancel = new CancellationTokenSource())
        {
            var pending = workspace.SearchDocumentAsync(document.Id, document.TreeVersion, "radius", cancel.Token);
            await requestSent.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await cancel.CancelAsync();
            Assert.Equal(PropertySearchState.Canceled, (await pending).State);
        }
        holdSearch = false;
        var retried = await workspace.SearchDocumentAsync(document.Id, document.TreeVersion, "radius");
        Assert.Contains(retried.Hits, node => node.NodeId == deep.NodeId);
        Assert.True(client.SessionGeneration > generation);

        var selected = await workspace.RevealPropertyAsync(document.Id, document.TreeVersion, deep);
        Assert.Same(array, selected[0]);
        Assert.Same(array.Children[120], selected[1]);
        Assert.Equal(deep.NodeId, selected[^1].NodeId);
        Assert.Equal(deep.Metadata?.ReaderPath, selected[^1].Metadata?.ReaderPath);
        Assert.Same(snapshot, document.Content);

        await workspace.CloseDocumentAsync(document.Id);
        var reopened = await workspace.OpenDocumentAsync(archive.Id, entry);
        await Assert.ThrowsAsync<DocumentOperationRejectedException>(() =>
            workspace.RevealPropertyAsync(document.Id, document.TreeVersion, deep));
        Assert.NotEqual(document.Id, reopened.Id);
        Assert.Equal(before, Fingerprint(path));
    }

    [A04ArchiveFact]
    public async Task Stage3ExperimentMeasuresRehydrationAfterIndexingWithTwoOpenArchives()
    {
        var fixture = Environment.GetEnvironmentVariable("WK_TEST_A04_ARCHIVE")!;
        var gameArchive = Path.Combine(Game, "content/basegame_2_mainmenu.archive");
        var temporary = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "wk-stage3-experiment-" + Guid.NewGuid()));
        var catalog = Path.Combine(temporary.FullName, "archive/pc/content");
        Directory.CreateDirectory(catalog);
        File.Copy(Path.Combine(Game, "ep1/lang_en_text.archive"), Path.Combine(catalog, "basegame_probe.archive"));
        var launches = 0;
        try
        {
            var client = new WorkerClient(DeploymentValidator.CreateCurrent(Worker), SandboxPlatformFactory.CreateCurrent(),
                trace: line => { if (line.StartsWith("start ", StringComparison.Ordinal)) Interlocked.Increment(ref launches); });
            await using var workspace = new ArchiveWorkspace(client);
            var first = await workspace.AddAsync(gameArchive);
            var second = await workspace.AddAsync(fixture);
            await workspace.AddInstallationAsync(temporary.FullName);
            var gameEntry = Assert.Single((await workspace.BrowseReadyAsync(ArchiveBrowserScope.Archive,
                first.Id, new(Text: "h:3455029899320304452"))).Entries);
            var fixtureEntry = Assert.Single((await workspace.BrowseReadyAsync(ArchiveBrowserScope.Archive,
                second.Id, new(Text: "h:4635350985773666628"))).Entries);
            var gameDocument = await workspace.OpenDocumentAsync(gameEntry);
            var document = await workspace.OpenDocumentAsync(fixtureEntry);
            var snapshot = document.Content!;
            var gameSnapshot = gameDocument.Content!;
            var beforePause = launches;
            var paused = await workspace.IndexInstallationAsync();
            Assert.Equal(ArchiveReadState.Partial, paused.State);
            Assert.Equal(beforePause, launches);

            await workspace.ActivateAsync(gameDocument.Id);
            await workspace.ActivateAsync(document.Id);
            Assert.True(workspace.CanExpandDocument(document));
            var start = System.Diagnostics.Stopwatch.StartNew();
            var warm = await workspace.SearchDocumentAsync(document.Id, document.TreeVersion, "radius");
            var warmMs = start.Elapsed.TotalMilliseconds;
            Assert.Contains(warm.Hits, node => node.Path == "root.cookedData[120].radius");

            // Checkpoint 4 experiment only. The normal ViewModel never enables this.
            var resumed = await workspace.IndexInstallationAsync(pauseForDocuments: false);
            Assert.Equal(ArchiveReadState.Complete, resumed.State);
            Assert.False(workspace.CanExpandDocument(document));
            Assert.Equal(beforePause + 1, launches);
            await workspace.ActivateAsync(gameDocument.Id);
            Assert.Same(gameSnapshot, gameDocument.Content);
            await workspace.ActivateAsync(document.Id);
            Assert.Same(snapshot, document.Content);
            start.Restart();
            var rehydrated = await workspace.SearchDocumentAsync(document.Id, document.TreeVersion, "radius");
            var coldMs = start.Elapsed.TotalMilliseconds;
            var deep = Assert.Single(rehydrated.Hits, node => node.Path == "root.cookedData[120].radius");
            var selection = await workspace.RevealPropertyAsync(document.Id, document.TreeVersion, deep);
            Assert.Equal(deep.Path, selection[^1].Path);
            Assert.Same(snapshot, document.Content);
            Assert.Equal(beforePause + 2, launches);
            output.WriteLine($"Stage3 experiment warm_search_ms={warmMs:F1} after_switch_search_ms={coldMs:F1} extra_launches={launches - beforePause}");
        }
        finally { temporary.Delete(recursive: true); }
    }

    private sealed class A04ArchiveFactAttribute : FactAttribute
    {
        public A04ArchiveFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WK_TEST_A04_ARCHIVE")))
                Skip = "Set WK_TEST_A04_ARCHIVE to the synthetic phase3a-large.archive.";
        }
    }

    private sealed class ObserveSearchResponseLauncher(IWorkerSandboxLauncher inner) : IWorkerSandboxLauncher
    {
        internal bool HoldNext { get; set; }
        internal TaskCompletionSource ResponseStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async ValueTask<IWorkerSandboxSession> StartAsync(WorkerSandboxRequest request, CancellationToken token)
        {
            var session = await inner.StartAsync(request, token);
            if (!HoldNext) return session;
            HoldNext = false;
            return new ObservedSession(session, ResponseStarted);
        }
    }

    private sealed class ObservedSession(IWorkerSandboxSession inner, TaskCompletionSource started) : IWorkerSandboxSession
    {
        public SandboxSessionInfo Info => inner.Info;
        public Stream Input => inner.Input;
        public Stream Output { get; } = new HoldingRead(inner.Output, started);
        public Task<SandboxExit> Completion => inner.Completion;
        public Task<string> Diagnostics => inner.Diagnostics;
        public ValueTask<WorkerResourceUsage> ReadResourceUsageAsync(CancellationToken token) => inner.ReadResourceUsageAsync(token);
        public ValueTask TerminateAsync(CancellationToken token) => inner.TerminateAsync(token);
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private sealed class HoldingRead(Stream inner, TaskCompletionSource started) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            var count = await inner.ReadAsync(buffer, token);
            if (count == 0) return 0;
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return count;
        }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static IEnumerable<WolvenKit.Contracts.PropertyNode> Flatten(IEnumerable<WolvenKit.Contracts.PropertyNode> nodes) => nodes.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));
    private static string Fingerprint(string path) { using var f = File.OpenRead(path); return $"{File.GetLastWriteTimeUtc(path).Ticks}:{Convert.ToHexString(SHA256.HashData(f))}"; }
}
