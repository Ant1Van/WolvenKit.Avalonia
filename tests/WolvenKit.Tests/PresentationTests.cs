using WolvenKit.Contracts;
using WolvenKit.Presentation;
using Xunit;
namespace WolvenKit.Tests;

public class PresentationTests
{
    [Fact]
    public async Task FailedReadIsVisibleAndReleasesBusyState()
    {
        var vm = new BrowserViewModel(new FailingService()); await vm.OpenAsync("bad.archive");
        Assert.Contains("damaged", vm.Error); Assert.False(vm.IsBusy);
    }
    [Fact]
    public async Task LatePreviousOpenDoesNotOverwriteCurrentArchive()
    {
        var service = new DelayedService(); var vm = new BrowserViewModel(service);
        var first = vm.OpenAsync("first.archive"); await vm.OpenAsync("second.archive");
        service.First.SetResult(new("first.archive", [])); await first;
        Assert.Equal("second.archive", vm.Archive?.Name);
    }
    private sealed class FailingService : IArchiveService
    {
        public Task<ArchiveListing> OpenAsync(string path, CancellationToken token) => Task.FromException<ArchiveListing>(new InvalidDataException("The archive is damaged."));
        public Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
    private sealed class DelayedService : IArchiveService
    {
        public TaskCompletionSource<ArchiveListing> First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<ArchiveListing> OpenAsync(string path, CancellationToken token) => path.StartsWith("first") ? First.Task : Task.FromResult(new ArchiveListing("second.archive", []));
        public Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
