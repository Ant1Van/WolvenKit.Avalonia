namespace WolvenKit.Projects;

/// <summary>Read-only previews and explicitly applied mutations for one open project.</summary>
public sealed class ProjectFileOperations : IDisposable
{
    private static long nextGeneration;
    private readonly object gate = new();
    private readonly Guid sessionId = Guid.NewGuid();
    private readonly ProjectSession project;
    private readonly Func<bool> sessionIsActive;
    private readonly Action<string, bool> validateProtectedPath;
    private readonly string sourceRoot;
    private readonly ProjectFileSystem? fileSystem;
    private readonly string? unavailable;
    private bool disposed;

    internal ProjectFileOperations(ProjectSession project, Func<bool> sessionIsActive, Action<string, bool> validateProtectedPath)
    {
        this.project = project;
        this.sessionIsActive = sessionIsActive;
        this.validateProtectedPath = validateProtectedPath;
        sourceRoot = Path.GetRelativePath(project.RootPath, project.SourcePath).Replace(Path.DirectorySeparatorChar, '/');
        try
        {
            validateProtectedPath(project.RootPath, false);
            fileSystem = ProjectFileSystem.Open(project.RootPath, Interlocked.Increment(ref nextGeneration));
        }
        catch (PlatformNotSupportedException error)
        {
            unavailable = error.Message;
        }
    }

    public Task<ProjectOperationPlan> PreviewAsync(IReadOnlyList<ProjectMutation> requests, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var snapshot = requests.ToArray();
        return Task.Run(() =>
        {
            lock (gate)
                return Preview(snapshot, token);
        }, token);
    }

    public Task<ProjectOperationResult> ApplyAsync(ProjectOperationPlan plan,
        IReadOnlyDictionary<int, ProjectConflictDecision>? decisions = null,
        bool confirmDepotPathChange = false, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var selected = decisions is null ? new Dictionary<int, ProjectConflictDecision>() :
            new Dictionary<int, ProjectConflictDecision>(decisions);
        return Task.Run(() =>
        {
            lock (gate)
                return Apply(plan, selected, confirmDepotPathChange, token);
        });
    }

