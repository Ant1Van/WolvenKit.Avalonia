using WolvenKit.Core.Services;

namespace WolvenKit.Projects;

internal static class ProjectNewFiles
{
    internal static string PathFor(ProjectSession project, string source, ProjectMutation request)
    {
        var metadata = project.Metadata;
        var useAuthor = request.UseAuthorDirectory && !string.IsNullOrEmpty(metadata.Author);
        var subfolder = FilepathValidationTools.SanitizeArchiveFileName(useAuthor ? metadata.Author! : metadata.ModName);
        var resources = source + "/resources";
        var (parent, extension, defaultName) = request.NewFile switch
        {
            ProjectNewFileType.TweakXl => ($"{resources}/r6/tweaks/{CheckedSegment(subfolder)}", ".yaml", "untitled"),
            ProjectNewFileType.ArchiveXl => (resources, ".archive.xl", metadata.Name),
            ProjectNewFileType.Redscript => ($"{resources}/r6/scripts/{CheckedSegment(subfolder)}", ".reds", "untitled"),
            ProjectNewFileType.CetLua => (resources + "/bin/x64/plugins/cyber_engine_tweaks/mods", ".lua", "init"),
            _ => throw new PlatformNotSupportedException("Choose one of the four supported text file types.")
        };
        var name = string.IsNullOrEmpty(request.Path) ? defaultName : request.Path;
        if (!name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            name += extension;
        return parent + "/" + CheckedSegment(name);
    }

    private static string CheckedSegment(string value)
    {
        ProjectPaths.ValidateName(value);
        return value;
    }
}
