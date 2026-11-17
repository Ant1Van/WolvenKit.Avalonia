using System.Xml.Linq;

namespace WolvenKit.Projects;

public sealed record ProjectMetadata(string Name, string ModName, string? Author = null, string? Email = null,
    string? Description = null, string? Version = null, int ModIoId = -1, string? ModIoLogo = null,
    IReadOnlyList<string>? OpenFiles = null);

public sealed record ProjectSession(string FilePath, string RootPath, string SourcePath, ProjectMetadata Metadata,
    string Fingerprint, IReadOnlyList<string> Warnings)
{
    internal WindowsProjectFileAccess.FileIdentity? WindowsIdentity { get; init; }
    internal XDocument? OriginalXml { get; init; }
}

public sealed record ProjectEntry(string Name, string RelativePath, bool IsDirectory, long Size);
public sealed record ProjectDirectoryPage(IReadOnlyList<ProjectEntry> Entries, int Total, int Offset);

public sealed class NewProjectCreationException(string stage, IReadOnlyList<string> recoveryPaths, Exception cause)
    : IOException($"New Project failed while {stage}. {cause.Message}" +
        (recoveryPaths.Count == 0 ? " No verified recovery path is available." :
            $" Recovery path: {string.Join(", ", recoveryPaths)}"), cause)
{
    public string Stage { get; } = stage;
    public IReadOnlyList<string> RecoveryPaths { get; } = recoveryPaths;
}
