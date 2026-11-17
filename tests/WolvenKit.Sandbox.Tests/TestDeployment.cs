using WolvenKit.Application;

namespace WolvenKit.Sandbox.Tests;

internal sealed class TestDeployment : IDisposable
{
    public string Root { get; } = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"wk-sandbox-{Guid.NewGuid():N}")).FullName;
    public string Archive { get; }
    public string Worker { get; }
    public string Runtime { get; }

    public TestDeployment()
    {
        Archive = Path.Combine(Root, "selected archive.archive");
        Worker = Path.Combine(Directory.CreateDirectory(Path.Combine(Root, "worker")).FullName, "worker.dll");
        Runtime = Path.Combine(Directory.CreateDirectory(Path.Combine(Root, "runtime")).FullName, "dotnet");
        File.WriteAllText(Archive, "fixture");
        File.WriteAllText(Worker, "fixture");
        File.WriteAllText(Runtime, "fixture");
    }

    public WorkerSandboxRequest Request(string? archive = null) =>
        new(DeploymentValidator.Create(Worker, Runtime), new(archive ?? Archive), WorkerPolicy.Default);

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
