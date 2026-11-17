using System.Text;
using WolvenKit.Core.Services;

namespace WolvenKit.Projects;

public sealed record LegacyMigrationItem(int Id, string? Source, string Destination, ProjectItemState State,
    IReadOnlyList<int> DependsOn, string? Reason = null, string? RecoveryPath = null)
{
    public bool CreatesDirectory => Source is null;
}

public sealed record LegacyMigrationResult(ProjectOperationState State, IReadOnlyList<LegacyMigrationItem> Items);

public sealed class LegacyMigrationPlan
{
    internal LegacyMigrationPlan(Guid owner, ProjectLegacyLayout layout, IReadOnlyList<LegacyMigrationRow> rows)
    {
        Owner = owner;
        Layout = layout;
        Rows = rows;
        Items = Array.AsReadOnly(rows.Select(row => row.Item).ToArray());
    }

    private int consumed;
    internal bool Consume() => Interlocked.Exchange(ref consumed, 1) == 0;
    internal Guid Owner { get; }
    internal IReadOnlyList<LegacyMigrationRow> Rows { get; }
    public ProjectLegacyLayout Layout { get; }
    public IReadOnlyList<LegacyMigrationItem> Items { get; }
}

internal sealed record LegacyMigrationRow(LegacyMigrationItem Item, ProjectFileSystem.Snapshot? Source,
    ProjectFileSystem.WorkspaceEntry? Parent, int? ParentRow, int? SourceRow);

/// <summary>Explicit, non-overwriting resource migration bound to one project session.</summary>
public sealed class ProjectLegacyMigration : IDisposable
{
    private const int MaxRows = 4096;
    private readonly object gate = new();
    private readonly Guid id = Guid.NewGuid();
    private readonly ProjectSession project;
    private readonly Func<bool> isActive;
    private readonly Action<string, bool> validateProtectedPath;
    private readonly ProjectFileSystem? fileSystem;
    private readonly string? unavailable;
    private bool disposed;

    internal ProjectLegacyMigration(ProjectSession project, Func<bool> isActive, Action<string, bool> validateProtectedPath)
    {
        this.project = project;
        this.isActive = isActive;
        this.validateProtectedPath = validateProtectedPath;
        try { fileSystem = ProjectFileSystem.Open(project.RootPath, 0); }
        catch (PlatformNotSupportedException error) { unavailable = error.Message; }
    }

    public Task<LegacyMigrationPlan> PreviewAsync(bool useAuthorDirectory, CancellationToken token = default) =>
        Task.Run(() => { lock (gate) return Preview(useAuthorDirectory, token); }, token);

    public Task<LegacyMigrationResult> ApplyAsync(LegacyMigrationPlan plan, bool confirmed, CancellationToken token = default) =>
        Task.Run(() => { lock (gate) return Apply(plan, confirmed, token); });

    private LegacyMigrationPlan Preview(bool useAuthorDirectory, CancellationToken token)
    {
        VerifySession();
        var layout = ProjectLegacyLayout.Resolve(project);
        if (layout.RootPath != project.RootPath || layout.SourcePath != project.SourcePath)
            throw new WorkspaceConflictException("The project layout changed. Reopen the project first.");
        var planner = new Planner(this, token);
        var source = Relative(layout.SourcePath);
        var resources = Relative(layout.ResourcesPath);
        var yaml = new List<(string Path, LegacyMigrationRow? Origin)>();
        foreach (var folder in new[] { "tweaks", "scripts", "archiveXL" })
        {
            var start = $"{source}/{folder}";
            planner.Visit(start, recursive: true, file =>
            {
                var inside = file[(start.Length + 1)..];
                var destination = $"{resources}/{inside}";
                var row = planner.Move(file, destination);
                if (!inside.Contains('/') && IsYaml(inside) && row.Item.State is ProjectItemState.Ready or ProjectItemState.Unsupported)
                    yaml.Add((destination, row));
            });
        }

        planner.Visit(resources, recursive: false, file => { if (IsYaml(file)) yaml.Add((file, null)); });
        var subDir = FilepathValidationTools.SanitizeArchiveFileName(
            useAuthorDirectory && !string.IsNullOrEmpty(project.Metadata.Author) ? project.Metadata.Author : project.Metadata.ModName);
        var tweakDirectory = subDir.Length == 0 ? $"{resources}/r6/tweaks" : $"{resources}/r6/tweaks/{subDir}";
        foreach (var (file, origin) in yaml)
            planner.Move(file, $"{tweakDirectory}/{Path.GetFileName(file)}", origin);
        const string legacyState = ProjectWorkspaceStateStore.ExpansionName;
        if (ExistsEntry(Path.Combine(project.RootPath, legacyState)))
            planner.Move(legacyState, $"{ProjectWorkspaceStateStore.DirectoryName}/{legacyState}");
        return new(id, layout, planner.Rows.AsReadOnly());
    }

