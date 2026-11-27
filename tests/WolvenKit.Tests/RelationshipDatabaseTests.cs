using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Relationships;
using Xunit;

namespace WolvenKit.Tests;

public sealed class RelationshipDatabaseTests : IDisposable
{
    private readonly DirectoryInfo temporary = Directory.CreateTempSubdirectory("wk-relations-");

    [Fact]
    public void IncomingPreservesOriginAndOutgoingUsesTheSignedBitPattern()
    {
        var path = Path.Combine(temporary.FullName, "fixture.db");
        using (var writer = RelationshipDatabase.Create(path))
        {
            writer.AddArchive("same.archive", "Base", "version-1", complete: true,
                [new(ulong.MaxValue, [ulong.MaxValue - 1, 7, 7])]);
            writer.AddArchive("same.archive", "EP1", "version-2", complete: false,
                [new(ulong.MaxValue, [8]), new(6, [ulong.MaxValue - 1])]);
        }
        using var database = RelationshipDatabase.Open(path);
        var incoming = database.Incoming(ulong.MaxValue - 1, 0, 1, default);
        Assert.Equal([new RelationshipOrigin("same.archive", "Base", ulong.MaxValue)], incoming.Rows);
        Assert.True(incoming.HasMore);
        Assert.Equal("EP1", Assert.Single(database.Incoming(ulong.MaxValue - 1, 1, 1, default).Rows).Source);
        Assert.Equal([7UL, ulong.MaxValue - 1], database.Outgoing("same.archive", "Base", ulong.MaxValue, default).Hashes);
        Assert.Equal([8UL], database.Outgoing("same.archive", "EP1", ulong.MaxValue, default).Hashes);
        Assert.True(database.Coverage("same.archive", "Base", "version-1").Complete);
        Assert.False(database.Coverage("same.archive", "Base", "different").Exact);
        Assert.False(database.Coverage("same.archive", "EP1", "version-2").Complete);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => database.Incoming(7, 0, 2, canceled.Token));
    }

    [Fact]
    public async Task PublishedLocalUpdateIsCumulativeAndCancellationRetainsPreviousSnapshot()
    {
        var store = new RelationshipSnapshotStore(temporary.FullName, new byte[32]);
        await store.PublishLocalAsync((database, _) =>
        {
            database.AddArchive("base.archive", "Base", "base-1", true, [new(42, [9])]);
            return Task.CompletedTask;
        }, default);
        await store.PublishLocalAsync((database, _) =>
        {
            database.AddArchive("exp.archive", "EP1", "exp-1", false, [new(42, [7]), new(11, [], true)]);
            return Task.CompletedTask;
        }, default);
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.PublishLocalAsync((database, _) =>
        {
            database.AddArchive("base.archive", "Base", "base-2", true, [new(42, [30])]);
            cancellation.Cancel();
            return Task.CompletedTask;
        }, cancellation.Token));
        using var snapshot = Assert.IsAssignableFrom<IRelationshipSnapshot>(await store.OpenAsync(default));
        Assert.Equal([9UL], snapshot.Outgoing(new("base.archive", "Base", "base-1"), 42, default)!.Hashes);
        Assert.Equal(RelationshipEvidence.Complete, snapshot.Outgoing(new("exp.archive", "EP1", "exp-1"), 42, default)!.Evidence);
        Assert.Equal(RelationshipEvidence.Verified, snapshot.Outgoing(new("exp.archive", "EP1", "exp-1"), 11, default)!.Evidence);
        Assert.Equal(RelationshipEvidence.Verified, snapshot.Incoming(new("exp.archive", "EP1", "exp-1"), 7, default)!.Evidence);
        Assert.Null(snapshot.Outgoing(new("base.archive", "Base", "base-2"), 42, default));
        Assert.Null(snapshot.Outgoing(new("base.archive", "LegacyMod", "base-1"), 42, default));
    }

    [Fact]
    public async Task AuthenticatedStoreRejectsWrongKeySidecarAndModifiedDatabase()
    {
        var store = new RelationshipSnapshotStore(temporary.FullName, new byte[32]);
        await store.PublishLocalAsync((database, _) =>
        {
            database.AddArchive("test.archive", "Base", "v1", true, [new(42, [9])]);
            return Task.CompletedTask;
        }, default);
        (await store.OpenAsync(default))!.Dispose();
        var other = new RelationshipSnapshotStore(temporary.FullName, Enumerable.Repeat((byte)1, 32).ToArray());
        Assert.Null(await other.OpenAsync(default));
        Assert.Contains("authentication", other.Status);
        var path = Assert.Single(temporary.GetFiles("*.db")).FullName;
        await File.WriteAllTextAsync(path + "-wal", "unexpected");
        Assert.Null(await store.OpenAsync(default));
        File.Delete(path + "-wal");
        using (var file = File.Open(path, FileMode.Append)) file.WriteByte(1);
        Assert.Null(await store.OpenAsync(default));
    }

    [Fact]
    public void LargeIncomingResultsArePagedAndAQueryCanBeCanceled()
    {
        var path = Path.Combine(temporary.FullName, "large.db");
        using (var writer = RelationshipDatabase.Create(path))
            writer.AddArchive("base.archive", "Base", "v1", true,
                Enumerable.Range(1, 34_684).Select(id => new RelationshipRow((ulong)id, [42])));
        using var reader = RelationshipDatabase.Open(path);
        var batch = reader.Incoming(42, 0, 32_000, default);
        Assert.Equal(32_000, batch.Rows.Count);
        Assert.True(batch.HasMore);
        var remaining = reader.Incoming(42, 32_000, 100, default);
        Assert.Equal(32_001UL, remaining.Rows[0].Hash);
        using var delay = new CancellationTokenSource();
        delay.CancelAfter(2);
        Assert.ThrowsAny<OperationCanceledException>(() => reader.Incoming(42, 0, 32_000, delay.Token));
        Assert.Single(reader.Incoming(42, 0, 1, default).Rows);
    }

    [Fact]
    public void LargeHostRelationshipFilterRetainsCatalogueOrderingAndWireLimit()
    {
        var entries = Enumerable.Range(1, 6_000).Select(id => new ResourceEntry((ulong)id, $"test/{id:D5}.mesh", 1, ".mesh"));
        var catalog = new CatalogIndex(entries);
        var hashes = Enumerable.Range(1, 5_000).Select(id => (ulong)id).ToArray();
        var query = new ArchiveQuery(Directory: "test", Extension: ".mesh", Offset: 4_990, Limit: 10, IncludeDirectories: false);
        var page = catalog.QueryRelationships(query, hashes, default);
        Assert.Equal(5_000, page.MatchCount);
        Assert.Equal(4991UL, page.Entries[0].Hash);
        Assert.Equal(5000UL, page.Entries[^1].Hash);
        Assert.Throws<ArgumentOutOfRangeException>(() => catalog.Query(query with { DependencyHashes = hashes }));
    }

    [PublishedRelationshipFact]
    public async Task RealPublishedDatabaseInstallsAndMarksHistoricalOrigins()
    {
        var source = Environment.GetEnvironmentVariable("WK_TEST_RESOURCES_DB")!;
        var store = new RelationshipSnapshotStore(temporary.FullName, new byte[32]);
        await store.ImportPublishedAsync(source, default);
        using var reader = Assert.IsAssignableFrom<IRelationshipSnapshot>(await store.OpenAsync(default));
        const ulong owner = 3297851158410536662UL;
        const ulong target = 17346902777860759867UL;
        var a = new RelationshipArchive("basegame_2_mainmenu.archive", "Base", "unknown-live-version");
        var b = new RelationshipArchive("ep1_2_gamedata.archive", "EP1", "unknown-live-version");
        Assert.Equal(RelationshipEvidence.Historical, reader.Incoming(a, target, default)!.Evidence);
        Assert.Contains(owner, reader.Incoming(a, target, default)!.Hashes);
        Assert.Contains(owner, reader.Incoming(b, target, default)!.Hashes);
        Assert.Equal([target], reader.Outgoing(a, owner, default)!.Hashes);
        Assert.Null(reader.Incoming(a with { Source = "RedMod" }, target, default));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ImportPublishedAsync(source, cancel.Token));
        using var reloaded = Assert.IsAssignableFrom<IRelationshipSnapshot>(await store.OpenAsync(default));
        Assert.Contains(owner, reloaded.Incoming(a, target, default)!.Hashes);
    }

    [Fact]
    public async Task InstallationUpdateReusesUnchangedOriginsAndRestoresPreviousProduct()
    {
        var store = new RelationshipSnapshotStore(temporary.FullName, new byte[32]);
        var sources = new[] { ("a", new RelationshipArchive("a", "Base", "v1")), ("b", new RelationshipArchive("b", "EP1", "v1")) };
        var calls = new List<string>();
        Task<ArchiveWorkspace.RelationshipGeneration> Read(string id, Action<RelationshipArchive> begin,
            Action<ulong, IReadOnlyList<ulong>, bool> save, Action<int, int>? progress, CancellationToken token)
        {
            calls.Add(id);
            begin(sources.Single(item => item.Item1 == id).Item2);
            save(id == "a" ? 1UL : 2UL, [42], false);
            return Task.FromResult(new ArchiveWorkspace.RelationshipGeneration(1, 1, 0));
        }
        var first = await store.GenerateInstallationAsync(() => sources, Read, null, default);
        Assert.Equal(2, first.Built);
        var again = await store.GenerateInstallationAsync(() => sources, Read, null, default);
        Assert.Equal(2, again.Reused);
        Assert.Equal(2, calls.Count);
        sources[1] = ("b", sources[1].Item2 with { Version = "v2" });
        var changed = await store.GenerateInstallationAsync(() => sources, Read, null, default);
        Assert.Equal(1, changed.Built);
        Assert.Equal(1, changed.Reused);
        Assert.Equal(new[] { "a", "b", "b" }, calls);
        using (var snapshot = (await store.OpenAsync(default))!)
        {
            Assert.Equal(RelationshipEvidence.Complete, snapshot.Incoming(sources[1].Item2, 42, default)!.Evidence);
            Assert.Null(snapshot.Incoming(sources[1].Item2 with { Version = "v1" }, 42, default));
        }
        await store.RestorePreviousAsync(default);
        using var restored = (await store.OpenAsync(default))!;
        Assert.Equal(RelationshipEvidence.Complete, restored.Incoming(sources[1].Item2 with { Version = "v1" }, 42, default)!.Evidence);
        Assert.Null(restored.Incoming(sources[1].Item2, 42, default));
    }

    [Fact]
    public async Task FailedRecoveryReportsTheProductAndCompletedCount()
    {
        var store = new RelationshipSnapshotStore(temporary.FullName, new byte[32]);
        for (var version = 1; version <= 2; version++)
            await store.PublishLocalAsync((database, _) =>
            {
                database.AddArchive("origin", "Base", "v" + version, true, [new(1, [2])]);
                return Task.CompletedTask;
            }, default);
        using var manifest = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(temporary.FullName, "live.previous.json")));
        var previous = Path.Combine(temporary.FullName, manifest.RootElement.GetProperty("Id").GetString() + ".db");
        using (var file = File.Open(previous, FileMode.Append)) file.WriteByte(1);
        var error = await Assert.ThrowsAsync<IOException>(() => store.RestorePreviousAsync(default));
        Assert.Contains("Restored 0", error.Message);
        Assert.Contains("live", error.Message);
        using var current = (await store.OpenAsync(default))!;
        Assert.Equal([2UL], current.Outgoing(new("origin", "Base", "v2"), 1, default)!.Hashes);
    }

    [Fact]
    public async Task RebuildingADamagedProductPreservesEvidenceAndTheHealthyRecoveryVersion()
    {
        var store = new RelationshipSnapshotStore(temporary.FullName, new byte[32]);
        async Task Publish(string name) => await store.PublishLocalAsync((database, _) =>
        {
            database.AddArchive(name, "Base", "v1", true, [new(1, [2])]);
            return Task.CompletedTask;
        }, default);
        await Publish("prior");
        await Publish("damaged");
        var manifest = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(temporary.FullName, "live.json")));
        var damaged = Path.Combine(temporary.FullName, manifest.RootElement.GetProperty("Id").GetString() + ".db");
        using (var file = File.Open(damaged, FileMode.Append)) file.WriteByte(1);
        await Publish("rebuilt");
        Assert.True(File.Exists(damaged));
        Assert.Single(temporary.GetFiles("live.json.rejected-*"));
        Assert.Contains("Recovery manifest", store.RecoveryNotice);
        using (var snapshot = (await store.OpenAsync(default))!)
            Assert.Equal([2UL], snapshot.Outgoing(new("rebuilt", "Base", "v1"), 1, default)!.Hashes);
        await store.RestorePreviousAsync(default);
        using var prior = (await store.OpenAsync(default))!;
        Assert.Equal([2UL], prior.Outgoing(new("prior", "Base", "v1"), 1, default)!.Hashes);
    }

    [Fact]
    public async Task ANewPublicationRepairsADamagedManifestWithoutRemovingIt()
    {
        var store = new RelationshipSnapshotStore(temporary.FullName, new byte[32]);
        await File.WriteAllTextAsync(Path.Combine(temporary.FullName, "live.json"), "{ damaged");
        await store.PublishLocalAsync((database, _) =>
        {
            database.AddArchive("a", "Base", "v1", true, [new(1, [2])]);
            return Task.CompletedTask;
        }, default);
        Assert.Single(temporary.GetFiles("live.json.rejected-*"));
        using var snapshot = (await store.OpenAsync(default))!;
        Assert.Equal([2UL], snapshot.Outgoing(new("a", "Base", "v1"), 1, default)!.Hashes);
    }

    [Fact]
    public void ModOriginsWithTheSameLeafNameRemainDistinct()
    {
        var first = RelationshipArchive.From(new("a", "/one/mod.archive", "mod", 0, "v1", ArchiveSourceKind.LegacyMod), "v1");
        var second = RelationshipArchive.From(new("b", "/two/mod.archive", "mod", 0, "v1", ArchiveSourceKind.LegacyMod), "v1");
        Assert.NotEqual(first.Name, second.Name);
        Assert.Equal(first.Source, second.Source);
    }

    [ResourcesKarkFact]
    public async Task FullResourcesZipDecodesAndPreparesWithoutExternalUtility()
    {
        var codec = Environment.GetEnvironmentVariable("WK_TEST_RESOURCES_CODEC")!;
        var source = Environment.GetEnvironmentVariable("WK_TEST_RESOURCES_ZIP")!;
        var store = new RelationshipSnapshotStore(temporary.FullName, new byte[32]);
        var mesh = new RelationshipArchive("basegame_4_appearance.archive", "Base", null);
        var progress = new List<string>();
        var transport = new ResourcesTransport(source);
        using var client = new HttpClient(transport);
        Assert.Null(await store.QueryPublishedAsync(mesh, 2671184550619933470UL, DependencyDirection.Using, default));
        await store.InstallResourcesAsync(client, new ResourcesKarkDecoder(codec), progress.Add, default);
        transport.Offline = true;
        var cached = await store.DownloadPublishedAsync(client, default);
        Assert.True(File.Exists(cached));
        Assert.Equal(1, transport.Calls);
        Assert.Contains(progress, text => text.Contains("Decoding", StringComparison.Ordinal));
        using var snapshot = Assert.IsAssignableFrom<IRelationshipSnapshot>(await store.OpenAsync(default));
        Assert.Contains(3297851158410536662UL, snapshot.Incoming(
            new RelationshipArchive("basegame_2_mainmenu.archive", "Base", null), 17346902777860759867UL, default)!.Hashes);
        var outgoing = Assert.IsType<PublishedRelationshipResult>(
            await store.QueryPublishedAsync(mesh, 2671184550619933470UL, DependencyDirection.UsedBy, default));
        Assert.Equal([4250160790755555453UL], outgoing.Hashes);
        Assert.False(outgoing.HasMore);
        var incoming = (await store.QueryPublishedAsync(mesh, 2671184550619933470UL, DependencyDirection.Using, default))!;
        Assert.Equal(5, incoming.Hashes.Count);
        Assert.False(incoming.HasMore);
        var shared = (await store.QueryPublishedAsync(mesh, 17346902777860759867UL, DependencyDirection.Using, default))!;
        Assert.Equal(2, shared.Hashes.Count);
        var hot = (await store.QueryPublishedAsync(mesh, 12170793212650619943UL, DependencyDirection.Using, default))!;
        Assert.Equal(31_342, hot.Hashes.Count);
        Assert.False(hot.HasMore);
        var empty = (await store.QueryPublishedAsync(mesh with { Source = "LegacyMod" }, 2671184550619933470UL, DependencyDirection.UsedBy, default))!;
        Assert.Empty(empty.Hashes);
        Assert.False(empty.HasMore);

        var reopened = new RelationshipSnapshotStore(temporary.FullName, new byte[32]);
        Assert.Equal(outgoing.Hashes, (await reopened.QueryPublishedAsync(mesh, 2671184550619933470UL, DependencyDirection.UsedBy, default))!.Hashes);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            reopened.QueryPublishedAsync(mesh, 2671184550619933470UL, DependencyDirection.Using, canceled.Token));
        var wrongKey = new RelationshipSnapshotStore(temporary.FullName, Enumerable.Repeat((byte)1, 32).ToArray());
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            wrongKey.QueryPublishedAsync(mesh, 2671184550619933470UL, DependencyDirection.Using, default));
        Assert.Empty(temporary.GetFiles("*.raw"));
        Assert.Empty(temporary.GetFiles("*.kark"));
        var invalid = Path.Combine(temporary.FullName, "invalid.kark");
        await File.WriteAllBytesAsync(invalid, "KARK"u8.ToArray());
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportResourceFileAsync(invalid, new(codec), null, default));
        using var retained = Assert.IsAssignableFrom<IRelationshipSnapshot>(await store.OpenAsync(default));
        Assert.NotNull(retained.Incoming(new("basegame_2_mainmenu.archive", "Base", null), 17346902777860759867UL, default));
    }

    private sealed class ResourcesTransport(string zip) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public bool Offline { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            if (Offline) throw new HttpRequestException("Fixture is offline.");
            token.ThrowIfCancellationRequested();
            Assert.Equal("https://github.com/WolvenKit/Wolvenkit-Resources/releases/download/2.3.0/resourcesV2-2.3.0.zip",
                request.RequestUri!.AbsoluteUri);
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StreamContent(File.OpenRead(zip))
            };
            response.Content.Headers.ContentLength = new FileInfo(zip).Length;
            return Task.FromResult(response);
        }
    }

    private sealed class ResourcesKarkFactAttribute : FactAttribute
    {
        public ResourcesKarkFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("WK_TEST_RESOURCES_ZIP") is null ||
                Environment.GetEnvironmentVariable("WK_TEST_RESOURCES_CODEC") is null)
                Skip = "Set WK_TEST_RESOURCES_ZIP and WK_TEST_RESOURCES_CODEC for the real native Resources import.";
        }
    }

    private sealed class PublishedRelationshipFactAttribute : FactAttribute
    {
        public PublishedRelationshipFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("WK_TEST_RESOURCES_DB") is null)
                Skip = "Set WK_TEST_RESOURCES_DB to the verified original decoded Resources 2.3.0 red.db.";
        }
    }

    public void Dispose() => temporary.Delete(recursive: true);
}
