namespace WolvenKit.Application;

public sealed record WorkerPolicy(TimeSpan OperationTimeout, long ResidentLimitBytes = 2L * 1024 * 1024 * 1024)
{
    public static WorkerPolicy Default { get; } = new(TimeSpan.FromSeconds(45));
}
