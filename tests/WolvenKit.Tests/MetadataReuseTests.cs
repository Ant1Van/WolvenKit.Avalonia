using System.Xml.Serialization;
using WolvenKit.App.Models.ProjectManagement.Project;
using OriginalMetadata = WolvenKit.App.Services.ProjectManager.CP77Mod;
using Xunit;

namespace WolvenKit.Tests;

public class MetadataReuseTests
{
    [Fact]
    public void OriginalDtoPreservesXmlContractAndOrdersDistinctOpenFiles()
    {
        var project = new Cp77Project("/local/mod.cpmodproj", "Example", "ExampleMod")
        {
            Author = "Test",
            Email = "test@example.invalid",
            Version = "1.2",
            Description = "Description",
            ModIoId = 12,
            ModIoLogo = "logo.png",
            OpenProjectFiles = new() { [new DateTime(2020, 1, 3)] = @"archive\b.ent", [new DateTime(2020, 1, 1)] = @"archive\a.ent", [new DateTime(2020, 1, 2)] = @"archive\a.ent" }
        };
        var original = new OriginalMetadata(project);
        Assert.Equal(new[] { @"archive\a.ent", @"archive\b.ent" }, original.OpenProjectFiles);
        var serializer = new XmlSerializer(typeof(OriginalMetadata));
        using var stream = new MemoryStream(); serializer.Serialize(stream, original);
        stream.Position = 0; var xml = System.Xml.Linq.XDocument.Load(stream);
        Assert.Equal("CP77Mod", xml.Root!.Name.LocalName);
        Assert.Equal("ExampleMod", xml.Root.Element("ModName")!.Value);
        Assert.Equal(2, xml.Root.Elements("OpenProjectFiles").Count());
        stream.Position = 0; var read = Assert.IsType<OriginalMetadata>(serializer.Deserialize(stream));
        Assert.Equal(12, read.ModIoId); Assert.Equal("Test", read.Author);
    }

    [Fact]
    public void MetadataStateGettersNeverCreateProjectDirectories()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "phase2-inputs", Guid.NewGuid() + ".cpmodproj");
        var metadata = new Cp77Project(path, "Missing", "Missing");
        Assert.Equal(path, metadata.Location); Assert.False(File.Exists(path));
    }
}
