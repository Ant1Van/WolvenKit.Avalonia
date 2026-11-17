using System.Xml.Linq;
using WolvenKit.Projects;
using Xunit;

namespace WolvenKit.Tests;

public class ProjectStoreTests
{
    [Fact]
    public async Task CheckoutWithoutAuditReportsProtectsBothDependencyDirectories()
    {
        var workspace = Folder();
        var checkout = Path.Combine(workspace, "WolvenKit.Avalonia");
        var app = Directory.CreateDirectory(Path.Combine(checkout, "artifacts", "app"));
        File.WriteAllText(Path.Combine(checkout, "WolvenKit.Avalonia.slnx"), "<Solution />");
        var store = ProjectStore.CreateDefault(app.FullName);

        foreach (var dependency in new[] { "upstream", "native-audit" })
        {
            var directory = Directory.CreateDirectory(Path.Combine(workspace, dependency));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => store.CreateNewAsync(directory.FullName, new("Example", "Example")));
            Assert.Empty(directory.EnumerateFileSystemInfos());
        }

        if (OperatingSystem.IsMacOSVersionAtLeast(27) &&
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64)
        {
            var allowed = Directory.CreateDirectory(Path.Combine(workspace, "Projects")).FullName;
            var newProject = await store.CreateNewAsync(allowed, new("Example", "Example"));
            Assert.True(File.Exists(newProject.FilePath));
        }
    }

    [Fact]
    public async Task MetadataOutsideGameCannotResolveItsLegacyRootIntoProtectedGame()
    {
        var root = Folder(); var game = Path.Combine(root, "Game"); Directory.CreateDirectory(game);
        var file = Path.Combine(root, "Game.cpmodproj"); await File.WriteAllTextAsync(file, "<CP77Mod><Name>Game</Name></CP77Mod>");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new ProjectStore([game]).OpenAsync(file));
        Assert.Empty(Directory.EnumerateFileSystemEntries(game));
    }
    [Fact]
    public async Task OriginalNullableOpenFileElementMeansNoDocumentToOpen()
    {
        var file = Path.Combine(Folder(), "Example.cpmodproj"); await File.WriteAllTextAsync(file, "<CP77Mod xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance'><Name>Example</Name><OpenProjectFiles xsi:nil='true'/></CP77Mod>");
        var project = await new ProjectStore([]).OpenAsync(file); Assert.Empty(project.Metadata.OpenFiles!);
    }
    [Fact]
    public async Task ExistingSourceSymlinkCannotRedirectProjectIntoGame()
    {
        var root = Folder(); var game = Folder(); Directory.CreateSymbolicLink(Path.Combine(root, "source"), game);
        var file = Path.Combine(root, "Example.cpmodproj");
        await File.WriteAllTextAsync(file, "<CP77Mod><Name>Example</Name></CP77Mod>");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new ProjectStore([game]).OpenAsync(file));
        Assert.Empty(Directory.EnumerateFileSystemEntries(game));
    }
    private static string Folder()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "phase2-inputs", Guid.NewGuid().ToString());
        Directory.CreateDirectory(path); return path;
    }
    [Fact]
    public async Task A06CanceledSavePreservesOriginalAndLeavesNoStagingFile()
    {
        var store = new ProjectStore([]);
        var file = Path.Combine(Folder(), "Example.cpmodproj");
        var project = await ProjectFixture.CreateAsync(store, file, new("Example", "Example"));
        var before = File.ReadAllBytes(file);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.SaveAsync(project, project.Metadata with { Version = "2" }, canceled.Token));
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Same(project, store.Current);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file)!, ".wk-*"));
    }

    [Fact]
    public async Task CreateOpenAndSaveOriginalProjectFormat()
    {
        var store = new ProjectStore([]); var file = Path.Combine(Folder(), "Example.cpmodproj");
        var project = await ProjectFixture.CreateAsync(store, file, new("Example", "ExampleMod", Author: "Author"));
        Assert.Equal(project, store.Current);
        Assert.True(Directory.Exists(Path.Combine(project.SourcePath, "archive")));
        Assert.Equal("CP77Mod", XDocument.Load(file).Root!.Name.LocalName);
        var reopened = await store.OpenAsync(file);
        var saved = await store.SaveAsync(reopened, reopened.Metadata with { Version = "2", Description = "Updated" });
        Assert.Equal("2", (await store.OpenAsync(file)).Metadata.Version);
        Assert.Equal("Updated", saved.Metadata.Description);
    }
    [Fact]
    public async Task OpeningLegacyProjectDoesNotCreateOrMigrateDirectories()
    {
        var root = Folder(); var old = Path.Combine(root, "Legacy", "files", "Mod"); Directory.CreateDirectory(old);
        var file = Path.Combine(root, "Legacy.cpmodproj"); await File.WriteAllTextAsync(file, "<CP77Mod><Name>Legacy</Name></CP77Mod>");
        var before = File.ReadAllBytes(file); var project = await new ProjectStore([]).OpenAsync(file);
        Assert.Equal(Path.GetDirectoryName(old), project.SourcePath);
        Assert.False(Directory.Exists(Path.Combine(root, "Legacy", "source")));
        Assert.Equal(before, File.ReadAllBytes(file)); Assert.Equal("Legacy", project.Metadata.ModName);
    }
    [Fact]
    public async Task SavePreservesUnknownMetadataAndRejectsExternalChanges()
    {
        var file = Path.Combine(Folder(), "Example.cpmodproj");
        await File.WriteAllTextAsync(file, "<CP77Mod custom='keep'><Name>Example</Name><FutureOption enabled='true'/></CP77Mod>");
        var store = new ProjectStore([]); var project = await store.OpenAsync(file);
        project = await store.SaveAsync(project, project.Metadata with { Author = "User" });
        var xml = XDocument.Load(file); Assert.NotNull(xml.Root!.Element("FutureOption")); Assert.Equal("keep", xml.Root.Attribute("custom")!.Value);
        await File.AppendAllTextAsync(file, "\n");
        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(project, project.Metadata with { Version = "3" }));
    }
    [Fact]
    public async Task InvalidMissingAndOversizedMetadataAreControlledFailures()
    {
        var store = new ProjectStore([]); var file = Path.Combine(Folder(), "Bad.cpmodproj");
        await Assert.ThrowsAsync<FileNotFoundException>(() => store.OpenAsync(file));
        await File.WriteAllTextAsync(file, "<!DOCTYPE CP77Mod [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><CP77Mod><Name>&x;</Name></CP77Mod>");
        await Assert.ThrowsAsync<InvalidDataException>(() => store.OpenAsync(file));
        await File.WriteAllTextAsync(file, "<Other/>"); await Assert.ThrowsAsync<InvalidDataException>(() => store.OpenAsync(file));
        await File.WriteAllTextAsync(file, new string('x', 1024 * 1024 + 1)); await Assert.ThrowsAsync<InvalidDataException>(() => store.OpenAsync(file));
        Assert.Null(store.Current);
    }
    [Fact]
    public async Task ProtectedGameRootAndSymlinkProjectsCannotBeWritten()
    {
        var game = Folder(); var store = new ProjectStore([game]);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.CreateNewAsync(game, new("Bad", "Bad")));
        var root = Folder(); var link = Path.Combine(root, "game-link"); Directory.CreateSymbolicLink(link, game);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new ProjectStore([]).CreateNewAsync(link, new("Bad", "Bad")));
        Assert.Empty(Directory.EnumerateFiles(game));
    }
    [Theory]
    [InlineData("../Bad")]
    [InlineData("Bad\\Path")]
    [InlineData("CON")]
    [InlineData("Bad:")]
    public async Task ProjectNamesArePortableAndNotPaths(string name)
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => new ProjectStore([]).CreateNewAsync(Folder(), new(name, "Bad")));
    }
    [Fact]
    public async Task ProjectDirectoryEnumerationIsPagedAndRejectsTraversal()
    {
        var store = new ProjectStore([]); var p = await ProjectFixture.CreateAsync(store, Path.Combine(Folder(), "Example.cpmodproj"), new("Example", "Example"));
        for (var i = 0; i < 5; i++) await File.WriteAllTextAsync(Path.Combine(p.SourcePath, "archive", $"item{i}.ent"), "fixture");
        var files = store.ListDirectory(p, "source\\archive", 2, 2);
        Assert.Equal(2, files.Entries.Count); Assert.Equal(5, files.Total); Assert.EndsWith("item2.ent", files.Entries[0].RelativePath);
        Assert.Throws<UnauthorizedAccessException>(() => store.ListDirectory(p, "../", 0, 10));
        store.Close(); Assert.Null(store.Current);
    }
    [Fact]
    public async Task CancelledCreateDoesNotWriteMetadata()
    {
        var file = Path.Combine(Folder(), "Example.cpmodproj"); using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ProjectStore([]).CreateNewAsync(Path.GetDirectoryName(file)!, new("Example", "Example"), cts.Token)); Assert.False(File.Exists(file));
    }
}
