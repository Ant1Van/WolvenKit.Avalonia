using System.Text;
using System.Text.Json;

namespace WolvenKit.Projects;

public enum RecentProjectSort { LastOpened, LastOpenedDescending, Added, AddedDescending, Name, NameDescending }

public sealed record RecentProject(string Path, DateTimeOffset Added, DateTimeOffset LastOpened, bool IsPinned)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
}

public sealed record RecentProjectsSnapshot(RecentProject[] Entries, RecentProjectSort RecentOrder, RecentProjectSort PinnedOrder)
{
    public IEnumerable<RecentProject> Query(bool pinned, string filter, RecentProjectSort order)
    {
        var matching = Entries.Where(item => item.IsPinned == pinned &&
            item.Path.Contains(filter, StringComparison.OrdinalIgnoreCase));
        return order switch
        {
            RecentProjectSort.LastOpened => matching.OrderBy(item => item.LastOpened),
            RecentProjectSort.LastOpenedDescending => matching.OrderByDescending(item => item.LastOpened),
            RecentProjectSort.Added => matching.OrderBy(item => item.Added),
            RecentProjectSort.AddedDescending => matching.OrderByDescending(item => item.Added),
            RecentProjectSort.Name => matching.OrderBy(item => item.Path, StringComparer.OrdinalIgnoreCase),
            RecentProjectSort.NameDescending => matching.OrderByDescending(item => item.Path, StringComparer.OrdinalIgnoreCase),
            _ => throw new ArgumentOutOfRangeException(nameof(order))
        };
    }
}

/// <summary>App-local history. It neither opens nor writes project files.</summary>
public sealed class RecentProjectsStore(string path)
{
    private const int MaxBytes = 1024 * 1024;
    private readonly string file = Path.GetFullPath(path);

    public RecentProjectsSnapshot Load()
    {
        ProjectPaths.RejectLinks(file);
        if (!File.Exists(file)) return new([], RecentProjectSort.LastOpened, RecentProjectSort.LastOpened);
        try
        {
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length > MaxBytes) throw InvalidHistory();
            var result = JsonSerializer.Deserialize<RecentProjectsSnapshot>(input);
            if (result?.Entries is null || !Enum.IsDefined(result.RecentOrder) || !Enum.IsDefined(result.PinnedOrder) ||
                result.Entries.Any(x => x is null || string.IsNullOrEmpty(x.Path) || x.Path.Contains('\0') ||
                    !Path.IsPathFullyQualified(x.Path)) ||
                result.Entries.Select(item => item.Path).Distinct(StringComparer.Ordinal).Count() != result.Entries.Length)
                throw InvalidHistory();
            return result;
        }
        catch (JsonException error) { throw InvalidHistory(error); }
    }

    public void RecordOpened(string path, string? relocatedFrom = null)
    {
        var opened = ActualSpelling(path);
        Update(state =>
        {
            var current = state.Entries.FirstOrDefault(item => item.Path == opened);
            var relocated = relocatedFrom is null ? null : state.Entries.FirstOrDefault(item => item.Path == relocatedFrom);
            var previous = relocated ?? current;
            var now = DateTimeOffset.UtcNow;
            var item = new RecentProject(opened, previous?.Added ?? now, now, previous?.IsPinned ?? false);
            return state with { Entries = [.. state.Entries.Where(x => x.Path != opened && x.Path != relocatedFrom), item] };
        });
    }

    public void TogglePin(string path) => Update(state => state with
    {
        Entries = state.Entries.Select(item => item.Path == path ? item with { IsPinned = !item.IsPinned } : item).ToArray()
    });

    public void Remove(string path) => Update(state => state with
    {
        Entries = state.Entries.Where(item => item.Path != path).ToArray()
    });

    public void SetOrder(bool pinned, RecentProjectSort order) =>
        Update(state => pinned ? state with { PinnedOrder = order } : state with { RecentOrder = order });

    private void Update(Func<RecentProjectsSnapshot, RecentProjectsSnapshot> change)
    {
        var folder = Path.GetDirectoryName(file)!;
        ProjectPaths.RejectLinks(file);
        Directory.CreateDirectory(folder);
        var lockPath = file + ".lock";
        ProjectPaths.RejectLinks(lockPath);
        using var gate = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(change(Load()));
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Recent Projects exceeds its storage limit.");
        var temp = Path.Combine(folder, $".recent-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temp, file, overwrite: true);
            created = false;
        }
        finally { if (created) File.Delete(temp); }
    }

    private InvalidDataException InvalidHistory(Exception? cause = null) =>
        new($"Recent Projects history is invalid and was preserved at '{file}'.", cause);

    // Observe the actual directory entries rather than using a case policy based on the OS.
    private static string ActualSpelling(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path)) return path;
        ProjectPaths.RejectLinks(path);
        var root = Path.GetPathRoot(path)!;
        var current = root;
        foreach (var segment in path[root.Length..].Split(Path.DirectorySeparatorChar))
        {
            string? alternate = null;
            var ambiguous = false;
            foreach (var entry in Directory.EnumerateFileSystemEntries(current))
            {
                var name = Path.GetFileName(entry);
                if (name == segment) { alternate = entry; ambiguous = false; break; }
                if (!name.Normalize(NormalizationForm.FormC).Equals(segment.Normalize(NormalizationForm.FormC),
                    StringComparison.OrdinalIgnoreCase)) continue;
                ambiguous |= alternate is not null;
                alternate = entry;
            }
            if (ambiguous || alternate is null) return path;
            current = alternate;
        }
        return current;
    }
}
