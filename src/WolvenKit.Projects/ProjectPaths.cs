using WolvenKit.Core.Services;

namespace WolvenKit.Projects;

public static class ProjectPaths
{
    public static StringComparison Comparison => OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
    public static bool IsWithin(string path, string root) => string.Equals(path, root, Comparison) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, Comparison);

    public static void ValidateName(string name)
    {
        var stem = name.Split('.')[0];
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name is "." or ".." ||
            !FilepathValidationTools.IsOsFileNameValid(name) || name.IndexOfAny("/\\<>:\"|?*".ToCharArray()) >= 0 ||
            name.EndsWith('.') || name != name.Trim() ||
            new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(stem, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("Use a portable filename for the project name, without path separators or reserved characters.");
    }

    public static string ResolveRelative(string root, string relative)
    {
        var parts = relative.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (Path.IsPathRooted(relative) || relative.StartsWith('\\') || parts.Any(p => p is "." or ".." || p.Contains(':')))
            throw new UnauthorizedAccessException("The path must be inside the project.");
        var resolved = Path.GetFullPath(Path.Combine(new[] { root }.Concat(parts).ToArray()));
        if (!IsWithin(resolved, root)) throw new UnauthorizedAccessException("The path points outside the project directory.");
        RejectLinks(resolved); return resolved;
    }

    public static void RejectLinks(string path)
    {
        for (var current = Path.GetFullPath(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            var info = Directory.Exists(current) ? (FileSystemInfo)new DirectoryInfo(current) : new FileInfo(current);
            if (info.LinkTarget is not null || (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint)))
                throw new UnauthorizedAccessException("Project paths cannot contain symbolic links.");
        }
    }
}
