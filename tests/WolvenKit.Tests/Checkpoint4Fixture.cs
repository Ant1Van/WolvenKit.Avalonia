namespace WolvenKit.Tests;

internal sealed class Checkpoint4Fixture : IDisposable
{
    internal Checkpoint4Fixture(string prefix, string? parent = null)
    {
        var directory = parent is null ? Directory.CreateTempSubdirectory(prefix).FullName :
            Directory.CreateDirectory(System.IO.Path.Combine(parent, prefix + Guid.NewGuid().ToString("N"))).FullName;
        Path = directory.StartsWith("/var/", StringComparison.Ordinal) ? "/private" + directory : directory;
    }

    internal string Path { get; }
    public void Dispose() => Directory.Delete(Path, recursive: true);
}
