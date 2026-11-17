using WolvenKit.Application;

namespace WolvenKit.Sandbox.Tests;

internal sealed class FakeSandboxSession(Stream output) : IWorkerSandboxSession
{
    private readonly TaskCompletionSource<SandboxExit> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Terminations { get; private set; }
    public int Disposals { get; private set; }
    public SandboxSessionInfo Info { get; } = new("fake", 10, 11);
    public Stream Input { get; } = new MemoryStream();
    public Stream Output { get; } = output;
    public Task<SandboxExit> Completion => completion.Task;
    public Task<string> Diagnostics => Task.FromResult(string.Empty);
    public Exception? CleanupError { get; init; }
    public WorkerResourceUsage Usage { get; init; } = new(1, 1, true);

    public ValueTask<WorkerResourceUsage> ReadResourceUsageAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Usage);
    }

    public ValueTask TerminateAsync(CancellationToken token)
    {
        Terminations++;
        if (CleanupError is { } error) return ValueTask.FromException(error);
        completion.TrySetResult(new(0));
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Disposals++;
        Input.Dispose();
        Output.Dispose();
        return ValueTask.CompletedTask;
    }

    internal sealed class BlockingOutput : MemoryStream
    {
        public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reading.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
    }
}
