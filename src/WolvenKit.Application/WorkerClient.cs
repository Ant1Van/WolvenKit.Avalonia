using System.Diagnostics;
using System.Text;
using WolvenKit.Contracts;
namespace WolvenKit.Application;

public sealed class WorkerClient : IArchiveQueryService
{
    private readonly string workerPath;
    private readonly SemaphoreSlim gate = new(1, 1);
    private Process? worker;
    private string? currentPath;
    private Task<string>? stderr;
    private int disposeRequested;
    private readonly WorkerPolicy policy;
    private readonly IWorkerLauncher launcher;
    public WorkerClient(string workerPath, WorkerPolicy? policy = null, IWorkerLauncher? launcher = null)
    {
        this.workerPath = Path.GetFullPath(workerPath); this.policy = policy ?? WorkerPolicy.Default; this.launcher = launcher ?? new MacWorkerLauncher();
        if (this.policy.OperationTimeout <= TimeSpan.Zero || this.policy.OperationTimeout > TimeSpan.FromHours(1) || this.policy.ResidentLimitBytes <= 0) throw new ArgumentOutOfRangeException(nameof(policy));
    }
    public async Task<ArchiveListing> OpenAsync(string path, CancellationToken token) => (await SendAsync(path, new(WorkerOperation.OpenArchive), token)).Archive ?? throw new InvalidDataException("The worker did not return a resource list.");
    public async Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token) => (await SendAsync(path, new(WorkerOperation.ReadResource, hash), token)).Document ?? throw new InvalidDataException("The worker did not return a property tree.");
    public async Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token) => (await SendAsync(path, new(WorkerOperation.QueryArchive, Query: query), token)).Page ?? throw new InvalidDataException("The worker did not return a catalog page.");
    public async Task ReleaseAsync(CancellationToken token = default)
    {
        await gate.WaitAsync(token); try { await StopAsync(); } finally { gate.Release(); }
    }
    private async Task<WorkerResponse> SendAsync(string path, WorkerRequest request, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposeRequested) != 0, this); path = Path.GetFullPath(path);
        await gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposeRequested) != 0, this); token.ThrowIfCancellationRequested();
            if (worker is null || worker.HasExited || currentPath != path)
            {
                await StopAsync(); var process = new Process { StartInfo = launcher.Create(workerPath, path) };
                if (!process.Start()) { process.Dispose(); throw new IOException("Could not start the worker."); }
                worker = process; currentPath = path; stderr = DrainAsync(process.StandardError);
            }
            var active = worker;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(policy.OperationTimeout);
            using var monitorStop = new CancellationTokenSource();
            var budgetExceeded = 0;
            var monitor = MonitorAsync(active, policy.ResidentLimitBytes, () => Interlocked.Exchange(ref budgetExceeded, 1), monitorStop.Token);
            try
            {
                await FrameProtocol.WriteAsync(active.StandardInput.BaseStream, request, deadline.Token);
                var response = await FrameProtocol.ReadAsync<WorkerResponse>(active.StandardOutput.BaseStream, deadline.Token);
                if (response is null) throw new IOException("The worker exited. You can reopen the archive.");
                if (!response.Success) throw new InvalidDataException(response.Error ?? "Could not read the resource.");
                return response;
            }
            catch (OperationCanceledException)
            {
                await StopAsync(); token.ThrowIfCancellationRequested(); throw new TimeoutException($"The read timed out after {policy.OperationTimeout.TotalSeconds:0.#} seconds.");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                var exited = active.HasExited; await StopAsync();
                if (exited && stderr is not null) Console.Error.WriteLine(await stderr);
                if (Volatile.Read(ref budgetExceeded) != 0) throw new IOException("The worker exceeded its memory limit.", ex);
                throw;
            }
            finally { monitorStop.Cancel(); await monitor; }
        }
        finally { gate.Release(); }
    }
    private static async Task MonitorAsync(Process process, long limit, Action limitExceeded, CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            while (await timer.WaitForNextTickAsync(token))
            {
                if (process.HasExited) return; process.Refresh();
                if (process.WorkingSet64 > limit) { limitExceeded(); Kill(process); return; }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
    private static async Task<string> DrainAsync(StreamReader reader)
    {
        var buffer = new char[1024]; var output = new StringBuilder(); int read;
        while ((read = await reader.ReadAsync(buffer)) > 0) if (output.Length < 8192) output.Append(buffer, 0, Math.Min(read, 8192 - output.Length));
        return output.ToString();
    }
    private static void Kill(Process process) { try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } }
    private async Task StopAsync()
    {
        if (worker is null) return; var process = worker; worker = null; currentPath = null; Kill(process);
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)); if (stderr is not null) await stderr.WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (TimeoutException) { }
        finally { process.Dispose(); }
    }
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposeRequested, 1) != 0) return;
        if (worker is { } active) Kill(active);
        await gate.WaitAsync(); try { await StopAsync(); } finally { gate.Release(); }
    }
}
