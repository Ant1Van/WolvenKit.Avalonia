using System.Security.Cryptography;
using WolvenKit.Application;
using WolvenKit.Contracts;

namespace WolvenKit.Desktop;

public partial class MainWindow
{
    private static ArchiveProjectionStore? CreateProjectionStore(string settings, byte[]? key)
    {
        if (key is null) return null;
        try
        {
            var workerRoot = Path.Combine(AppContext.BaseDirectory, "worker");
            // Includes the adapter's embedded dictionaries and classification code, plus all packaged Reader assemblies.
            var binaries = Directory.EnumerateFiles(workerRoot).Where(path => Path.GetFileName(path).StartsWith("WolvenKit", StringComparison.Ordinal) &&
                Path.GetExtension(path) == ".dll" || Path.GetExtension(path) == ".dylib").OrderBy(Path.GetFileName, StringComparer.Ordinal);
            var version = new List<string> { typeof(CatalogIndex).Assembly.ManifestModule.ModuleVersionId.ToString("N") };
            foreach (var binary in binaries)
            {
                using var stream = File.OpenRead(binary);
                version.Add(Path.GetFileName(binary) + ":" + Convert.ToHexString(SHA256.HashData(stream)));
            }
            return new ArchiveProjectionStore(Path.Combine(settings, "archive-projections"), string.Join("\n", version), key,
                ProfileAssetBrowser ? TraceAssetBrowser : null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (ProfileAssetBrowser) TraceAssetBrowser("projection store unavailable " + error.GetType().Name);
            return null;
        }
    }
}
