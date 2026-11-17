namespace WolvenKit.Projects;

public sealed record ProjectChanges(Guid Session, IReadOnlyList<string> Paths, bool Rescan);

public sealed class ProjectChangeMonitor : IDisposable
{
    private readonly FileSystemWatcher watcher;
    private readonly Timer timer;
    private readonly object gate = new();
    private readonly HashSet<string> paths = new(StringComparer.Ordinal);
    private bool rescan;
    private bool disposed;
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(180);

    public ProjectChangeMonitor(string root, Guid session)
    {
        Session = session;
        watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        timer = new Timer(_ => Flush());
        watcher.Created += OnChange;
        watcher.Changed += OnChange;
        watcher.Deleted += OnChange;
        watcher.Renamed += OnRename;
        watcher.Error += (_, _) => RequestRescan();
        try { watcher.EnableRaisingEvents = true; }
        catch { Dispose(); throw; }
    }

    public Guid Session { get; }
    public event Action<ProjectChanges>? Changed;

    private void OnChange(object sender, FileSystemEventArgs args) => Enqueue(args.FullPath, null);
    private void OnRename(object sender, RenamedEventArgs args) => Enqueue(args.FullPath, args.OldFullPath);

    private void Enqueue(string changed, string? previous)
    {
        lock (gate)
        {
            if (disposed) return;
            var wasEmpty = paths.Count == 0 && !rescan;
            if (!rescan)
            {
                Add(changed);
                if (previous is not null) Add(previous);
                if (paths.Count > 512)
                {
                    paths.Clear();
                    rescan = true;
                }
            }
            if (wasEmpty) timer.Change(Delay, Timeout.InfiniteTimeSpan);
        }
    }

    private void Add(string path)
    {
        var relative = Path.GetRelativePath(watcher.Path, path).Replace(Path.DirectorySeparatorChar, '/');
        if (relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative))
            return;
        var separator = relative.LastIndexOf('/');
        paths.Add(separator < 0 ? "" : relative[..separator]);
        if (relative != ".") paths.Add(relative);
    }

    internal void RequestRescan()
    {
        lock (gate)
        {
            if (disposed) return;
            paths.Clear();
            rescan = true;
            timer.Change(Delay, Timeout.InfiniteTimeSpan);
        }
    }

    private void Flush()
    {
        ProjectChanges batch;
        lock (gate)
        {
            if (disposed || (paths.Count == 0 && !rescan)) return;
            batch = new(Session, paths.ToArray(), rescan);
            paths.Clear();
            rescan = false;
        }
        Changed?.Invoke(batch);
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
        }
        watcher.Dispose();
        timer.Dispose();
    }
}