    private LegacyMigrationResult Apply(LegacyMigrationPlan plan, bool confirmed, CancellationToken token)
    {
        if (plan.Owner != id) throw new InvalidOperationException("This migration preview belongs to a different project session.");
        if (!confirmed || token.IsCancellationRequested)
            return new(ProjectOperationState.Canceled, Unapplied(plan, ProjectItemState.NotRun, "Migration canceled."));
        if (!plan.Consume()) throw new InvalidOperationException("Make a new migration preview before continuing.");
        VerifySession();

        if (fileSystem is null)
            return new(ProjectOperationState.Unsupported, Unapplied(plan, ProjectItemState.Unsupported, unavailable!));
        if (ProjectLegacyLayout.Resolve(project) is { } current &&
            (current.RootPath != plan.Layout.RootPath || current.SourcePath != plan.Layout.SourcePath ||
             current.ArchivePath != plan.Layout.ArchivePath || current.RawPath != plan.Layout.RawPath))
            return new(ProjectOperationState.Conflict, Unapplied(plan, ProjectItemState.Conflict, "The layout changed. Preview again."));

        var results = new List<LegacyMigrationItem>();
        var directories = new Dictionary<int, ProjectFileSystem.WorkspaceEntry>();
        var stopped = false;
        foreach (var row in plan.Rows)
        {
            var item = row.Item;
            if (item.State != ProjectItemState.Ready)
            {
                results.Add(item);
                continue;
            }
            if (stopped || token.IsCancellationRequested)
            {
                stopped = true;
                results.Add(item with { State = ProjectItemState.NotRun, Reason = "Migration stopped." });
                continue;
            }
            if (item.DependsOn.Any(dependency => results[dependency].State != ProjectItemState.Applied))
            {
                results.Add(item with { State = ProjectItemState.Skipped, Reason = "A prerequisite did not complete." });
                continue;
            }
            try
            {
                VerifySession();
                var destination = item.Destination;
                ValidatePath(destination);
                var expectedParent = row.ParentRow is { } parentRow ? directories[parentRow] : row.Parent;
                if (fileSystem.Inspect(ParentOf(destination)) != expectedParent)
                    throw new WorkspaceConflictException("The destination parent changed after the preview.");
                if (fileSystem.Inspect(destination) is not null)
                    throw new WorkspaceConflictException("The destination already exists. Both objects were kept.");
                token.ThrowIfCancellationRequested();

                if (item.Source is not { } source)
                    directories[item.Id] = fileSystem.CreateDirectory(destination, token, expectedParent);
                else
                {
                    ValidatePath(source);
                    var expected = row.Source!;
                    if (row.SourceRow is not null)
                    {
                        var moved = fileSystem.Capture(source, token);
                        if (moved.Device != expected.Device || moved.Inode != expected.Inode || moved.Hash != expected.Hash)
                            throw new WorkspaceConflictException("The file produced by the preceding step changed.");
                        expected = moved;
                    }
                    fileSystem.Rename(source, destination, expected, token, expectedParent);
                }
                results.Add(item with { State = ProjectItemState.Applied });
            }
            catch (OperationCanceledException)
            {
                stopped = true;
                results.Add(item with { State = ProjectItemState.NotRun, Reason = "Migration canceled." });
            }
            catch (WorkspaceMutationException error)
            {
                stopped = true;
                results.Add(item with { State = ProjectItemState.NeedsReconciliation, Reason = error.Message,
                    RecoveryPath = Path.Combine(project.RootPath, error.DestinationPath) });
            }
            catch (WorkspaceScratchException error)
            {
                results.Add(item with { State = ProjectItemState.NeedsReconciliation, Reason = error.Message, RecoveryPath = error.RecoveryPath });
                stopped = true;
            }
            catch (Exception error) when (IsPlanError(error))
            {
                results.Add(item with { State = Classify(error), Reason = error.Message });
            }
        }
        if (results.All(item => item.State == ProjectItemState.Applied)) return new(ProjectOperationState.Completed, results);
        var state = results.Any(item => item.State is ProjectItemState.Applied or ProjectItemState.NeedsReconciliation) ? ProjectOperationState.Partial :
            stopped ? ProjectOperationState.Canceled :
            results.Any(item => item.State == ProjectItemState.Conflict) ? ProjectOperationState.Conflict :
            results.Any(item => item.State == ProjectItemState.Failed) ? ProjectOperationState.Failed : ProjectOperationState.Unsupported;
        return new(state, results.AsReadOnly());
    }

