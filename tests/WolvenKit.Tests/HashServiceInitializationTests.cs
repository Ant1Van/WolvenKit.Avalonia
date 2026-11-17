using WolvenKit.Common.Services;
using Xunit;

namespace WolvenKit.Tests;

public sealed class HashServiceInitializationTests
{
    [Fact]
    public async Task ConcurrentGroupAndFullLoadsRunEachInitializerOnce()
    {
        var counts = new int[4];
        var service = new HashService(
            () => Interlocked.Increment(ref counts[0]),
            () =>
            {
                Interlocked.Increment(ref counts[1]);
                return new() { [17] = ".mesh" };
            },
            () => Interlocked.Increment(ref counts[2]),
            () => Interlocked.Increment(ref counts[3]));

        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(service.LoadArchiveNames)));
        Assert.Equal(new[] { 1, 0, 0, 0 }, counts);
        Assert.False(service.Loaded.IsCompleted);
        Assert.Equal(".mesh", service.GetGuessedExtension(17));
        Assert.Null(service.GetGuessedExtension(18));
        Assert.Equal(new[] { 1, 1, 0, 0 }, counts);

        await Task.WhenAll(Enumerable.Range(0, 24).Select(i => Task.Run((i % 3) switch
        {
            0 => service.Load,
            1 => service.LoadNodeRefs,
            _ => service.LoadTweakDb
        })));
        await service.Loaded;
        service.Load();
        Assert.Equal(new[] { 1, 1, 1, 1 }, counts);
    }

    [Fact]
    public async Task FailedGroupHasOneTerminalErrorAndLeavesOtherGroupsUsable()
    {
        var original = new InvalidDataException("bad NodeRef");
        var nodes = 0;
        var tweaks = 0;
        var service = new HashService(() => { }, () => new() { [17] = ".mesh" },
            () => { Interlocked.Increment(ref nodes); throw original; },
            () => Interlocked.Increment(ref tweaks));

        var errors = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ =>
            Task.Run(() => Record.Exception(service.Load))));
        Assert.All(errors, error => Assert.Same(original, error));
        Assert.Same(original, await Assert.ThrowsAsync<InvalidDataException>(() => service.Loaded));
        Assert.Equal(1, nodes);
        Assert.Equal(0, tweaks);
        Assert.Equal(".mesh", service.GetGuessedExtension(17));
        service.LoadTweakDb();
        Assert.Equal(1, tweaks);
    }

    [Fact]
    public async Task MissingExtensionLookupWaitsForCompletePublication()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new HashService(() => { }, () =>
        {
            entered.TrySetResult();
            release.Task.GetAwaiter().GetResult();
            return new() { [17] = ".mesh", [19] = ".rig" };
        }, () => { }, () => { });

        var first = Task.Run(() => service.GetGuessedExtension(17));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = Task.Run(() => service.GetGuessedExtension(19));
        try { Assert.False(second.IsCompleted); }
        finally { release.TrySetResult(); }
        Assert.Equal(new[] { ".mesh", ".rig" }, await Task.WhenAll(first, second));
        Assert.False(service.Loaded.IsCompleted);
    }
}
