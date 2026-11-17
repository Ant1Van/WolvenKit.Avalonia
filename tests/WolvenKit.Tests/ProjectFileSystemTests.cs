using WolvenKit.Projects;
using Xunit;

namespace WolvenKit.Tests;

public sealed class ProjectFileSystemTests
{
    [Fact]
    public void MacWorkspaceRejectsARecreatedRootAndInvalidatesItsSession()
    {
        if (!CanExerciseMacWorkspace())
            return;
        using var fixture = new Fixture();
        using var fileSystem = ProjectFileSystem.Open(fixture.Root, 17);
        Assert.Equal(17, fileSystem.Generation);
        var moved = fixture.Root + "-moved";
        Directory.Move(fixture.Root, moved);
        Directory.CreateDirectory(fixture.Root);
        Assert.Throws<WorkspaceConflictException>(() => fileSystem.CreateEmpty("wrong.yaml"));
        Directory.Delete(fixture.Root);
        Directory.Move(moved, fixture.Root);
        Assert.Throws<WorkspaceConflictException>(() => fileSystem.CreateEmpty("still-invalid.yaml"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Root));
    }

    [Fact]
    public void MacExclusiveCreateRejectsExistingFileAndIntermediateSymlink()
    {
        if (!CanExerciseMacWorkspace())
            return;
        using var fixture = new Fixture();
        using var fileSystem = ProjectFileSystem.Open(fixture.Root, 1);
        Directory.CreateDirectory(Path.Combine(fixture.Root, "sub"));
        Directory.CreateSymbolicLink(Path.Combine(fixture.Root, "escape"), fixture.Outside);
        fileSystem.CreateEmpty("sub/new.yaml");
        var created = Path.Combine(fixture.Root, "sub", "new.yaml");
        Assert.Equal(0, new FileInfo(created).Length);
        if (!OperatingSystem.IsWindows())
        {
            var denied = UnixFileMode.SetUser | UnixFileMode.SetGroup | UnixFileMode.StickyBit |
                UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute |
                UnixFileMode.GroupWrite | UnixFileMode.OtherWrite;
            Assert.Equal((UnixFileMode)0, File.GetUnixFileMode(created) & denied);
        }
        File.WriteAllText(Path.Combine(fixture.Root, "sub", "new.yaml"), "original");
        Assert.Throws<WorkspaceConflictException>(() => fileSystem.CreateEmpty("sub/new.yaml"));
        Assert.Throws<UnauthorizedAccessException>(() => fileSystem.CreateEmpty("escape/new.yaml"));
        Assert.Equal("original", File.ReadAllText(Path.Combine(fixture.Root, "sub", "new.yaml")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Outside));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MacCaseOnlyRenameUsesTheOriginalObject(bool directory)
    {
        if (!CanExerciseMacWorkspace())
            return;
        using var fixture = new Fixture();
        using var fileSystem = ProjectFileSystem.Open(fixture.Root, 1);
        var source = Path.Combine(fixture.Root, "MixedName");
        if (directory)
            Directory.CreateDirectory(source);
        else
            File.WriteAllText(source, "original bytes");
        var expected = fileSystem.Capture("MixedName", CancellationToken.None);
        fileSystem.Rename("MixedName", "mixedname", expected, CancellationToken.None);
        Assert.Equal("mixedname", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(fixture.Root))));
        var after = fileSystem.Capture("mixedname", CancellationToken.None);
        Assert.Equal(expected.Inode, after.Inode);
        Assert.Equal(expected.Hash, after.Hash);
    }

    [Fact]
    public void MacRenameRejectsStaleContentOccupiedTargetsAndSymlinkTargets()
    {
        if (!CanExerciseMacWorkspace())
            return;
        using var fixture = new Fixture();
        using var fileSystem = ProjectFileSystem.Open(fixture.Root, 1);
        File.WriteAllText(Path.Combine(fixture.Root, "source"), "v1");
        var expected = fileSystem.Capture("source", CancellationToken.None);
        File.WriteAllText(Path.Combine(fixture.Root, "source"), "v2");
        Assert.Throws<WorkspaceConflictException>(() => fileSystem.Rename("source", "result", expected, CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(fixture.Root, "result")));
        var current = fileSystem.Capture("source", CancellationToken.None);
        File.WriteAllText(Path.Combine(fixture.Root, "result"), "occupied");
        Assert.Throws<WorkspaceConflictException>(() => fileSystem.Rename("source", "result", current, CancellationToken.None));
        Directory.CreateSymbolicLink(Path.Combine(fixture.Root, "escape"), fixture.Outside);
        Assert.Throws<UnauthorizedAccessException>(() => fileSystem.Rename("source", "escape/result", current, CancellationToken.None));
        Assert.Equal("occupied", File.ReadAllText(Path.Combine(fixture.Root, "result")));
        Assert.Equal("v2", File.ReadAllText(Path.Combine(fixture.Root, "source")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Outside));
    }

    [Fact]
    public void MacCopyUsesVerifiedBytesAndNeverReplacesAnOccupiedTarget()
    {
        if (!CanExerciseMacWorkspace())
            return;
        using var fixture = new Fixture();
        using var fileSystem = ProjectFileSystem.Open(fixture.Root, 1);
        var source = Path.Combine(fixture.Root, "source");
        var target = Path.Combine(fixture.Root, "copy");
        File.WriteAllText(source, "original");
        var expected = fileSystem.Capture("source", CancellationToken.None);
        fileSystem.Copy("source", "copy", expected, CancellationToken.None);
        Assert.Equal("original", File.ReadAllText(target));
        var copy = fileSystem.Capture("copy", CancellationToken.None);
        Assert.NotEqual(expected.Inode, copy.Inode);
        Assert.Equal(expected.Hash, copy.Hash);
        Assert.Throws<WorkspaceConflictException>(() => fileSystem.Copy("source", "copy", expected, CancellationToken.None));
        Assert.Equal(copy, fileSystem.Capture("copy", CancellationToken.None));
        Assert.Equal(2, Directory.GetFileSystemEntries(fixture.Root).Length);
    }

    [Fact]
    public void MacCopyRejectsSameInodeContentChangesAndCanceledRequests()
    {
        if (!CanExerciseMacWorkspace())
            return;
        using var fixture = new Fixture();
        using var fileSystem = ProjectFileSystem.Open(fixture.Root, 1);
        var source = Path.Combine(fixture.Root, "source");
        File.WriteAllText(source, "old");
        var expected = fileSystem.Capture("source", CancellationToken.None);
        var time = File.GetLastWriteTimeUtc(source);
        File.WriteAllText(source, "new");
        File.SetLastWriteTimeUtc(source, time);
        var edited = fileSystem.Capture("source", CancellationToken.None);
        Assert.Equal(expected.Inode, edited.Inode);
        Assert.Equal(expected.Size, edited.Size);
        Assert.NotEqual(expected.Hash, edited.Hash);
        Assert.Throws<WorkspaceConflictException>(() => fileSystem.Copy("source", "copy", expected, CancellationToken.None));
        Assert.ThrowsAny<OperationCanceledException>(() => fileSystem.Copy("source", "copy", edited, new CancellationToken(true)));
        Assert.Equal(source, Assert.Single(Directory.GetFileSystemEntries(fixture.Root)));
    }

    [Fact]
    public void MacNestedDirectoryCreateDoesNotFollowLinksOrReplaceFiles()
    {
        if (!CanExerciseMacWorkspace())
            return;
        using var fixture = new Fixture();
        using var fileSystem = ProjectFileSystem.Open(fixture.Root, 1);
        Directory.CreateDirectory(Path.Combine(fixture.Root, "parent"));
        Directory.CreateSymbolicLink(Path.Combine(fixture.Root, "escape"), fixture.Outside);
        File.WriteAllText(Path.Combine(fixture.Root, "parent", "occupied"), "existing");
        fileSystem.CreateDirectory("parent/new", CancellationToken.None);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(fixture.Root, "parent", "new")));
        Assert.Throws<WorkspaceConflictException>(() => fileSystem.CreateDirectory("parent/occupied", CancellationToken.None));
        Assert.Throws<UnauthorizedAccessException>(() => fileSystem.CreateDirectory("escape/folder", CancellationToken.None));
        Assert.Throws<UnauthorizedAccessException>(() => fileSystem.CreateDirectory("../outside/folder", CancellationToken.None));
        Assert.Equal("existing", File.ReadAllText(Path.Combine(fixture.Root, "parent", "occupied")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Outside));
    }

    [Fact]
    public void MacCopyRefusesToLoseAnExplicitSourceAcl()
    {
        if (!CanExerciseMacWorkspace())
            return;
        using var fixture = new Fixture();
        using var fileSystem = ProjectFileSystem.Open(fixture.Root, 1);
        var source = Path.Combine(fixture.Root, "source");
        File.WriteAllText(source, "preserve me");
        RunChmod(source, "+a", "everyone deny delete");
        try
        {
            var expected = fileSystem.Capture("source", CancellationToken.None);
            Assert.Throws<PlatformNotSupportedException>(() => fileSystem.Copy("source", "copy", expected, CancellationToken.None));
            Assert.Equal("preserve me", File.ReadAllText(source));
            Assert.False(File.Exists(Path.Combine(fixture.Root, "copy")));
        }
        finally
        {
            RunChmod(source, "-N");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MacCopyLeavesDestinationUntouchedWhenInheritanceIsUnverified(bool sourceInheritsDeny)
    {
        if (!CanExerciseMacWorkspace())
            return;
        using var fixture = new Fixture();
        using var fileSystem = ProjectFileSystem.Open(fixture.Root, 1);
        var sourceFolder = Directory.CreateDirectory(Path.Combine(fixture.Root, "input")).FullName;
        var destinationFolder = Directory.CreateDirectory(Path.Combine(fixture.Root, "output")).FullName;
        var source = Path.Combine(sourceFolder, "file");

        if (sourceInheritsDeny)
            RunChmod(sourceFolder, "+a", "everyone deny writeextattr,file_inherit");
        File.WriteAllText(source, "source bytes");
        if (!sourceInheritsDeny)
            RunChmod(destinationFolder, "+a", "everyone deny delete,writesecurity,file_inherit");

        try
        {
            var expected = fileSystem.Capture("input/file", CancellationToken.None);
            Assert.Throws<PlatformNotSupportedException>(() =>
                fileSystem.Copy("input/file", "output/file", expected, CancellationToken.None));
            Assert.Empty(Directory.EnumerateFileSystemEntries(destinationFolder));
            Assert.Equal(expected, fileSystem.Capture("input/file", CancellationToken.None));
        }
        finally
        {
            RunChmod(sourceInheritsDeny ? sourceFolder : destinationFolder, "-N");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MacCopyUsesDestinationOwningGroup(bool changeSourceGroup)
    {
        if (!CanExerciseMacWorkspace())
            return;
        using var fixture = new Fixture();
        using var fileSystem = ProjectFileSystem.Open(fixture.Root, 1);
        var destination = Directory.CreateDirectory(Path.Combine(fixture.Root, "destination")).FullName;
        var source = Path.Combine(fixture.Root, "source");
        File.WriteAllText(source, "source bytes");
        RunFixtureCommand("/usr/bin/chgrp", changeSourceGroup ? source : destination, "everyone");
        var expected = fileSystem.Capture("source", CancellationToken.None);
        fileSystem.Copy("source", "destination/file", expected, CancellationToken.None);
        var copy = Path.Combine(destination, "file");
        Assert.Equal("source bytes", File.ReadAllText(copy));
        Assert.Equal(GroupOf(destination), GroupOf(copy));
        Assert.NotEqual(GroupOf(source), GroupOf(copy));
        Assert.Equal(expected, fileSystem.Capture("source", CancellationToken.None));
    }

    private static string GroupOf(string path)
    {
        var info = new System.Diagnostics.ProcessStartInfo("/usr/bin/stat") { RedirectStandardOutput = true };
        foreach (var arg in new[] { "-f", "%g", path })
            info.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(info)!;
        var group = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return group;
    }

    private static void RunChmod(string path, params string[] args) =>
        RunFixtureCommand("/bin/chmod", path, args);

    private static void RunFixtureCommand(string executable, string path, params string[] args)
    {
        var info = new System.Diagnostics.ProcessStartInfo(executable);
        foreach (var arg in args.Append(path))
            info.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(info)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private static bool CanExerciseMacWorkspace() =>
        OperatingSystem.IsMacOSVersionAtLeast(27) &&
        System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64;

    private sealed class Fixture : IDisposable
    {
        private readonly string basePath = Directory.CreateTempSubdirectory("wk-a07-").FullName;

        internal Fixture()
        {
            var stable = basePath.StartsWith("/var/", StringComparison.Ordinal) ? "/private" + basePath : basePath;
            Root = Directory.CreateDirectory(Path.Combine(stable, "project")).FullName;
            Outside = Directory.CreateDirectory(Path.Combine(stable, "outside")).FullName;
        }

        internal string Root { get; }
        internal string Outside { get; }

        public void Dispose() => Directory.Delete(basePath, recursive: true);
    }
}
