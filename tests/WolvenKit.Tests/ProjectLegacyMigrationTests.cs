using System.Runtime.InteropServices;
using WolvenKit.Projects;
using Xunit;

namespace WolvenKit.Tests;

public sealed class ProjectLegacyMigrationTests
{
    private static bool HasBackend => OperatingSystem.IsMacOSVersionAtLeast(27) && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    [Fact]
    public async Task PreviewAndCancelDoNotChangeDiskAndApplyFollowsUpstreamOrder()
    {
        if (!HasBackend) return;
        using var fixture = new Checkpoint4Fixture("wk-legacy-");
        var file = Create(fixture.Path, "Example.cpmodproj", "<CP77Mod><Name>Example</Name><ModName>Display Name</ModName><Author>Test Author</Author></CP77Mod>");
        Create(fixture.Path, "files/tweaks/root.yaml", "yaml");
        Create(fixture.Path, "files/scripts/inner/file.reds", "reds");
        Create(fixture.Path, "files/archiveXL/file.xl", "xl");
        Create(fixture.Path, "files/resources/existing.yaml", "existing");
        Create(fixture.Path, "fileTreeState.json", "{}");
        Directory.CreateDirectory(Path.Combine(fixture.Path, "files", "Raw"));
        Directory.CreateDirectory(Path.Combine(fixture.Path, "files", "Mod"));
        var before = Snapshot(fixture.Path);

        var store = new ProjectStore([]);
        await store.OpenAsync(file);
        using var migration = store.OpenLegacyMigration();
        var plan = await migration.PreviewAsync(useAuthorDirectory: true);
        Assert.EndsWith("files/Raw", plan.Layout.RawPath);
        Assert.EndsWith("files/Mod", plan.Layout.ArchivePath);
        Assert.Contains(plan.Items, item => item.Source == "files/tweaks/root.yaml" && item.Destination == "files/resources/root.yaml");
        Assert.Contains(plan.Items, item => item.Source == "files/resources/root.yaml" &&
            item.Destination == "files/resources/r6/tweaks/test_author/root.yaml" && item.DependsOn.Count != 0);
        Assert.Equal(before, Snapshot(fixture.Path));
        var canceled = await migration.ApplyAsync(plan, confirmed: false);
        Assert.Equal(ProjectOperationState.Canceled, canceled.State);
        Assert.Equal(before, Snapshot(fixture.Path));

        var result = await migration.ApplyAsync(await migration.PreviewAsync(true), confirmed: true);
        Assert.Equal(ProjectOperationState.Completed, result.State);
        Assert.All(result.Items, item => Assert.Equal(ProjectItemState.Applied, item.State));
        Assert.Equal("yaml", File.ReadAllText(Path.Combine(fixture.Path, "files/resources/r6/tweaks/test_author/root.yaml")));
        Assert.Equal("existing", File.ReadAllText(Path.Combine(fixture.Path, "files/resources/r6/tweaks/test_author/existing.yaml")));
        Assert.Equal("reds", File.ReadAllText(Path.Combine(fixture.Path, "files/resources/inner/file.reds")));
        Assert.Equal("xl", File.ReadAllText(Path.Combine(fixture.Path, "files/resources/file.xl")));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(fixture.Path, ".projectFiles/fileTreeState.json")));
        Assert.Empty((await migration.PreviewAsync(true)).Items);
    }

    [Fact]
    public async Task PartialMigrationPreservesLateCollisionAndBothStateFilesAndCanResume()
    {
        if (!HasBackend) return;
        using var fixture = new Checkpoint4Fixture("wk-legacy-partial-");
        var file = Create(fixture.Path, "Example.cpmodproj", "<CP77Mod><Name>Example</Name></CP77Mod>");
        var source = Create(fixture.Path, "source/tweaks/blocked.yaml", "old source");
        Create(fixture.Path, "source/scripts/good.reds", "other source");
        var legacy = Create(fixture.Path, "fileTreeState.json", """{"raw":true}""");
        var modern = Create(fixture.Path, ".projectFiles/fileTreeState.json", "{}");
        var store = new ProjectStore([]);
        await store.OpenAsync(file);
        using var migration = store.OpenLegacyMigration();
        Directory.CreateDirectory(Path.Combine(fixture.Path, "source/resources"));
        var plan = await migration.PreviewAsync(false);
        var occupied = Create(fixture.Path, "source/resources/blocked.yaml", "other program");
        var first = await migration.ApplyAsync(plan, confirmed: true);
        Assert.Equal(ProjectOperationState.Partial, first.State);
        Assert.Equal("old source", File.ReadAllText(source));
        Assert.Equal("other program", File.ReadAllText(occupied));
        Assert.Equal("""{"raw":true}""", File.ReadAllText(legacy));
        Assert.Equal("{}", File.ReadAllText(modern));
        Assert.Equal("other source", File.ReadAllText(Path.Combine(fixture.Path, "source/resources/good.reds")));

        File.Delete(occupied);
        File.Delete(modern); // Test owner explicitly resolved the conflict on this fixture.
        var retry = await migration.ApplyAsync(await migration.PreviewAsync(false), confirmed: true);
        Assert.Equal(ProjectOperationState.Completed, retry.State);
        Assert.Equal("old source", File.ReadAllText(Path.Combine(fixture.Path, "source/resources/r6/tweaks/example/blocked.yaml")));
        Assert.False(File.Exists(source));
    }

    [Fact]
    public async Task SymlinkSourcesAndDestinationsAreSkipped()
    {
        if (!HasBackend) return;
        using var fixture = new Checkpoint4Fixture("wk-legacy-symlinks-");
        var file = Create(fixture.Path, "Example.cpmodproj", "<CP77Mod><Name>Example</Name></CP77Mod>");
        var external = Create(fixture.Path, "outside/sentinel.txt", "safe");
        var local = Create(fixture.Path, "source/tweaks/local.yaml", "local");
        Directory.CreateSymbolicLink(Path.Combine(fixture.Path, "source/scripts"), Path.GetDirectoryName(external)!);
        Directory.CreateSymbolicLink(Path.Combine(fixture.Path, "source/resources"), Path.GetDirectoryName(external)!);
        var before = Snapshot(fixture.Path);
        var store = new ProjectStore([]);
        await store.OpenAsync(file);
        using var migration = store.OpenLegacyMigration();
        var preview = await migration.PreviewAsync(false);
        Assert.Contains(preview.Items, item => item.State == ProjectItemState.Unsupported);
        await migration.ApplyAsync(preview, true);
        Assert.Equal("safe", File.ReadAllText(external));
        Assert.Equal("local", File.ReadAllText(local));
        Assert.Equal(before, Snapshot(fixture.Path));
    }

    private static string Create(string root, string relative, string text)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static string[] Snapshot(string root) => Directory.EnumerateFileSystemEntries(root, "*",
        new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
        .Select(path => Path.GetRelativePath(root, path) + (File.Exists(path) ? ":" + Convert.ToHexString(File.ReadAllBytes(path)) : "/"))
        .Order(StringComparer.Ordinal).ToArray();
}
