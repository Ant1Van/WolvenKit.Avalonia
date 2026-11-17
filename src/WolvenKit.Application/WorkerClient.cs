using System.Diagnostics;
using WolvenKit.Contracts;

namespace WolvenKit.Application;

public sealed class WorkerClient : IArchiveQueryService, IArchiveCatalogService, ILazyArchiveDocuments
{
    private readonly WorkerDeployment deployment;
    private readonly IWorkerSandboxLauncher launcher;
    private readonly WorkerPolicy policy;
    private readonly Action<string>? trace;
    private readonly Func<string, WorkerRequest, CancellationToken, Task>? beforeResponse;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly object disposalLock = new();
    private IWorkerSandboxSession? session;
    private string? currentPath;
    private WorkerSandboxException? cleanupFailure;
    private Task? disposal;
    private int disposeRequested;

    public WorkerClient(WorkerDeployment deployment, IWorkerSandboxLauncher launcher, WorkerPolicy? policy = null, Action<string>? trace = null,
        Func<string, WorkerRequest, CancellationToken, Task>? beforeResponse = null)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        ArgumentNullException.ThrowIfNull(launcher);
        this.deployment = deployment;
        this.launcher = launcher;
        this.policy = policy ?? WorkerPolicy.Default;
        this.trace = trace;
        this.beforeResponse = beforeResponse;
        if (this.policy.OperationTimeout <= TimeSpan.Zero || this.policy.OperationTimeout > TimeSpan.FromHours(1) ||
            this.policy.ResidentLimitBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(policy));
    }

    public async Task<ArchiveListing> OpenAsync(string path, CancellationToken token) =>
        (await SendAsync(path, new(WorkerOperation.OpenArchive), token)).Archive
        ?? throw new InvalidDataException("The worker did not return a resource list.");

    public async Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token) =>
        (await SendAsync(path, new(WorkerOperation.ReadResource, hash), token)).Document
        ?? throw new InvalidDataException("The worker did not return a property tree.");

    public async Task<SegmentDigest> DigestSegmentAsync(string path, ulong hash, int offset, bool decompress, CancellationToken token) =>
        (await SendAsync(path, new(WorkerOperation.DigestSegment, hash, Offset: offset, DecompressSegment: decompress), token)).Digest
        ?? throw new InvalidDataException("The Worker did not return a segment digest.");

    public async Task<ArchiveProjectionPage> ReadCatalogPageAsync(string path, int offset, CancellationToken token) =>
        (await SendAsync(path, new(WorkerOperation.ReadCatalogProjection, Offset: offset), token)).Projection
        ?? throw new InvalidDataException("The Worker did not return a catalog projection.");

    public async Task<RelationshipBatch> ReadRelationshipBatchAsync(string path, int offset, CancellationToken token, int limit = 256) =>
        (await SendAsync(path, new(WorkerOperation.ReadRelationshipBatch, Offset: offset, Limit: limit), token)).Relationships
        ?? throw new InvalidDataException("The Worker returned no relationship batch.");

    public async Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token) =>
        (await SendAsync(path, new(WorkerOperation.QueryArchive, Query: query), token)).Page
        ?? throw new InvalidDataException("The worker did not return a catalog page.");

    public async Task<OpenedDocument> OpenDocumentAsync(string path, ulong hash, CancellationToken token) =>
        (await SendAsync(path, new(WorkerOperation.OpenDocument, hash, DocumentId: Guid.NewGuid()), token)).Opened
        ?? throw new InvalidDataException("The worker did not open the document.");

    public async Task<DocumentPage> GetDocumentPageAsync(string path, Guid id, string node, int offset, int limit, CancellationToken token) =>
        (await SendAsync(path, new(WorkerOperation.DocumentChildren, DocumentId: id,
            NodeId: node, Offset: offset, Limit: limit), token)).Children
        ?? throw new InvalidDataException("The worker did not return a document page.");

    public async Task<PropertySearchResult> SearchDocumentAsync(string path, Guid id, string query, CancellationToken token) =>
        (await SendAsync(path, new(WorkerOperation.SearchDocument, DocumentId: id, PropertyQuery: query), token)).PropertySearch
        ?? throw new InvalidDataException("The Worker returned no property search result.");

    public async Task<DependencyImports> ReadDependenciesAsync(string path, ulong hash, CancellationToken token) =>
        (await SendAsync(path, new(WorkerOperation.ReadDependencies, hash), token)).Imports
        ?? throw new InvalidDataException("The Worker returned no dependency metadata.");

    public async Task<DependencyIndex> IndexDependenciesAsync(string path, CancellationToken token) =>
        (await SendAsync(path, new(WorkerOperation.IndexDependencies), token)).DependencyIndex
        ?? throw new InvalidDataException("The Worker returned no dependency index.");

    public async Task<ulong> HashDependencyOperandAsync(string path, string operand, CancellationToken token) =>
        (await SendAsync(path, new(WorkerOperation.HashDependencyOperand, DependencyOperand: operand), token)).DependencyHash
        ?? throw new InvalidDataException("The Worker returned no dependency hash.");

    public async Task CloseDocumentAsync(string path, Guid id, CancellationToken token) =>
        _ = await SendAsync(path, new(WorkerOperation.CloseDocument, DocumentId: id), token);

    private long sessionGeneration;
    public long SessionGeneration => Interlocked.Read(ref sessionGeneration);
    internal bool HasLiveSession => session is { Completion.IsCompleted: false };

    public async Task ReleaseAsync(CancellationToken token = default)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { await StopAsync().ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private async Task<WorkerResponse> SendAsync(string path, WorkerRequest request, CancellationToken token)
    {
        ThrowIfDisposed();
        path = Path.GetFullPath(path);
        var queuedAt = Stopwatch.GetTimestamp();
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (cleanupFailure is { } previousFailure)
                throw new WorkerSandboxException(SandboxFailureReason.CleanupFailed,
                    "The previous archive Worker could not be cleaned up. Restart WolvenKit before opening another archive.", previousFailure);
            trace?.Invoke($"worker-reservation op={request.Operation} elapsed_ms={Stopwatch.GetElapsedTime(queuedAt).TotalMilliseconds:F2}");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
            deadline.CancelAfter(policy.OperationTimeout);
            try
            {
                if (session is null || session.Completion.IsCompleted || currentPath != path)
                {
                    if (request.Operation is WorkerOperation.DocumentChildren or WorkerOperation.CloseDocument or WorkerOperation.SearchDocument)
                        throw new DocumentOperationRejectedException("The document session has expired.");
                    await StopAsync().ConfigureAwait(false);
                    deadline.Token.ThrowIfCancellationRequested();
                    var launchAt = Stopwatch.GetTimestamp();
                    session = await launcher.StartAsync(new(deployment, new(path), policy), deadline.Token).ConfigureAwait(false);
                    currentPath = path;
                    Interlocked.Increment(ref sessionGeneration);
                    trace?.Invoke($"start generation={SessionGeneration} pid={session.Info.HostWorkerProcessId} backend={session.Info.Backend} launch_ms={Stopwatch.GetElapsedTime(launchAt).TotalMilliseconds:F2} archive={Path.GetFileName(path)}");
                }
                deadline.Token.ThrowIfCancellationRequested();
                trace?.Invoke($"request generation={SessionGeneration} op={request.Operation} id={request.DocumentId:N} node={request.NodeId} offset={request.Offset}");
                if (trace is not null && request.Operation == WorkerOperation.OpenDocument) request = request with { Profile = true };
                return await ExchangeMonitoredAsync(session, path, request, deadline).ConfigureAwait(false);
            }
            catch (DocumentOperationRejectedException) { throw; }
            catch (WorkerSandboxException error) when (error.Reason == SandboxFailureReason.CleanupFailed)
            {
                cleanupFailure ??= error;
                throw;
            }
            catch (OperationCanceledException)
            {
                await StopAsync().ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                if (deadline.IsCancellationRequested)
                    throw new TimeoutException($"The read timed out after {policy.OperationTimeout.TotalSeconds:0.#} seconds.");
                throw;
            }
            catch
            {
                await StopAsync(reportDiagnostics: true).ConfigureAwait(false);
                throw;
            }
        }
        finally { gate.Release(); }
    }

    private async Task<WorkerResponse> ExchangeMonitoredAsync(
        IWorkerSandboxSession active, string path, WorkerRequest request, CancellationTokenSource deadline)
    {
        using var monitorStop = new CancellationTokenSource();
        var monitor = MonitorAsync(active, deadline, monitorStop.Token);
        var exchange = ExchangeAsync(active, path, request, deadline.Token);
        try
        {
            return await exchange.WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        finally
        {
            // The underlying pipe may complete only after session teardown.
            if (!exchange.IsCompletedSuccessfully)
                _ = exchange.ContinueWith(task => _ = task.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            monitorStop.Cancel();
            var error = await monitor.ConfigureAwait(false);
            if (error is not null)
                throw error;
        }
    }

    private async Task<WorkerResponse> ExchangeAsync(IWorkerSandboxSession active, string path, WorkerRequest request, CancellationToken token)
    {
        var generation = SessionGeneration;
        var exchangeAt = Stopwatch.GetTimestamp();
        await FrameProtocol.WriteAsync(active.Input, request, token, trace is null ? null : bytes =>
            trace($"ipc-written generation={generation} op={request.Operation} bytes={bytes} elapsed_ms={Stopwatch.GetElapsedTime(exchangeAt).TotalMilliseconds:F2}"))
            .ConfigureAwait(false);
        if (beforeResponse is not null)
            await beforeResponse(path, request, token).ConfigureAwait(false);
        var response = await FrameProtocol.ReadAsync<WorkerResponse>(active.Output, token, trace is null ? null : bytes =>
            trace($"ipc-read generation={generation} op={request.Operation} bytes={bytes} elapsed_ms={Stopwatch.GetElapsedTime(exchangeAt).TotalMilliseconds:F2}"))
            .ConfigureAwait(false);
        if (response?.Timings is { } timings && request.Profile)
            trace?.Invoke($"reader generation={generation} archive_ms={timings.ArchiveMs:F2} dictionaries_ms={timings.DictionariesMs:F2} extract_ms={timings.ExtractMs:F2} decode_ms={timings.DecodeMs:F2} root_page_ms={timings.RootPageMs:F2} worker_total_ms={timings.TotalMs:F2}");
        if (response is null)
            throw new IOException("The worker exited. You can reopen the archive.");
        if (!response.Success && response.OperationRejected)
            throw new DocumentOperationRejectedException(response.Error ?? "The document operation failed.");
        if (!response.Success)
            throw new InvalidDataException(response.Error ?? "Could not read the resource.");
        return response;
    }

    private async Task<Exception?> MonitorAsync(IWorkerSandboxSession active, CancellationTokenSource deadline, CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        try
        {
            while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false))
            {
                if (active.Completion.IsCompleted)
                    return null;

                var usage = await active.ReadResourceUsageAsync(stop).ConfigureAwait(false);
                if (!usage.IsComplete || usage.WorkerResidentBytes < 0 || usage.TreeResidentBytes < usage.WorkerResidentBytes)
                    throw new WorkerSandboxException(SandboxFailureReason.AccountingUnavailable, "The worker tree's resident size is unavailable.");
                if (usage.TreeResidentBytes > policy.ResidentLimitBytes)
                    throw new IOException("The worker exceeded its memory limit.");
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error)
        {
            deadline.Cancel();
            return error is WorkerSandboxException or IOException ? error
                : new WorkerSandboxException(SandboxFailureReason.AccountingUnavailable, "Could not measure the worker tree.", error);
        }
        return null;
    }

    private async Task StopAsync(bool reportDiagnostics = false)
    {
        var active = session;
        if (active is null)
            return;

        session = null;
        Interlocked.Increment(ref sessionGeneration);
        currentPath = null;
        trace?.Invoke($"stop generation={SessionGeneration} pid={active.Info.HostWorkerProcessId}");
        var cleanupAt = Stopwatch.GetTimestamp();
        try
        {
            try
            {
                await active.TerminateAsync(CancellationToken.None).ConfigureAwait(false);
                if (reportDiagnostics && active.Diagnostics.IsCompletedSuccessfully &&
                    await active.Diagnostics.ConfigureAwait(false) is { Length: > 0 } diagnostic)
                    Console.Error.WriteLine(diagnostic);
            }
            finally { await active.DisposeAsync().ConfigureAwait(false); }
        }
        catch (Exception error)
        {
            cleanupFailure = error is WorkerSandboxException { Reason: SandboxFailureReason.CleanupFailed } failure
                ? failure : new(SandboxFailureReason.CleanupFailed, "Could not clean up the archive Worker session.", error);
            throw cleanupFailure;
        }
        trace?.Invoke($"cleanup generation={SessionGeneration} elapsed_ms={Stopwatch.GetElapsedTime(cleanupAt).TotalMilliseconds:F2}");
    }

    public ValueTask DisposeAsync()
    {
        lock (disposalLock)
            return new(disposal ??= DisposeCoreAsync());
    }

    private async Task DisposeCoreAsync()
    {
        Volatile.Write(ref disposeRequested, 1);
        lifetime.Cancel();
        await gate.WaitAsync().ConfigureAwait(false);
        try { await StopAsync().ConfigureAwait(false); }
        finally
        {
            lifetime.Dispose();
            gate.Release();
        }
    }

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposeRequested) != 0, this);
}

public sealed class DocumentOperationRejectedException(string message) : IOException(message);
