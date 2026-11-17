using System.Xml.Linq;
using WolvenKit.Projects;

namespace WolvenKit.Tests;

internal static class ProjectFixture
{
    // Older flat-layout fixture for Open, Save and workspace-operation tests.
    internal static async Task<ProjectSession> CreateAsync(ProjectStore store, string file, ProjectMetadata metadata)
    {
        var root = Path.GetDirectoryName(file)!;
        foreach (var child in new[] { "archive", "raw", "resources" })
            Directory.CreateDirectory(Path.Combine(root, "source", child));
        var xml = new XElement("CP77Mod", new XElement("Name", metadata.Name),
            new XElement("ModName", metadata.ModName),
            metadata.Author is null ? null : new XElement("Author", metadata.Author));
        await using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
            xml.Save(stream);
        return await store.OpenAsync(file);
    }
}
