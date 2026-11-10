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
            _ => new(false, "Unknown worker operation.")
        };
    }
    catch (Exception ex) { response = new(false, ex.Message); }
    try { await FrameProtocol.WriteAsync(output, response, CancellationToken.None); }
    catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 4; }
}
WorkerResponse ReadResource(ulong hash)
{
    session.Query(archivePath, new(Limit: 1));
    return new(true, Document: session.Read(hash));
}
