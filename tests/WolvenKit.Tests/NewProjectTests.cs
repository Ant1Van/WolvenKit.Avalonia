using System.Xml.Linq;
using WolvenKit.Presentation;
using WolvenKit.Projects;
using Xunit;

namespace WolvenKit.Tests;

public sealed class NewProjectTests
{
    private static bool HasBackend => OperatingSystem.IsMacOSVersionAtLeast(27) &&
        System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64;

    [Fact]
    public async Task CreatesExactUpstreamTreeAndReopensAndSavesMetadata()
    {
        if (!HasBackend) return;
        using var fixture = new Fixture();
        var request = new ProjectMetadata(" ExampleMod ", " Example: Display Name ", "Author", "author@example.test", Version: "1.0.0");
        var first = await new ProjectStore([]).CreateNewAsync(fixture.Root, request);
        var expectedRoot = Path.Combine(fixture.Root, "ExampleMod");
        Assert.Equal(expectedRoot, first.RootPath);
        Assert.Equal(Path.Combine(expectedRoot, "ExampleMod.cpmodproj"), first.FilePath);
        Assert.Equal(Path.Combine(expectedRoot, "source"), first.SourcePath);
        Assert.Equal(new[] { ".projectFiles", ".projectFiles/fileTreeState.json", "ExampleMod.cpmodproj",
            "source", "source/archive", "source/raw", "source/resources" }, Tree(expectedRoot));
        Assert.Equal("{}" + Environment.NewLine, File.ReadAllText(Path.Combine(expectedRoot, ".projectFiles/fileTreeState.json")));
        var xml = XDocument.Load(first.FilePath).Root!;
        Assert.Equal("CP77Mod", xml.Name.LocalName);
        Assert.Equal("ExampleMod", (string?)xml.Element("Name"));
        Assert.Equal("Example: Display Name", (string?)xml.Element("ModName"));
        Assert.Equal("Author", (string?)xml.Element("Author"));
        Assert.Equal("author@example.test", (string?)xml.Element("Email"));
        Assert.Equal("1.0.0", (string?)xml.Element("Version"));
        Assert.Equal(-1, (int?)xml.Element("ModIoId"));
        Assert.Empty(first.Metadata.OpenFiles!);

        var freshStore = new ProjectStore([]);
        var reopened = await freshStore.OpenAsync(first.FilePath);
        Assert.Equal(first.Fingerprint, reopened.Fingerprint);
        var tree = Tree(expectedRoot);
        var saved = await freshStore.SaveAsync(reopened, reopened.Metadata with { Author = "Updated" });
        Assert.Equal("Updated", (await new ProjectStore([]).OpenAsync(saved.FilePath)).Metadata.Author);
        Assert.Equal(tree, Tree(expectedRoot));

        var second = await freshStore.CreateNewAsync(fixture.Root, request with { Name = "Second" });
        Assert.Equal(new[] { "ExampleMod", "Second" }, Tree(fixture.Root, SearchOption.TopDirectoryOnly));
        File.WriteAllText(Path.Combine(second.SourcePath, "raw/distinct.txt"), "second only");
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(first.SourcePath, "raw")));
    }

    [Theory]
    [InlineData("directory")]
    [InlineData("file")]
    [InlineData("link")]
    public async Task OccupiedNameIsNeverOverwritten(string kind)
    {
        if (!HasBackend) return;
        using var fixture = new Fixture();
        var occupied = Path.Combine(fixture.Root, "Occupied");
        if (kind == "directory") Directory.CreateDirectory(occupied);
        if (kind == "file") File.WriteAllText(occupied, "untouched");
        if (kind == "link") File.CreateSymbolicLink(occupied, Path.Combine(fixture.Root, "missing"));
        var store = new ProjectStore([]);
        await Assert.ThrowsAnyAsync<IOException>(() => store.CreateNewAsync(fixture.Root, new(" Occupied ", "Display")));
        Assert.Null(store.Current);
        Assert.Equal("Occupied", Assert.Single(Tree(fixture.Root, SearchOption.TopDirectoryOnly)));
        if (kind == "directory") Assert.Empty(Directory.EnumerateFileSystemEntries(occupied));
        if (kind == "file") Assert.Equal("untouched", File.ReadAllText(occupied));
        if (kind == "link") Assert.Equal(Path.Combine(fixture.Root, "missing"), new FileInfo(occupied).LinkTarget);
    }

    [Fact]
    public async Task AConflictAtPublicationKeepsTheOccupiedFileAndReportsVerifiedStaging()
    {
        if (!HasBackend) return;
        using var fixture = new Fixture();
        var occupied = Path.Combine(fixture.Root, "Late");
        var store = new ProjectStore([]);
        var error = await Assert.ThrowsAsync<NewProjectCreationException>(() =>
            store.CreateNewAsync(fixture.Root, new("Late", "Display"), default, () => File.WriteAllText(occupied, "external")));
        Assert.Equal("publishing the project", error.Stage);
        Assert.Equal("external", File.ReadAllText(occupied));
        Assert.Null(store.Current);
        var recovery = Assert.Single(error.RecoveryPaths);
        Assert.True(File.Exists(Path.Combine(recovery, "Late.cpmodproj")));
        Assert.True(Directory.Exists(Path.Combine(recovery, "source/raw")));
    }

    [Fact]
    public async Task CancellationAndInvalidNameLeaveTheParentUntouched()
    {
        if (!HasBackend) return;
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.CreateNewAsync(fixture.Root, new("Example", "Display"), new CancellationToken(true)));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.CreateNewAsync(fixture.Root, new(" ../Outside ", "Display")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Root));
    }

    [Fact]
    public async Task ParentSubstitutionStopsPublicationAndReportsTheMovedCandidate()
    {
        if (!HasBackend) return;
        using var fixture = new Fixture();
        var parent = Directory.CreateDirectory(Path.Combine(fixture.Root, "selected")).FullName;
        var external = Directory.CreateDirectory(Path.Combine(fixture.Root, "external")).FullName;
        var moved = Path.Combine(fixture.Root, "moved");
        var store = new ProjectStore([]);
        var error = await Assert.ThrowsAsync<NewProjectCreationException>(() =>
            store.CreateNewAsync(parent, new("Example", "Display"), default, () =>
            {
                Directory.Move(parent, moved);
                Directory.CreateSymbolicLink(parent, external);
            }));
        Assert.Equal("publishing the project", error.Stage);
        Assert.Empty(Directory.EnumerateFileSystemEntries(external));
        var recovery = Assert.Single(error.RecoveryPaths);
        Assert.StartsWith(moved + Path.DirectorySeparatorChar, recovery);
        Assert.True(File.Exists(Path.Combine(recovery, "Example.cpmodproj")));
        Assert.Null(store.Current);
    }

    [Fact]
    public async Task CancellationBeforePublicationRetainsThePreparedRecovery()
    {
        if (!HasBackend) return;
        using var fixture = new Fixture();
        using var cancellation = new CancellationTokenSource();
        var store = new ProjectStore([]);
        var error = await Assert.ThrowsAsync<NewProjectCreationException>(() =>
            store.CreateNewAsync(fixture.Root, new("Example", "Display"), cancellation.Token, cancellation.Cancel));
        Assert.Equal("publishing the project", error.Stage);
        Assert.IsAssignableFrom<OperationCanceledException>(error.InnerException);
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "Example")));
        Assert.True(File.Exists(Path.Combine(Assert.Single(error.RecoveryPaths), "Example.cpmodproj")));
        Assert.Null(store.Current);
    }

    [Fact]
    public async Task CaseCollisionFollowsTheSelectedVolume()
    {
        if (!HasBackend) return;
        using var fixture = new Fixture(Environment.GetEnvironmentVariable("WK_NEW_PROJECT_TEST_VOLUME"));
        var store = new ProjectStore([]);
        await store.CreateNewAsync(fixture.Root, new("CaseName", "Display"));
        if (Directory.Exists(Path.Combine(fixture.Root, "casename")))
            await Assert.ThrowsAnyAsync<IOException>(() => store.CreateNewAsync(fixture.Root, new("casename", "Second")));
        else
            await store.CreateNewAsync(fixture.Root, new("casename", "Second"));
        Assert.True(File.Exists(Path.Combine(fixture.Root, "CaseName/CaseName.cpmodproj")));
    }

    [Theory]
    [InlineData("everyone deny delete", true)]
    [InlineData("everyone allow read,file_inherit,directory_inherit", false)]
    public async Task FinderStandardParentAclIsAllowedButInheritedAclIsUnsupported(string entry, bool canCreate)
    {
        if (!HasBackend) return;
        using var fixture = new Fixture();
        using var chmod = new System.Diagnostics.Process
        {
            StartInfo = new("/bin/chmod") { UseShellExecute = false }
        };
        foreach (var arg in new[] { "+a", entry, fixture.Root }) chmod.StartInfo.ArgumentList.Add(arg);
        Assert.True(chmod.Start());
        await chmod.WaitForExitAsync();
        Assert.Equal(0, chmod.ExitCode);
        try
        {
            var store = new ProjectStore([]);
            if (canCreate)
                Assert.True(File.Exists((await store.CreateNewAsync(fixture.Root, new("Example", "Display"))).FilePath));
            else
            {
                await Assert.ThrowsAsync<PlatformNotSupportedException>(() =>
                    store.CreateNewAsync(fixture.Root, new("Example", "Display")));
                Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Root));
            }
        }
        finally
        {
            chmod.StartInfo.ArgumentList[0] = "-a";
            Assert.True(chmod.Start());
            await chmod.WaitForExitAsync();
            Assert.Equal(0, chmod.ExitCode);
        }
    }

    [Fact]
    public void WizardTracksTheProjectNameUntilModNameIsEdited()
    {
        var wizard = new NewProjectWizardViewModel("", null, "Author", "author@example.test");
        Assert.Equal("1.0.0", wizard.Version);
        Assert.Equal("Author", wizard.Author);
        Assert.Equal("author@example.test", wizard.Email);
        wizard.ProjectName = "One";
        Assert.Equal("One", wizard.ModName);
        wizard.ModName = "Display";
        wizard.ProjectName = "Two";
        Assert.Equal("Display", wizard.ModName);
    }

    private static string[] Tree(string root, SearchOption scope = SearchOption.AllDirectories) =>
        Directory.EnumerateFileSystemEntries(root, "*", scope)
            .Select(path => Path.GetRelativePath(root, path)).Order(StringComparer.Ordinal).ToArray();

    private sealed class Fixture : IDisposable
    {
        internal string Root { get; }

        internal Fixture(string? parent = null)
        {
            var path = parent is null ? Directory.CreateTempSubdirectory("wk-a07-new-").FullName :
                Directory.CreateDirectory(Path.Combine(parent, "wk-a07-new-" + Guid.NewGuid().ToString("N"))).FullName;
            Root = path.StartsWith("/var/", StringComparison.Ordinal) ? "/private" + path : path;
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
