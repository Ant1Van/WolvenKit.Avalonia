namespace WolvenKit.Projects;

public sealed record ProjectLegacyLayout(string RootPath, string SourcePath, string ArchivePath, string RawPath,
    string ResourcesPath, IReadOnlyList<string> Notes)
{
    internal static (string Root, string Source) ResolveRoots(string file, string name)
    {
        var folder = Path.GetDirectoryName(file)!;
        var legacy = Path.Combine(folder, name);
        var root = Directory.Exists(legacy) ? legacy : folder;
        ProjectPaths.RejectLinks(root);
        var files = Path.Combine(root, "files");
        var source = Directory.Exists(files) ? files : Path.Combine(root, "source");
        ProjectPaths.RejectLinks(source);
        return (root, source);
    }

    internal static ProjectLegacyLayout Resolve(ProjectSession project)
    {
        var (root, source) = ResolveRoots(project.FilePath, project.Metadata.Name);
        var notes = new List<string>();
        if (Directory.Exists(Path.Combine(root, "files")) && Directory.Exists(Path.Combine(root, "source")))
            notes.Add("Both files and source exist. Using files.");
        var mod = Path.Combine(source, "Mod");
        var archive = Path.Combine(source, "archive");
        if (Directory.Exists(mod))
        {
            if (Directory.Exists(archive)) notes.Add("Both Mod and archive exist. Using Mod.");
            archive = mod;
        }

        var raw = Path.Combine(source, "raw");
        if (Directory.Exists(source))
        {
            var rawNames = Directory.EnumerateDirectories(source)
                .Select(Path.GetFileName).Where(name => name is "Raw" or "raw").ToHashSet(StringComparer.Ordinal);
            if (rawNames.Contains("Raw"))
            {
                if (rawNames.Contains("raw")) notes.Add("Both Raw and raw exist. Using Raw.");
                raw = Path.Combine(source, "Raw");
            }
        }
        return new(root, source, archive, raw, Path.Combine(source, "resources"), notes.AsReadOnly());
    }
}