    private ProjectOperationPlan Preview(ProjectMutation[] requests, CancellationToken token)
    {
        var rows = new List<PlannedProjectMutation>();
        var newFolders = new Dictionary<string, int>(StringComparer.Ordinal);
        var selectedTrash = requests.Where(request => request.Kind == ProjectMutationKind.Trash)
            .Select(request => request.Path).ToHashSet(StringComparer.Ordinal);
        var previewedTrash = new HashSet<string>(StringComparer.Ordinal);
        foreach (var request in requests)
        {
            token.ThrowIfCancellationRequested();
            var item = new ProjectOperationItem(rows.Count, request.Kind, request.Path, request.Destination, ProjectItemState.Ready);
            try
            {
                VerifySession();
                RejectUnsupported(request.Kind);
                if (request.Kind == ProjectMutationKind.Trash)
                {
                    CheckPath(request.Path);
                    if (!previewedTrash.Add(request.Path) || IsSelectedTrashDescendant(request.Path, selectedTrash))
                    {
                        rows.Add(new(item with { State = ProjectItemState.Skipped, Reason = "Already covered by the Trash selection." },
                            null, null, null));
                    }
                    else
                    {
                        PreviewTrash(request.Path, rows, token);
                    }
                    continue;
                }
                var destination = request.Kind switch
                {
                    ProjectMutationKind.NewFile => ProjectNewFiles.PathFor(project, sourceRoot, request),
                    ProjectMutationKind.CreateFolder => request.Path,
                    _ => request.Destination ?? throw new InvalidDataException("Choose a destination.")
                };
                item = item with { Destination = destination };
                CheckPath(destination);
                var basis = ResolveParent(destination, request.Kind == ProjectMutationKind.NewFile, rows, newFolders);
                item = item with { Id = rows.Count };
                var isMove = request.Kind is ProjectMutationKind.Rename or ProjectMutationKind.Move;
                ProjectFileSystem.Snapshot? expected = null;
                var external = request.Kind == ProjectMutationKind.ExternalCopy;
                if (request.Kind == ProjectMutationKind.Copy || external || isMove)
                {
                    if (!external)
                        CheckPath(request.Path, protectSection: isMove);
                    if (isMove && (destination == request.Path ||
                        destination.StartsWith(request.Path + "/", StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("A workspace entry cannot be moved into itself.");
                    expected = external ? fileSystem!.CaptureExternal(request.Path, token) : fileSystem!.Capture(request.Path, token);
                    if (isMove && expected.Hash is null)
                        CheckPath(request.Path, protectSection: true, protectsDescendants: true);
                    if ((request.Kind == ProjectMutationKind.Copy || external) && expected.Hash is null)
                        throw new PlatformNotSupportedException("Copy is available for a regular file, not for a directory.");
                    item = item with { ChangesDepotPath = isMove && (InArchive(request.Path) || InArchive(destination)) };
                }

                var target = fileSystem!.Inspect(destination);
                var caseOnly = isMove && expected is not null && target is not null &&
                    target.Device == expected.Device && target.Inode == expected.Inode &&
                    destination.Equals(request.Path, StringComparison.OrdinalIgnoreCase);
                if (target is not null && !caseOnly)
                    item = item with { State = ProjectItemState.Conflict, Reason = "The destination already exists." };
                rows.Add(new(item, expected, basis.Parent, basis.ParentRow));
            }
            catch (Exception error) when (IsOperationError(error))
            {
                rows.Add(new(item with { Id = rows.Count, State = ErrorState(error), Reason = error.Message }, null, null, null));
            }
        }
        return new(sessionId, rows);
    }

    private bool IsSelectedTrashDescendant(string path, HashSet<string> selection)
    {
        for (var parent = ParentOf(path); parent.StartsWith(sourceRoot + "/", StringComparison.Ordinal); parent = ParentOf(parent))
            if (selection.Contains(parent))
                return true;
        return false;
    }

    private void PreviewTrash(string path, List<PlannedProjectMutation> rows, CancellationToken token)
    {
        CheckPath(path);
        var section = AtSection(path, "archive") || AtSection(path, "mod") || AtSection(path, "raw") || AtSection(path, "resources");
        if (!section)
        {
            PreviewTrashEntry(path, rows, token);
            return;
        }
        if (fileSystem!.Inspect(path) is not { IsDirectory: true })
            throw new WorkspaceConflictException("The project section is not available.");
        var children = Directory.EnumerateFileSystemEntries(Path.Combine(project.RootPath, path))
            .Take(10_001).Order(StringComparer.Ordinal).ToArray();
        if (children.Length > 10_000)
            throw new PlatformNotSupportedException("Select fewer entries to move to Trash.");
        foreach (var child in children)
        {
            token.ThrowIfCancellationRequested();
            PreviewTrashEntry(path + "/" + Path.GetFileName(child), rows, token);
        }
    }

    private void PreviewTrashEntry(string source, List<PlannedProjectMutation> rows, CancellationToken token)
    {
        var item = new ProjectOperationItem(rows.Count, ProjectMutationKind.Trash, source, null, ProjectItemState.Ready);
        try
        {
            CheckPath(source, protectSection: true);
            var expected = fileSystem!.Capture(source, token);
            CheckPath(source, protectSection: true, protectsDescendants: expected.Hash is null);
            rows.Add(new(item, expected, null, null));
        }
        catch (Exception error) when (IsOperationError(error))
        {
            rows.Add(new(item with { State = ErrorState(error), Reason = error.Message }, null, null, null));
        }
    }

    private (ProjectFileSystem.WorkspaceEntry? Parent, int? ParentRow) ResolveParent(string destination, bool create,
        List<PlannedProjectMutation> rows, Dictionary<string, int> newFolders)
    {
        var parent = ParentOf(destination);
        if (fileSystem!.Inspect(parent) is { } existing)
        {
            if (!existing.IsDirectory)
                throw new WorkspaceConflictException("The destination parent is not a directory.");
            return (existing, null);
        }
        if (!create)
            throw new WorkspaceConflictException("The destination directory is missing.");
        if (newFolders.TryGetValue(parent, out var planned))
            return (null, planned);

        CheckPath(parent, allowSourceRoot: true);
        var basis = ResolveParent(parent, true, rows, newFolders);
        var id = rows.Count;
        rows.Add(new(new(id, ProjectMutationKind.CreateFolder, null, parent, ProjectItemState.Ready), null,
            basis.Parent, basis.ParentRow));
        newFolders.Add(parent, id);
        return (null, id);
    }

    private ProjectOperationResult Apply(ProjectOperationPlan plan, Dictionary<int, ProjectConflictDecision> decisions,
        bool confirmDepotPathChange, CancellationToken token)
    {
        if (plan.SessionId != sessionId || disposed || !sessionIsActive())
            return new(ProjectOperationState.Conflict, Array.AsReadOnly(plan.Items.Select(item => item with
                { State = ProjectItemState.Conflict, Reason = "The project session changed. Preview the operation again." }).ToArray()));

        if (!plan.TryConsume())
            return new(ProjectOperationState.Conflict, Array.AsReadOnly(plan.Items.Select(item => item with
                { State = ProjectItemState.Conflict, Reason = "This preview was already applied. Review a fresh preview." }).ToArray()));

        var result = new List<ProjectOperationItem>(plan.Rows.Count);
        var createdParents = new Dictionary<int, ProjectFileSystem.WorkspaceEntry>();
        var canceled = token.IsCancellationRequested || decisions.Values.Contains(ProjectConflictDecision.Cancel);
        var needsReconciliation = false;
        foreach (var row in plan.Rows)
        {
            if (needsReconciliation)
            {
                result.Add(row.Item with { State = ProjectItemState.NotRun, Reason = "Refresh the project after a mutation could not be reconciled." });
                continue;
            }
            if (canceled || token.IsCancellationRequested)
            {
                canceled = true;
                result.Add(row.Item with { State = ProjectItemState.NotRun, Reason = "The operation was canceled." });
                continue;
            }

            ProjectOperationItem item;
            try
            {
                item = ApplyRow(row, decisions.GetValueOrDefault(row.Item.Id), confirmDepotPathChange, createdParents, token);
            }
            catch (OperationCanceledException)
            {
                canceled = true;
                item = row.Item with { State = ProjectItemState.NotRun, Reason = "The operation was canceled before publication." };
            }
            catch (Exception error) when (IsOperationError(error))
            {
                item = row.Item with { State = ErrorState(error), Reason = error.Message,
                    RecoveryPath = (error as WorkspaceScratchException)?.RecoveryPath };
            }
            result.Add(item);
            needsReconciliation = item.State == ProjectItemState.NeedsReconciliation;
        }

        var hasMutation = result.Any(x => x.State is ProjectItemState.Applied or ProjectItemState.NeedsReconciliation);
        var state = result.All(x => x.State is ProjectItemState.Applied or ProjectItemState.Skipped) && !canceled
            ? ProjectOperationState.Completed
            : hasMutation ? ProjectOperationState.Partial
            : canceled ? ProjectOperationState.Canceled
            : result.Any(x => x.State == ProjectItemState.Failed) ? ProjectOperationState.Failed
            : result.Any(x => x.State == ProjectItemState.Conflict) ? ProjectOperationState.Conflict
            : result.Any(x => x.State == ProjectItemState.Unsupported) ? ProjectOperationState.Unsupported
            : ProjectOperationState.Failed;
        return new(state, result.AsReadOnly());
    }

    private ProjectOperationItem ApplyRow(PlannedProjectMutation row, ProjectConflictDecision decision,
        bool confirmDepotPathChange, Dictionary<int, ProjectFileSystem.WorkspaceEntry> createdParents,
        CancellationToken token)
    {
        var item = row.Item;
        if (item.State is not (ProjectItemState.Ready or ProjectItemState.Conflict))
            return item;
        if (decision == ProjectConflictDecision.Skip)
            return item with { State = ProjectItemState.Skipped, Reason = "Skipped by request." };
        if (decision == ProjectConflictDecision.Replace)
            return item with { State = ProjectItemState.Unsupported, Reason = "Safe replacement of an existing workspace entry is not supported." };
        if (item.State == ProjectItemState.Conflict && decision != ProjectConflictDecision.KeepBoth)
            return item;
        if (item.ChangesDepotPath && !confirmDepotPathChange)
            return item with { State = ProjectItemState.Conflict, Reason = "Confirm that resource references will not be updated." };

        VerifySession();
        if (item.Kind == ProjectMutationKind.Trash)
        {
            CheckPath(item.Source!, protectSection: true, protectsDescendants: row.Source!.Hash is null);
            var recovery = fileSystem!.Trash(item.Source!, row.Source!, token);
            return item with { State = ProjectItemState.Applied, RecoveryPath = recovery };
        }

        var destination = item.Destination!;
        var parent = row.Parent;
        if (row.ParentRow is { } dependency && !createdParents.TryGetValue(dependency, out parent))
            return item with { State = ProjectItemState.NotRun, Reason = "The required parent directory was not created." };
        if (parent is null || fileSystem!.Inspect(ParentOf(destination)) != parent)
            throw new WorkspaceConflictException("The destination parent changed. Preview the operation again.");

        var firstSuffix = item.State == ProjectItemState.Conflict ? 1 : 0;
        for (var suffix = firstSuffix; suffix <= 998; suffix++)
        {
            token.ThrowIfCancellationRequested();
            var candidate = suffix == 0 ? destination : KeepBothPath(destination, suffix, item.Kind, row.Source);
            if (suffix != 0 && fileSystem.Inspect(candidate) is not null)
                continue;
            CheckPath(candidate, allowSourceRoot: item.Kind == ProjectMutationKind.CreateFolder);
            if (row.Source is not null && item.Kind != ProjectMutationKind.ExternalCopy)
            {
                var moving = item.Kind is ProjectMutationKind.Move or ProjectMutationKind.Rename;
                CheckPath(item.Source!, protectSection: moving, protectsDescendants: moving && row.Source.Hash is null);
            }
            try
            {
                var created = Publish(row, candidate, parent, token);
                if (created is not null)
                    createdParents.Add(item.Id, created);
                return item with { State = ProjectItemState.Applied, Destination = candidate, Reason = null };
            }
            catch (WorkspaceMutationException error)
            {
                return item with { State = ProjectItemState.NeedsReconciliation, Destination = candidate, Reason = error.Message };
            }
            catch (WorkspaceScratchException error)
            {
                return item with { State = ProjectItemState.NeedsReconciliation, Destination = candidate,
                    Reason = error.Message, RecoveryPath = error.RecoveryPath };
            }
            catch (WorkspaceConflictException error) when (decision == ProjectConflictDecision.KeepBoth &&
                error.InnerException is System.ComponentModel.Win32Exception native &&
                (OperatingSystem.IsWindows() ? native.NativeErrorCode is 80 or 183 : native.NativeErrorCode == 17))
            {
                // A concurrent writer claimed this name. The native call did not replace it.
            }
        }
        return item with { State = ProjectItemState.Conflict, Reason = "No available copy name was found." };
    }

    private ProjectFileSystem.WorkspaceEntry? Publish(PlannedProjectMutation row, string path, ProjectFileSystem.WorkspaceEntry parent, CancellationToken token)
    {
        switch (row.Item.Kind)
        {
            case ProjectMutationKind.CreateFolder:
                return fileSystem!.CreateDirectory(path, token, parent);
            case ProjectMutationKind.NewFile:
                fileSystem!.CreateEmpty(path, parent, token);
                break;
            case ProjectMutationKind.Copy:
            case ProjectMutationKind.ExternalCopy:
                fileSystem!.Copy(row.Item.Source!, path, row.Source!, token, external: row.Item.Kind == ProjectMutationKind.ExternalCopy, expectedParent: parent);
                break;
            case ProjectMutationKind.Move:
            case ProjectMutationKind.Rename:
                fileSystem!.Rename(row.Item.Source!, path, row.Source!, token, parent);
                break;
            default:
                throw new PlatformNotSupportedException("This operation is not available in the verified workspace backend.");
        }
        return null;
    }

    private void VerifySession()
    {
        if (disposed || !sessionIsActive())
            throw new WorkspaceConflictException("The project session changed. Open the current workspace again.");
        if (fileSystem is null)
            throw new PlatformNotSupportedException(unavailable);
        fileSystem.ValidateRoot();
    }

    private void CheckPath(string path, bool protectSection = false, bool allowSourceRoot = false, bool protectsDescendants = false)
    {
        if (!(path.StartsWith(sourceRoot + "/", StringComparison.Ordinal) ||
            (allowSourceRoot && path == sourceRoot)))
            throw new UnauthorizedAccessException("Workspace operations are restricted to the project source tree.");
        foreach (var part in path.Split('/'))
            ProjectPaths.ValidateName(part);
        if (protectSection && (AtSection(path, "archive") || AtSection(path, "mod") ||
            AtSection(path, "raw") || AtSection(path, "resources")))
            throw new UnauthorizedAccessException("The project section cannot be moved or renamed.");
        validateProtectedPath(Path.Combine(project.RootPath, path), protectsDescendants);
    }

    private static void RejectUnsupported(ProjectMutationKind kind)
    {
        if (OperatingSystem.IsWindows() && kind == ProjectMutationKind.Trash)
            throw new PlatformNotSupportedException("Windows Delete requires a verified Recycle Bin backend.");
        if (kind == ProjectMutationKind.ExternalMove)
            throw new PlatformNotSupportedException("Removing an external source is not supported.");
        if (!Enum.IsDefined(kind))
            throw new PlatformNotSupportedException("Unknown workspace operation.");
    }

    private bool AtSection(string path, string section) => path.Equals(sourceRoot + "/" + section, StringComparison.OrdinalIgnoreCase);
    private bool InArchive(string path) => path.StartsWith(sourceRoot + "/archive/", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(sourceRoot + "/mod/", StringComparison.OrdinalIgnoreCase);

    private static string ParentOf(string path)
    {
        var separator = path.LastIndexOf('/');
        return separator < 0 ? "" : path[..separator];
    }

    private static string KeepBothPath(string destination, int suffix, ProjectMutationKind kind, ProjectFileSystem.Snapshot? source)
    {
        var extension = kind == ProjectMutationKind.CreateFolder || (source is not null && source.Hash is null)
            ? "" : Path.GetExtension(destination);
        if (kind == ProjectMutationKind.NewFile && destination.EndsWith(".archive.xl", StringComparison.OrdinalIgnoreCase))
            extension = destination[^".archive.xl".Length..];
        return destination[..(destination.Length - extension.Length)] + (suffix == 1 ? "_copy" : $"_copy_{suffix}") + extension;
    }

    private static bool IsOperationError(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or PlatformNotSupportedException;

    private static ProjectItemState ErrorState(Exception error) => error switch
    {
        WorkspaceConflictException or FileNotFoundException => ProjectItemState.Conflict,
        WorkspaceMutationException or WorkspaceScratchException => ProjectItemState.NeedsReconciliation,
        PlatformNotSupportedException => ProjectItemState.Unsupported,
        _ => ProjectItemState.Failed
    };

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            fileSystem?.Dispose();
        }
    }
}
