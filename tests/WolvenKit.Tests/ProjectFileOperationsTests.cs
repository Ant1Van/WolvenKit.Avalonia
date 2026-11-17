using WolvenKit.Projects;
using Xunit;

namespace WolvenKit.Tests;

public sealed class ProjectFileOperationsTests
{
    [Fact]
    public async Task WizardPreviewIsReadOnlyAndCreatesAllFourUpstreamFiles()
    {
        if (!Mac()) return;
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        await ProjectFixture.CreateAsync(store, Path.Combine(fixture.Root, "Mod.cpmodproj"), new("Mod", "MyMod", "Author"));
        using var files = store.OpenFileOperations();
        var actions = new[]
        {
            new ProjectMutation(ProjectMutationKind.NewFile, "", NewFile: ProjectNewFileType.TweakXl, UseAuthorDirectory: true),
            new ProjectMutation(ProjectMutationKind.NewFile, "", NewFile: ProjectNewFileType.ArchiveXl),
            new ProjectMutation(ProjectMutationKind.NewFile, "", NewFile: ProjectNewFileType.Redscript),
            new ProjectMutation(ProjectMutationKind.NewFile, "", NewFile: ProjectNewFileType.CetLua)
        };
        var plan = await files.PreviewAsync(actions);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(fixture.Root, "source/resources")));
        var result = await files.ApplyAsync(plan);
        Assert.Equal(ProjectOperationState.Completed, result.State);
        foreach (var relative in new[] {
            "r6/tweaks/Author/untitled.yaml", "Mod.archive.xl", "r6/scripts/MyMod/untitled.reds",
            "bin/x64/plugins/cyber_engine_tweaks/mods/init.lua" })
            Assert.Equal(0, new FileInfo(Path.Combine(fixture.Root, "source/resources", relative)).Length);
    }

    [Fact]
    public async Task CopyKeepBothAndStaleRenameProduceAnHonestPartialResult()
    {
        if (!Mac()) return;
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        await ProjectFixture.CreateAsync(store, Path.Combine(fixture.Root, "Mod.cpmodproj"), new("Mod", "Mod"));
        using var files = store.OpenFileOperations();
        var directory = Path.Combine(fixture.Root, "source/archive");
        File.WriteAllText(Path.Combine(directory, "source.mesh"), "source");
        File.WriteAllText(Path.Combine(directory, "copy.mesh"), "old");
        File.WriteAllText(Path.Combine(directory, "copy_copy.mesh"), "also old");
        var plan = await files.PreviewAsync([
            new(ProjectMutationKind.Copy, "source/archive/source.mesh", "source/archive/copy.mesh"),
            new(ProjectMutationKind.Rename, "source/archive/source.mesh", "source/archive/renamed.mesh")
        ]);
        Assert.Equal(ProjectItemState.Conflict, plan.Items[0].State);
        Assert.True(plan.Items[1].ChangesDepotPath);
        File.WriteAllText(Path.Combine(directory, "source.mesh"), "new");
        // Fresh copy from a different source, stale source retained for the rename row.
        var fresh = await files.PreviewAsync([
            new(ProjectMutationKind.Copy, "source/archive/copy.mesh", "source/archive/copy_copy.mesh"),
            new(ProjectMutationKind.Rename, "source/archive/source.mesh", "source/archive/renamed.mesh")
        ]);
        File.WriteAllText(Path.Combine(directory, "source.mesh"), "now newer");
        var result = await files.ApplyAsync(fresh, new Dictionary<int, ProjectConflictDecision> { [0] = ProjectConflictDecision.KeepBoth },
            confirmDepotPathChange: true);
        Assert.Equal(ProjectOperationState.Partial, result.State);
        Assert.Equal(ProjectItemState.Applied, result.Items[0].State);
        Assert.Equal(ProjectItemState.Conflict, result.Items[1].State);
        Assert.Equal("old", File.ReadAllText(Path.Combine(directory, "copy_copy_copy.mesh")));
        Assert.Equal("also old", File.ReadAllText(Path.Combine(directory, "copy_copy.mesh")));
        Assert.Equal("now newer", File.ReadAllText(Path.Combine(directory, "source.mesh")));
    }

    [Fact]
    public async Task MutationCannotTargetProjectMetadataOrOverwriteACollision()
    {
        if (!Mac()) return;
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        var metadata = Path.Combine(fixture.Root, "Mod.cpmodproj");
        await ProjectFixture.CreateAsync(store, metadata, new("Mod", "Mod"));
        using var files = store.OpenFileOperations();
        File.WriteAllText(Path.Combine(fixture.Root, "source/resources/file"), "data");
        var plan = await files.PreviewAsync([
            new(ProjectMutationKind.Copy, "source/resources/file", "Mod.cpmodproj"),
            new(ProjectMutationKind.Copy, "source/resources/file", "source/resources/file")
        ]);
        Assert.Equal(ProjectItemState.Failed, plan.Items[0].State);
        var result = await files.ApplyAsync(plan, new Dictionary<int, ProjectConflictDecision> { [1] = ProjectConflictDecision.Replace });
        Assert.Equal(ProjectItemState.Unsupported, result.Items[1].State);
        Assert.Equal("data", File.ReadAllText(Path.Combine(fixture.Root, "source/resources/file")));
        Assert.Contains("<CP77Mod", File.ReadAllText(metadata), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExternalCopyDoesNotRemoveItsSourceAndExternalMoveIsUnsupported()
    {
        if (!Mac()) return;
        using var fixture = new Fixture();
        using var external = new Fixture();
        var input = Path.Combine(external.Root, "input.txt");
        File.WriteAllText(input, "external bytes");
        var store = new ProjectStore([]);
        await ProjectFixture.CreateAsync(store, Path.Combine(fixture.Root, "Mod.cpmodproj"), new("Mod", "Mod"));
        using var files = store.OpenFileOperations();
        var plan = await files.PreviewAsync([
            new(ProjectMutationKind.ExternalCopy, input, "source/resources/input.txt"),
            new(ProjectMutationKind.ExternalMove, input, "source/resources/move.txt")
        ]);
        var result = await files.ApplyAsync(plan);
        Assert.Equal(ProjectOperationState.Partial, result.State);
        Assert.Equal(ProjectItemState.Applied, result.Items[0].State);
        Assert.Equal(ProjectItemState.Unsupported, result.Items[1].State);
        Assert.Equal("external bytes", File.ReadAllText(input));
        Assert.Equal("external bytes", File.ReadAllText(Path.Combine(fixture.Root, "source/resources/input.txt")));
    }

    [Fact]
    public async Task SystemTrashReturnsARecoveryPathAndLeavesTheProjectSection()
    {
        if (!Mac()) return;
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        await ProjectFixture.CreateAsync(store, Path.Combine(fixture.Root, "Mod.cpmodproj"), new("Mod", "Mod"));
        using var files = store.OpenFileOperations();
        var section = Path.Combine(fixture.Root, "source/resources");
        var name = "wk-a07-trash-" + Guid.NewGuid().ToString("N") + ".txt";
        File.WriteAllText(Path.Combine(section, name), "trash fixture");
        var plan = await files.PreviewAsync([new(ProjectMutationKind.Trash, "source/resources")]);
        var result = await files.ApplyAsync(plan);
        var item = Assert.Single(result.Items);
        Assert.True(item.State == ProjectItemState.Applied, item.Reason);
        Assert.NotNull(item.RecoveryPath);
        try
        {
            Assert.Equal(name, Path.GetFileName(item.RecoveryPath));
            Assert.Equal("trash fixture", File.ReadAllText(item.RecoveryPath));
            Assert.Empty(Directory.EnumerateFileSystemEntries(section));
        }
        finally
        {
            // This test only removes its own uniquely named disposable fixture.
            File.Delete(item.RecoveryPath);
        }
    }

    [Fact]
    public async Task PlansCannotBeReplayedAndArchiveRenameRequiresConfirmation()
    {
        if (!Mac()) return;
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        await ProjectFixture.CreateAsync(store, Path.Combine(fixture.Root, "Mod.cpmodproj"), new("Mod", "Mod"));
        using var files = store.OpenFileOperations();
        var source = Path.Combine(fixture.Root, "source/archive/Before.mesh");
        File.WriteAllText(source, "data");
        var request = new ProjectMutation(ProjectMutationKind.Rename, "source/archive/Before.mesh", "source/archive/before.mesh");
        var plan = await files.PreviewAsync([request]);
        Assert.Equal(ProjectOperationState.Conflict, (await files.ApplyAsync(plan)).State);
        Assert.Equal(ProjectOperationState.Conflict, (await files.ApplyAsync(plan, confirmDepotPathChange: true)).State);
        Assert.Equal("Before.mesh", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(Path.GetDirectoryName(source)!))));
        var fresh = await files.PreviewAsync([request]);
        Assert.Equal(ProjectOperationState.Completed, (await files.ApplyAsync(fresh, confirmDepotPathChange: true)).State);
        Assert.Equal("before.mesh", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(Path.GetDirectoryName(source)!))));
    }

    [Fact]
    public async Task ANewlyProtectedDescendantPreventsMovingItsParent()
    {
        if (!Mac()) return;
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        await ProjectFixture.CreateAsync(store, Path.Combine(fixture.Root, "Mod.cpmodproj"), new("Mod", "Mod"));
        using var files = store.OpenFileOperations();
        var child = Directory.CreateDirectory(Path.Combine(fixture.Root, "source/resources/parent/protected")).FullName;
        File.WriteAllText(Path.Combine(child, "keep"), "data");
        var plan = await files.PreviewAsync([
            new ProjectMutation(ProjectMutationKind.Move, "source/resources/parent", "source/resources/elsewhere")
        ]);
        Assert.Equal(ProjectItemState.Ready, Assert.Single(plan.Items).State);
        store.ProtectDirectory(child);
        var result = await files.ApplyAsync(plan);
        Assert.Equal(ProjectOperationState.Failed, result.State);
        Assert.Equal("data", File.ReadAllText(Path.Combine(child, "keep")));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "source/resources/elsewhere")));
    }

    [Fact]
    public async Task CancelAndClosedSessionLeaveThePreviewReadOnly()
    {
        if (!Mac()) return;
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        await ProjectFixture.CreateAsync(store, Path.Combine(fixture.Root, "Mod.cpmodproj"), new("Mod", "Mod"));
        using var files = store.OpenFileOperations();
        var folder = Path.Combine(fixture.Root, "source/resources");
        var request = new ProjectMutation(ProjectMutationKind.CreateFolder, "source/resources/missing");
        var canceled = await files.PreviewAsync([request]);
        var cancelResult = await files.ApplyAsync(canceled, token: new CancellationToken(canceled: true));
        Assert.Equal(ProjectOperationState.Canceled, cancelResult.State);
        Assert.Equal(ProjectItemState.NotRun, Assert.Single(cancelResult.Items).State);

        var obsolete = await files.PreviewAsync([request]);
        store.Close();
        var result = await files.ApplyAsync(obsolete);
        Assert.Equal(ProjectOperationState.Conflict, result.State);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Fact]
    public async Task AFileCreatedAfterPreviewIsNeverReplaced()
    {
        if (!Mac()) return;
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        await ProjectFixture.CreateAsync(store, Path.Combine(fixture.Root, "Mod.cpmodproj"), new("Mod", "Mod"));
        using var files = store.OpenFileOperations();
        var request = new ProjectMutation(ProjectMutationKind.NewFile, "example", NewFile: ProjectNewFileType.ArchiveXl);
        var plan = await files.PreviewAsync([request]);
        Assert.Equal(ProjectItemState.Ready, Assert.Single(plan.Items).State);
        var target = Path.Combine(fixture.Root, "source/resources/example.archive.xl");
        File.WriteAllText(target, "keep these bytes");
        var result = await files.ApplyAsync(plan);
        Assert.Equal(ProjectOperationState.Conflict, result.State);
        Assert.Equal("keep these bytes", File.ReadAllText(target));

        var keep = await files.PreviewAsync([request]);
        var applied = await files.ApplyAsync(keep, new Dictionary<int, ProjectConflictDecision> { [0] = ProjectConflictDecision.KeepBoth });
        Assert.Equal(ProjectOperationState.Completed, applied.State);
        Assert.Equal(0, new FileInfo(Path.Combine(fixture.Root, "source/resources/example_copy.archive.xl")).Length);
        Assert.Equal("keep these bytes", File.ReadAllText(target));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    public async Task CollisionCountDoesNotChangeNoClobberDecisions(int count)
    {
        if (!Mac()) return;
        using var fixture = new Fixture();
        var store = new ProjectStore([]);
        await ProjectFixture.CreateAsync(store, Path.Combine(fixture.Root, "Mod.cpmodproj"), new("Mod", "Mod"));
        using var files = store.OpenFileOperations();
        var resources = Path.Combine(fixture.Root, "source/resources");
        File.WriteAllText(Path.Combine(resources, "source.txt"), "copy bytes");
        var requests = Enumerable.Range(0, count).Select(i =>
        {
            File.WriteAllText(Path.Combine(resources, $"target{i}.txt"), "occupied bytes");
            return new ProjectMutation(ProjectMutationKind.Copy, "source/resources/source.txt", $"source/resources/target{i}.txt");
        }).ToArray();

        var plan = await files.PreviewAsync(requests);
        Assert.All(plan.Items, item => Assert.Equal(ProjectItemState.Conflict, item.State));
        var decisions = Enumerable.Range(0, count).ToDictionary(i => i, i => (i % 3) switch
        {
            0 => ProjectConflictDecision.KeepBoth,
            1 => ProjectConflictDecision.Replace,
            _ => ProjectConflictDecision.Skip
        });
        var applied = await files.ApplyAsync(plan, decisions);
        Assert.Equal(count == 1 ? ProjectOperationState.Completed : ProjectOperationState.Partial, applied.State);
        for (var i = 0; i < count; i++)
        {
            Assert.Equal("occupied bytes", File.ReadAllText(Path.Combine(resources, $"target{i}.txt")));
            var duplicate = Path.Combine(resources, $"target{i}_copy.txt");
            var item = applied.Items[i];
            if (i % 3 == 0)
            {
                Assert.Equal(ProjectItemState.Applied, item.State);
                Assert.Equal("copy bytes", File.ReadAllText(duplicate));
            }
            else
            {
                Assert.Equal(i % 3 == 1 ? ProjectItemState.Unsupported : ProjectItemState.Skipped, item.State);
                Assert.False(File.Exists(duplicate));
            }
        }
    }

    private static bool Mac() => OperatingSystem.IsMacOSVersionAtLeast(27) &&
        System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64;

    private sealed class Fixture : IDisposable
    {
        internal Fixture()
        {
            var path = Directory.CreateTempSubdirectory("wk-a07-operations-").FullName;
            Root = path.StartsWith("/var/", StringComparison.Ordinal) ? "/private" + path : path;
        }
        internal string Root { get; }
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
