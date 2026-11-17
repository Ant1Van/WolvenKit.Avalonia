using WolvenKit.Adapters;
using WolvenKit.Application;
using WolvenKit.Contracts;

if (args.Length != 1) return 2;
var archivePath = Path.GetFullPath(args[0]);
var input = Console.OpenStandardInput(); var output = Console.OpenStandardOutput();
// Original library diagnostics must never corrupt the framed transport.
Console.SetOut(Console.Error);
using var session = new ArchiveSession();
while (true)
{
    WorkerRequest? request;
    try { request = await FrameProtocol.ReadAsync<WorkerRequest>(input, CancellationToken.None); }
    catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 3; }
    if (request is null) return 0;
    WorkerResponse response;
    try
    {
        response = request.Operation switch
        {
            WorkerOperation.OpenArchive => new(true, Archive: session.Open(archivePath)),
            WorkerOperation.QueryArchive => new(true, Page: session.Query(archivePath, request.Query ?? new())),
            WorkerOperation.ReadResource => ReadResource(request.Hash),
            WorkerOperation.OpenDocument => OpenDocument(request),
            WorkerOperation.DocumentChildren => new(true, Children: session.GetDocumentPage(request.DocumentId,
                request.NodeId, request.Offset, request.Limit)),
            WorkerOperation.SearchDocument => new(true, PropertySearch: session.SearchDocument(
                request.DocumentId, request.PropertyQuery ?? "")),
            WorkerOperation.ReadDependencies => new(true, Imports: session.ReadDependencies(archivePath, request.Hash)),
            WorkerOperation.ReadRelationshipBatch => new(true, Relationships: session.ReadRelationshipBatch(archivePath, request.Offset, request.Limit)),
            WorkerOperation.IndexDependencies => new(true, DependencyIndex: session.BuildDependencyIndex(archivePath)),
            WorkerOperation.HashDependencyOperand => new(true, DependencyHash:
                ArchiveSession.HashDependencyOperand(request.DependencyOperand ?? "")),
            WorkerOperation.ReadCatalogProjection => new(true, Projection: session.ReadCatalogProjection(archivePath, request.Offset)),
            WorkerOperation.DigestSegment => new(true, Digest: session.DigestSegment(archivePath, request.Hash, request.Offset, request.DecompressSegment)),
            WorkerOperation.CloseDocument => CloseDocument(request.DocumentId),
            _ => new(false, "Unknown worker operation.")
        };
    }
    catch (Exception ex)
    {
        response = new(false, ex.Message, OperationRejected: request.Operation is WorkerOperation.OpenDocument
            or WorkerOperation.DocumentChildren or WorkerOperation.CloseDocument or WorkerOperation.SearchDocument or WorkerOperation.ReadDependencies
            or WorkerOperation.IndexDependencies or WorkerOperation.HashDependencyOperand);
    }
    try { await FrameProtocol.WriteAsync(output, response, CancellationToken.None); }
    catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 4; }
}
WorkerResponse ReadResource(ulong hash)
{
    session.OpenForDocument(archivePath);
    return new(true, Document: session.Read(hash));
}

WorkerResponse OpenDocument(WorkerRequest request)
{
    if (!request.Profile)
    {
        session.OpenForDocument(archivePath);
        return new(true, Opened: session.OpenDocument(request.DocumentId, request.Hash, request.Limit));
    }
    var start = System.Diagnostics.Stopwatch.GetTimestamp();
    var timings = new Dictionary<string, double>(5, StringComparer.Ordinal);
    void Measure(string key, double elapsed) => timings[key] = elapsed;
    session.OpenForDocument(archivePath, Measure);
    var opened = session.OpenDocument(request.DocumentId, request.Hash, request.Limit, Measure);
    return new(true, Opened: opened, Timings: new(timings["archive"], timings["dictionaries"],
        timings["extract"], timings["decode"], timings["root"], System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds));
}
WorkerResponse CloseDocument(Guid id)
{
    session.CloseDocument(id);
    return new(true);
}
