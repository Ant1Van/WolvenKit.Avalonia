using System.Diagnostics;

namespace WolvenKit.Application;

public sealed partial class ArchiveWorkspace
{
    private const int MaxForegroundReservations = 8;
    private readonly object reservationGate = new();
    private TaskCompletionSource? foregroundDrained;
    private int foregroundReservations;
    private BackgroundRead? backgroundRead;

    private sealed record BackgroundRead(string Path, CancellationTokenSource Preemption)
    {
        public Task? CancelCallbacks { get; set; }
    }

    private async Task<T> ForegroundAsync<T>(string? path, Func<Task<T>> operation, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (readerArchives is not null)
            return await Locked(operation, token).ConfigureAwait(false);
        var start = Stopwatch.GetTimestamp();
        lock (reservationGate)
        {
            if (foregroundReservations == MaxForegroundReservations)
                throw new InvalidOperationException("The archive Worker is busy. Retry when an operation finishes.");
            if (foregroundReservations++ == 0)
                foregroundDrained = new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (backgroundRead is { } read && (path is null || !string.Equals(path, read.Path, PathComparison)))
                read.CancelCallbacks ??= read.Preemption.CancelAsync();
        }
        try
        {
            return await Locked(async () =>
            {
                TraceScheduling("workspace-reservation", start);
                return await operation();
            }, token);
        }
        finally
        {
            lock (reservationGate)
                if (--foregroundReservations == 0) foregroundDrained!.SetResult();
        }
    }

    private async Task<T> BackgroundArchiveAsync<T>(Func<Task<T>> operation, CancellationToken token)
    {
        while (true)
        {
            Task? priority;
            lock (reservationGate) priority = foregroundReservations == 0 ? null : foregroundDrained!.Task;
            if (priority is not null) await priority.WaitAsync(token);
            var result = await Locked(async () =>
            {
                // A foreground reservation can arrive while we are waiting at the Workspace gate.
                lock (reservationGate)
                    if (foregroundReservations != 0) return (Admitted: false, Value: default(T)!);
                return (Admitted: true, Value: await operation());
            }, token);
            if (result.Admitted) return result.Value;
        }
    }

    private async Task<T> BackgroundReadAsync<T>(string path, Func<CancellationToken, Task<T>> read, CancellationToken token)
    {
        using var preemption = new CancellationTokenSource();
        using var combined = CancellationTokenSource.CreateLinkedTokenSource(token, preemption.Token);
        var reservation = new BackgroundRead(path, preemption);
        lock (reservationGate)
        {
            if (foregroundReservations != 0) throw new BackgroundYieldException();
            backgroundRead = reservation;
        }
        try
        {
            var result = await read(combined.Token);
            combined.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && preemption.IsCancellationRequested)
        {
            throw new BackgroundPreemptedException();
        }
        finally
        {
            lock (reservationGate) backgroundRead = null;
            if (reservation.CancelCallbacks is { } callbacks) await callbacks;
        }
    }

    private void YieldAtBackgroundPageBoundary()
    {
        lock (reservationGate)
            if (foregroundReservations != 0) throw new BackgroundPreemptedException();
    }

    private sealed class BackgroundYieldException : Exception;
    private sealed class BackgroundPreemptedException : Exception;

    private void TraceScheduling(string operation, long start) =>
        schedulingTrace?.Invoke($"{operation} elapsed_ms={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F2}");
}
