using WolvenKit.Projects;
using Xunit;

namespace WolvenKit.Tests;

public sealed class RecentProjectsTests
{
    [Fact]
    public void LocatePreservesPinAndDateAndRemoveOnlyChangesHistory()
    {
        using var fixture = new Checkpoint4Fixture("wk-recents-");
        var first = MakeProject(fixture.Path, "first");
        var second = MakeProject(fixture.Path, "second");
        var moved = Path.Combine(fixture.Path, "moved.cpmodproj");
        var file = Path.Combine(fixture.Path, "history.json");
        var store = new RecentProjectsStore(file);
        store.RecordOpened(first);
        store.RecordOpened(second);
        var old = store.Load().Entries.Single(item => item.Path == first);
        store.TogglePin(old.Path);
        File.Move(first, moved);
        store.RecordOpened(moved, first);

        var reopened = new RecentProjectsStore(file);
        var recent = reopened.Load();
        Assert.Equal(second, Assert.Single(recent.Query(false, "second", RecentProjectSort.Name)).Path);
        var pinned = Assert.Single(recent.Query(true, "moved", RecentProjectSort.LastOpenedDescending));
        Assert.Equal(moved, pinned.Path);
        Assert.Equal(old.Added, pinned.Added);
        reopened.Remove(moved);
        Assert.True(File.Exists(moved));
        Assert.Single(reopened.Load().Entries);
    }

    [Fact]
    public void CorruptHistoryIsReportedAndPreserved()
    {
        using var fixture = new Checkpoint4Fixture("wk-recent-corrupt-");
        var file = Path.Combine(fixture.Path, "history.json");
        const string malformed = "{invalid";
        File.WriteAllText(file, malformed);
        var store = new RecentProjectsStore(file);
        Assert.Throws<InvalidDataException>(() => store.Load());
        Assert.Throws<InvalidDataException>(() => store.RecordOpened(MakeProject(fixture.Path, "new")));
        Assert.Equal(malformed, File.ReadAllText(file));
    }

    [Fact]
    public void AlternateSpellingFollowsActualFileSystem()
    {
        using var fixture = new Checkpoint4Fixture("wk-recent-case-", Environment.GetEnvironmentVariable("WK_RECENT_TEST_VOLUME"));
        var project = MakeProject(fixture.Path, "first");
        var alternate = Path.Combine(Path.GetDirectoryName(project)!, "example.cpmodproj");
        var aliases = File.Exists(alternate);
        if (!aliases) File.WriteAllText(alternate, "different fixture");
        var store = new RecentProjectsStore(Path.Combine(fixture.Path, "history.json"));
        store.RecordOpened(project);
        store.RecordOpened(alternate);
        Assert.Equal(aliases ? 1 : 2, store.Load().Entries.Length);
    }

    private static string MakeProject(string root, string directory)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, directory));
        var path = Path.Combine(folder.FullName, "Example.cpmodproj");
        File.WriteAllText(path, "fixture");
        return path;
    }
}