    private static IReadOnlyList<LegacyMigrationItem> Unapplied(LegacyMigrationPlan plan, ProjectItemState state, string reason) =>
        Array.AsReadOnly(plan.Items.Select(item => item.State == ProjectItemState.Ready ? item with { State = state, Reason = reason } : item).ToArray());

    private void VerifySession()
    {
        if (disposed || !isActive()) throw new WorkspaceConflictException("The project session changed. Preview again.");
        fileSystem?.ValidateRoot();
    }

    private string Relative(string path) => Path.GetRelativePath(project.RootPath, path).Replace(Path.DirectorySeparatorChar, '/');
    private static bool IsYaml(string path) => Path.GetExtension(path).Equals(".yaml", StringComparison.OrdinalIgnoreCase);
    private static string ParentOf(string path) => path.LastIndexOf('/') is var slash && slash >= 0 ? path[..slash] : "";
    private static bool ExistsEntry(string path) => File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null;
    private static bool IsPlanError(Exception error) => error is IOException or UnauthorizedAccessException or PlatformNotSupportedException or InvalidDataException;
    private static ProjectItemState Classify(Exception error) => error switch
    {
        WorkspaceConflictException => ProjectItemState.Conflict,
        UnauthorizedAccessException or PlatformNotSupportedException => ProjectItemState.Unsupported,
        _ => ProjectItemState.Failed
    };

