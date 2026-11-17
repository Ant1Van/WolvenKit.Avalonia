namespace WolvenKit.Projects;

public enum ProjectMutationKind { CreateFolder, NewFile, Copy, Move, Rename, Trash, ExternalCopy, ExternalMove }
public enum ProjectNewFileType { TweakXl, ArchiveXl, Redscript, CetLua }
public enum ProjectConflictDecision { None, Replace, Skip, KeepBoth, Cancel }
public enum ProjectItemState { Ready, Applied, Conflict, Unsupported, Failed, Skipped, NotRun, NeedsReconciliation }
public enum ProjectOperationState { Completed, Partial, Conflict, Unsupported, Failed, Canceled }

public sealed record ProjectMutation(ProjectMutationKind Kind, string Path, string? Destination = null,
    ProjectNewFileType? NewFile = null, bool UseAuthorDirectory = false);

public sealed record ProjectOperationItem(int Id, ProjectMutationKind Kind, string? Source, string? Destination,
    ProjectItemState State, string? Reason = null, bool ChangesDepotPath = false, string? RecoveryPath = null);

public sealed record ProjectOperationResult(ProjectOperationState State, IReadOnlyList<ProjectOperationItem> Items);

public sealed class ProjectOperationPlan
{
    internal ProjectOperationPlan(Guid sessionId, List<PlannedProjectMutation> rows)
    {
        SessionId = sessionId;
        Rows = rows.AsReadOnly();
        Items = Array.AsReadOnly(rows.Select(row => row.Item).ToArray());
    }

    private int consumed;
    internal bool TryConsume() => Interlocked.Exchange(ref consumed, 1) == 0;

    internal Guid SessionId { get; }
    internal IReadOnlyList<PlannedProjectMutation> Rows { get; }
    public IReadOnlyList<ProjectOperationItem> Items { get; }
}

internal sealed record PlannedProjectMutation(ProjectOperationItem Item, ProjectFileSystem.Snapshot? Source,
    ProjectFileSystem.WorkspaceEntry? Parent, int? ParentRow);
