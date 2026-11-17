using System.Runtime.InteropServices;
using WolvenKit.Application;

namespace WolvenKit.Sandbox;

public static class DeploymentValidator
{
    public static WorkerDeployment Create(string workerAssemblyPath, string runtimeHostPath)
    {
        var worker = FullPath(workerAssemblyPath);
        var host = FullPath(runtimeHostPath);
        return new(worker, Path.GetDirectoryName(worker) ?? throw Invalid("The worker needs a deployment directory."),
            host, Path.GetDirectoryName(host) ?? throw Invalid("The runtime needs a deployment directory."));
    }

    public static WorkerDeployment CreateCurrent(string workerAssemblyPath)
    {
        var runtime = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "../../.."));
        return Create(workerAssemblyPath, Path.Combine(runtime, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
    }

    internal static void Validate(WorkerSandboxRequest request, bool selfContainedWindows = false)
    {
        var deployment = request.Deployment;
        var expectedHost = selfContainedWindows ? "WolvenKit.Worker.exe"
            : OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        if (deployment != Create(deployment.WorkerAssemblyPath, deployment.RuntimeHostPath) ||
            !string.Equals(Path.GetFileName(deployment.RuntimeHostPath), expectedHost, StringComparison.Ordinal) ||
            (selfContainedWindows && (deployment.RuntimeRoot != deployment.WorkerRoot ||
                Path.GetFileName(deployment.WorkerAssemblyPath) != "WolvenKit.Worker.dll" ||
                deployment.WorkerRoot.StartsWith(@"\\", StringComparison.Ordinal))) ||
            !deployment.WorkerAssemblyPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            throw Invalid("The sandbox deployment descriptor is inconsistent.");

        foreach (var root in new[] { deployment.WorkerRoot, deployment.RuntimeRoot })
        {
            if (Path.GetDirectoryName(root) is null)
                throw Invalid("A filesystem root cannot be a sandbox deployment directory.");
        }

        var archive = request.Archive.CanonicalPath;
        if (!string.Equals(archive, FullPath(archive), StringComparison.Ordinal))
            throw Invalid("The selected archive path must be canonical.");
        if (Contains(deployment.WorkerRoot, archive) || Contains(deployment.RuntimeRoot, archive))
            throw Invalid("The selected archive must be outside the trusted worker and runtime directories.");
        foreach (var file in new[] { deployment.WorkerAssemblyPath, deployment.RuntimeHostPath, archive })
        {
            if (!File.Exists(file))
                throw Invalid("A required sandbox file is missing or inaccessible.");
            for (string? current = file; current is not null; current = Path.GetDirectoryName(current))
            {
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                    throw Invalid("Symbolic links are not allowed in sandbox input paths.");
            }
        }
    }

    internal static bool Contains(string directory, string path)
    {
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return path.Equals(directory, comparison) || path.StartsWith(directory + Path.DirectorySeparatorChar, comparison);
    }

    private static string FullPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.Any(char.IsControl))
            throw Invalid("Sandbox paths must be absolute and contain no control characters.");
        return Path.GetFullPath(path);
    }

    internal static WorkerSandboxException Invalid(string message) =>
        new(SandboxFailureReason.InvalidDeployment, message);
}
