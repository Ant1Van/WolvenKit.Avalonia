using System.Security.Cryptography;
using WolvenKit.Application;
using Xunit;
namespace WolvenKit.Tests;

public class WorkerIntegrationTests
{
    private static string Worker => Environment.GetEnvironmentVariable("WK_TEST_WORKER") ?? throw new InvalidOperationException("Set WK_TEST_WORKER to the built worker DLL.");
    private static string Game => Environment.GetEnvironmentVariable("WK_GAME_ROOT") ?? throw new InvalidOperationException("Set WK_GAME_ROOT to archive/Mac for integration tests.");
    [Fact]
    public async Task ReadsNamedResourcesAndDifferentCr2wRootsWithoutWritingGameFiles()
    {
        var path = Path.Combine(Game, "content/basegame_2_mainmenu.archive"); var before = Fingerprint(path);
        await using var service = new WorkerClient(Worker);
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
        var path = Path.Combine(Game, "ep1/lang_en_text.archive"); await using var service = new WorkerClient(Worker);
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
        await using var service = new WorkerClient(Worker);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.OpenAsync(path, CancellationToken.None));
    }
    private static IEnumerable<WolvenKit.Contracts.PropertyNode> Flatten(IEnumerable<WolvenKit.Contracts.PropertyNode> nodes) => nodes.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));
    private static string Fingerprint(string path) { using var f = File.OpenRead(path); return $"{File.GetLastWriteTimeUtc(path).Ticks}:{Convert.ToHexString(SHA256.HashData(f))}"; }
}
