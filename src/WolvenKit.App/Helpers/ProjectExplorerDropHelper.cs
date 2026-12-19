using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WolvenKit.App.Models;

namespace WolvenKit.App.Helpers;

/// <summary>
/// Determines what drag-and-drop should actually allow to happen in the Project Explorer,
/// given the drop payload, the current tree selection, and the node under the cursor.
/// </summary>
public static class ProjectExplorerDropHelper
{
    /// <summary>Custom drag-and-drop format identifier for Project Explorer tree rows.</summary>
    public const string TreeNodeDataFormat = "wolvenkit.projectexplorer.nodes";

    /// <summary>Where the dropped paths came from. The two are not interchangeable.</summary>
    public enum DropSource
    {
        /// <summary>The payload carried neither format we understand.</summary>
        None,

        /// <summary>Rows dragged inside the Project Explorer, each backed by a <see cref="FileSystemModel"/>.</summary>
        TreeRows,

        /// <summary>Files dragged in from outside the application (e.g. Finder, Windows Explorer, file manager).</summary>
        ExternalFiles
    }

    /// <summary>The dropped paths, plus where they came from.</summary>
    public sealed record DropPayload(DropSource Source, IReadOnlyList<string> Paths);

    /// <summary>Why a drop produced no file operation.</summary>
    public enum DropRejection
    {
        /// <summary>The drop is actionable.</summary>
        None,

        /// <summary>Nothing droppable was under the cursor.</summary>
        NoTarget,

        /// <summary>The drop would have landed in the project root, outside archive/raw/resources.</summary>
        ProjectRoot,

        /// <summary>Everything in the payload was filtered out - typically a drop onto where the files already are.</summary>
        NothingToMove,

        /// <summary>Every dragged directory would have been moved inside one of its own descendants.</summary>
        DirectoryIntoOwnDescendant
    }

    /// <summary>
    /// The outcome of <see cref="PlanDrop"/>: either a list of source paths plus the directory they
    /// should end up in, or the reason there is nothing to do.
    /// </summary>
    /// <param name="Rejection">Why nothing will happen, or <see cref="DropRejection.None"/>.</param>
    /// <param name="Files">Source paths to hand to <c>ProjectExplorerViewModel.ProcessFileAction</c>.</param>
    /// <param name="TargetDirectory">
    /// Absolute path of the directory to drop into. Null only when there was no target at all;
    /// it is populated even for a rejected plan, so a caller can log where the drop landed.
    /// </param>
    /// <param name="RefusedDirectories">
    /// Payload entries left out because they would have swallowed their own destination. The rest
    /// of the drop still goes ahead, so these are worth telling the user about.
    /// </param>
    public sealed record DropPlan(
        DropRejection Rejection,
        IReadOnlyList<string> Files,
        string? TargetDirectory,
        IReadOnlyList<string> RefusedDirectories)
    {
        /// <summary>True when the drop should be carried out. Implies <see cref="TargetDirectory"/> is not null.</summary>
        public bool IsActionable => Rejection == DropRejection.None;

        internal static DropPlan Rejected(
            DropRejection rejection,
            string? targetDirectory = null,
            IReadOnlyList<string>? refusedDirectories = null) =>
            new(rejection, [], targetDirectory, refusedDirectories ?? []);
    }

    /// <summary>
    /// Decides which of the dropped paths may be moved into the directory implied by <paramref name="targetItem"/>.
    ///
    /// Rules, in order:
    /// 1. A drop onto a file resolves to the directory that holds it.
    /// 2. The project root is not a drop target: everything belongs under one of the top-level directories.
    /// 3. An in-tree drag is narrowed to the selection. An external file drop is left alone.
    /// 4. A directory that contains the target is refused: it cannot be moved inside itself.
    ///    Only that entry is dropped, so the rest of the drop still goes through.
    /// 5. The target directory itself is never moved into itself.
    /// 6. An entry that lives inside another entry is redundant - it travels with its ancestor.
    /// 7. Anything already sitting directly in the target directory is dropped on move,
    ///    or kept when <paramref name="isCopy"/> is true (duplicate in place).
    /// </summary>
    public static DropPlan PlanDrop(
        FileSystemModel? targetItem,
        DropPayload payload,
        IReadOnlyList<FileSystemModel> selectedModels,
        bool isCopy)
    {
        if (targetItem is null || (!targetItem.IsDirectory && targetItem.Parent is null))
        {
            return DropPlan.Rejected(DropRejection.NoTarget);
        }

        var targetDirModel = targetItem.TargetDir;
        var targetDirPath = targetDirModel.FullName;

        // Only <ProjectDir> has no parent, and dropping there would take files out of the mod.
        if (targetDirModel.Parent is null)
        {
            return DropPlan.Rejected(DropRejection.ProjectRoot, targetDirPath);
        }

        var paths = payload.Paths
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (payload.Source == DropSource.TreeRows && selectedModels.Count > 0)
        {
            var selectedPaths = selectedModels.Select(model => model.FullName).ToList();
            paths = paths.Where(path => selectedPaths.Any(selected => IsSamePath(selected, path))).ToList();
        }

        // A directory cannot be moved inside itself. Refuse just that entry so legal siblings still move.
        var refusedDirectories = paths.Where(path => IsInsideDirectory(targetDirPath, path)).ToList();

        var candidates = paths
            .Where(path => !IsInsideDirectory(targetDirPath, path))
            .Where(path => !IsSamePath(path, targetDirPath))
            .ToList();

        // Keep children with their parent so they are not moved twice.
        var files = candidates
            .Where(path => !candidates.Any(other => IsInsideDirectory(path, other)))
            .ToList();

        // Dropping something back where it already sits is a no-op unless copying in place.
        if (!isCopy)
        {
            files = files.Where(path => !IsSamePath(ParentDirectoryOf(path), targetDirPath)).ToList();
        }

        if (files.Count == 0)
        {
            return DropPlan.Rejected(
                refusedDirectories.Count > 0 ? DropRejection.DirectoryIntoOwnDescendant : DropRejection.NothingToMove,
                targetDirPath,
                refusedDirectories);
        }

        return new DropPlan(DropRejection.None, files, targetDirPath, refusedDirectories);
    }

    #region Path comparison

    private static string ParentDirectoryOf(string path) =>
        Path.GetDirectoryName(TrimSeparator(path)) ?? "";

    public static bool IsSamePath(string left, string right) =>
        left.Length > 0
        && right.Length > 0
        && string.Equals(TrimSeparator(left), TrimSeparator(right), StringComparison.OrdinalIgnoreCase);

    public static bool IsInsideDirectory(string path, string directory)
    {
        var parent = TrimSeparator(directory);
        var candidate = TrimSeparator(path);

        if (parent.Length == 0
            || candidate.Length <= parent.Length
            || !candidate.StartsWith(parent, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return IsSeparator(parent[^1]) || IsSeparator(candidate[parent.Length]);
    }

    private static string TrimSeparator(string path) => Path.TrimEndingDirectorySeparator(path);

    private static bool IsSeparator(char character) =>
        character == Path.DirectorySeparatorChar || character == Path.AltDirectorySeparatorChar;

    #endregion
}