    private string ValidatePath(string relative)
    {
        if (relative.Length > 0)
            foreach (var segment in relative.Split('/')) ProjectPaths.ValidateName(segment);
        var full = ProjectPaths.ResolveRelative(project.RootPath, relative);
        validateProtectedPath(full, false);
        return full;
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            fileSystem?.Dispose();
        }
    }

    private sealed class Planner
    {
        private readonly ProjectLegacyMigration owner;
        private readonly CancellationToken token;
        private string Root => owner.project.RootPath;
        private ProjectFileSystem? FileSystem => owner.fileSystem;
        private readonly Dictionary<string, int> dirs = new(StringComparer.Ordinal);
        private readonly HashSet<string> destinations = new(StringComparer.Ordinal);
        private readonly Dictionary<string, bool> casePolicy = new(StringComparer.Ordinal);
        private int processedEntries;

        internal Planner(ProjectLegacyMigration owner, CancellationToken token)
        {
            this.owner = owner;
            this.token = token;
        }

        internal List<LegacyMigrationRow> Rows { get; } = [];

        internal void Visit(string path, bool recursive, Action<string> file, int depth = 0)
        {
            token.ThrowIfCancellationRequested();
            if (depth == 64) throw new InvalidDataException("A migration folder exceeds the maximum supported depth.");
            if (!ExistsEntry(Path.Combine(Root, path))) return;
            FileSystemInfo[] entries;
            try
            {
                var folder = owner.ValidatePath(path);
                if (!Directory.Exists(folder))
                    throw new WorkspaceConflictException("The expected legacy folder is occupied by a file.");
                if (FileSystem is not null && FileSystem.Inspect(path)?.IsDirectory != true)
                    throw new WorkspaceConflictException("The legacy folder changed.");
                entries = new DirectoryInfo(folder).EnumerateFileSystemInfos().Take(MaxRows + 1).OrderBy(x => x.Name, StringComparer.Ordinal).ToArray();
            }
            catch (Exception error) when (IsPlanError(error))
            {
                Add(path, path, Classify(error), error.Message);
                return;
            }
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                if (++processedEntries > MaxRows) throw new InvalidDataException("The migration preview exceeds 4,096 entries.");
                var child = $"{path}/{entry.Name}";
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    if (recursive || IsYaml(child)) Add(child, child, ProjectItemState.Unsupported, "Links cannot be migrated.");
                }
                else if (entry is DirectoryInfo)
                {
                    if (recursive) Visit(child, true, file, depth + 1);
                }
                else file(child);
            }
        }

        internal LegacyMigrationRow Move(string source, string destination, LegacyMigrationRow? origin = null)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                owner.ValidatePath(source);
                var target = owner.ValidatePath(destination);
                var expected = origin?.Source;
                if (origin is null && FileSystem is not null)
                {
                    expected = FileSystem.Capture(source, token);
                    if (expected.Hash is null) throw new PlatformNotSupportedException("Only regular files may be migrated.");
                }
                if (ExistsEntry(target) || destinations.Contains(CollisionKey(destination)))
                    throw new WorkspaceConflictException("The destination is already occupied or claimed by a prior row.");
                var parent = EnsureParent(ParentOf(destination));
                destinations.Add(CollisionKey(destination));
                return Add(source, destination, BackendState, owner.unavailable, expected, parent.Entry, parent.Row, origin?.Item.Id);
            }
            catch (Exception error) when (IsPlanError(error)) { return Add(source, destination, Classify(error), error.Message); }
        }

        private (ProjectFileSystem.WorkspaceEntry? Entry, int? Row) EnsureParent(string path)
        {
            var full = owner.ValidatePath(path);
            if (Directory.Exists(full))
            {
                var entry = FileSystem?.Inspect(path);
                if (FileSystem is not null && entry?.IsDirectory != true)
                    throw new WorkspaceConflictException("The destination parent changed.");
                return (entry, null);
            }
            if (ExistsEntry(full) || destinations.Contains(CollisionKey(path)))
                throw new WorkspaceConflictException("The destination parent is occupied.");
            if (dirs.TryGetValue(CollisionKey(path), out var existing)) return (null, existing);
            if (path.Length == 0) throw new DirectoryNotFoundException("The project root is unavailable.");
            var basis = EnsureParent(ParentOf(path));
            var folder = Add(null, path, BackendState, owner.unavailable, parent: basis.Entry, parentRow: basis.Row);
            dirs.Add(CollisionKey(path), folder.Item.Id);
            return (null, folder.Item.Id);
        }

        private string CollisionKey(string path)
        {
            if (path.Length == 0) return "";
            var parent = ParentOf(path);
            var ancestor = parent;
            while (ancestor.Length != 0 && !Directory.Exists(Path.Combine(Root, ancestor)))
                ancestor = ParentOf(ancestor);
            if (!casePolicy.TryGetValue(ancestor, out var sensitive))
                casePolicy[ancestor] = sensitive = FileSystem?.NamesAreCaseSensitive(ancestor) ?? true;
            var name = path[(path.LastIndexOf('/') + 1)..];
            if (!OperatingSystem.IsWindows()) name = name.Normalize(NormalizationForm.FormC);
            return CollisionKey(parent) + "/" + (sensitive ? name : name.ToUpperInvariant());
        }

        private ProjectItemState BackendState => FileSystem is null ? ProjectItemState.Unsupported : ProjectItemState.Ready;

        private LegacyMigrationRow Add(string? source, string destination, ProjectItemState state, string? reason,
            ProjectFileSystem.Snapshot? expected = null, ProjectFileSystem.WorkspaceEntry? parent = null,
            int? parentRow = null, int? origin = null)
        {
            if (Rows.Count >= MaxRows) throw new InvalidDataException("The migration preview exceeds 4,096 operations.");
            var dependencies = Array.AsReadOnly(new[] { parentRow, origin }.OfType<int>().Distinct().ToArray());
            var row = new LegacyMigrationRow(new(Rows.Count, source, destination, state, dependencies, reason),
                expected, parent, parentRow, origin);
            Rows.Add(row);
            return row;
        }
    }
}
