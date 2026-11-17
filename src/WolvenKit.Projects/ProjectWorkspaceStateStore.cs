using System.Text.Json;

namespace WolvenKit.Projects;

public sealed record ProjectWorkspaceSelection(int Version = 1, string Folder = "", string? Selected = null, bool ListMode = false);

/// <summary>Per-session state. Explorer keys are relative to the actual project FileDirectory.</summary>
public sealed class ProjectWorkspaceStateStore : IDisposable
{
    internal const string DirectoryName = ".projectFiles";
    internal const string ExpansionName = "fileTreeState.json";
    internal const string SelectionName = "avaloniaWorkspaceState.json";
    internal const int MaxBytes = 512 * 1024;
    private readonly ProjectSession project;
    private readonly Action<string, bool> validateProtectedPath;
    private readonly ProjectFileSystem? fileSystem;
    private readonly string? unavailable;
    private byte[]? expansionBytes;
    private byte[]? selectionBytes;
    private bool loadFailed;

    internal ProjectWorkspaceStateStore(ProjectSession project, Action<string, bool> validateProtectedPath)
    {
        this.project = project;
        this.validateProtectedPath = validateProtectedPath;
        try { fileSystem = ProjectFileSystem.Open(project.RootPath, 0); }
        catch (Exception error) when (IsStateError(error)) { unavailable = error.Message; }
        Reload();
    }

    public Dictionary<string, bool> Expansion { get; private set; } = new(StringComparer.Ordinal);
    public ProjectWorkspaceSelection Selection { get; private set; } = new();
    public string? Warning { get; private set; }

    public void Reload()
    {
        loadFailed = false;
        Warning = null;
        try
        {
            var legacyBytes = Read(ExpansionName);
            expansionBytes = Read(DirectoryName + "/" + ExpansionName);
            selectionBytes = Read(DirectoryName + "/" + SelectionName);
            var expansionInput = expansionBytes ?? legacyBytes;
            var expansion = expansionInput is null ? new() :
                JsonSerializer.Deserialize<Dictionary<string, bool>>(expansionInput) ?? throw new InvalidDataException("Invalid project expansion state.");
            Expansion = new(StringComparer.Ordinal);
            foreach (var (path, value) in expansion.Take(4096))
                if (NormalizeKey(path) is { } normalized)
                    Expansion[normalized] = value;
            Selection = selectionBytes is null ? new() :
                JsonSerializer.Deserialize<ProjectWorkspaceSelection>(selectionBytes) ?? throw new InvalidDataException("Invalid workspace selection.");
            if (Selection.Version != 1) throw new InvalidDataException("Unknown workspace state version.");
            Selection = Selection with { Folder = NormalizeKey(Selection.Folder) ?? "", Selected = NormalizeKey(Selection.Selected) };
            if (legacyBytes is not null) Warning = "Legacy tree state is in use or conflicts with the current sidecar. Resolve it in Legacy Migration before saving.";
        }
        catch (Exception error) when (IsStateError(error) || error is JsonException)
        {
            loadFailed = true;
            Expansion = new(StringComparer.Ordinal);
            Selection = new();
            Warning = $"Workspace state could not be read and has been preserved. {error.Message}";
        }
    }

    public void Save(IReadOnlyDictionary<string, bool> expansion, ProjectWorkspaceSelection selection,
        bool expansionDirty, bool selectionDirty)
    {
        if (!expansionDirty && !selectionDirty) return;
        if (loadFailed) throw new InvalidDataException(Warning);
        if (fileSystem is null) throw new PlatformNotSupportedException(unavailable);
        if (expansionDirty) SaveFile(ExpansionName, ref expansionBytes, JsonSerializer.SerializeToUtf8Bytes(expansion));
        if (selectionDirty) SaveFile(SelectionName, ref selectionBytes, JsonSerializer.SerializeToUtf8Bytes(selection));
    }

    private void SaveFile(string name, ref byte[]? previous, byte[] next)
    {
        if (next.Length > MaxBytes) throw new InvalidDataException("Workspace state exceeds its storage limit.");
        if (previous is not null && previous.AsSpan().SequenceEqual(next)) return;
        validateProtectedPath(Path.Combine(project.RootPath, DirectoryName, name), false);
        fileSystem!.SaveWorkspaceSidecar(name, previous, next);
        previous = next;
    }

    private byte[]? Read(string relative)
    {
        if (fileSystem is not null) return fileSystem.ReadWorkspaceSidecar(relative);
        var path = ProjectPaths.ResolveRelative(project.RootPath, relative);
        if (Directory.Exists(path)) throw new InvalidDataException("A workspace state file is occupied by a directory.");
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length > MaxBytes) throw new InvalidDataException("Workspace state exceeds its storage limit.");
            var bytes = new byte[(int)input.Length];
            input.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    public static string? NormalizeKey(string? value)
    {
        if (value is null || value.Length > 4096) return null;
        if (value.Length == 0) return "";
        var path = value.Replace('\\', '/');
        var parts = path.Split('/');
        return parts.Length <= 64 && parts.All(part => part is not ("" or "." or "..") && !part.Contains(':') && !part.Contains('\0'))
            ? path : null;
    }

    private static bool IsStateError(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or PlatformNotSupportedException;

    public void Dispose() => fileSystem?.Dispose();
}
