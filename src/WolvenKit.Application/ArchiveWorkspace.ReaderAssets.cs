using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Common.Model;
using WolvenKit.Contracts;
using WolvenKit.Core.Interfaces;

namespace WolvenKit.Application;

public sealed partial class ArchiveWorkspace
{
    public bool UsesDirectReader => readerArchives is not null;

    private WorkspacePage BrowseReaderAssets(IReadOnlyList<ArchiveDescriptor> sources, ArchiveBrowserScope scope,
        ArchiveQuery query, string? rootType, CancellationToken token,
        IReadOnlyDictionary<string, IReadOnlyList<ulong>>? dependenciesByArchive = null)
    {
        var sourcePaths = sources.ToDictionary(archive => archive.Path, OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var connected = readerArchives!.Archives.Items.Where(archive => sourcePaths.ContainsKey(archive.ArchiveAbsolutePath));
        var directory = query.Directory.Replace('\\', '/').Trim('/');
        var prefix = directory.Length == 0 ? "" : directory + "/";
        var files = connected.SelectMany(archive => archive.Files.Values);
        IEnumerable<VirtualDirectory> folders = [];

        var root = scope == ArchiveBrowserScope.Game ? readerGameRoot?.Invoke() : null;
        if (scope == ArchiveBrowserScope.Archive && sources.Count == 1 && readerModRoots is not null &&
            readerArchives.Archives.Lookup(sources[0].Path) is { HasValue: true } archive)
        {
            root = readerModRoots.Invoke().FirstOrDefault(model => model.FullName == archive.Value.ArchiveRelativePath);
        }

        if (root is not null && (query.FoldersOnly || directory.Length != 0))
        {
            var node = FindFolder(root, directory);
            folders = node?.RedFileSystemModels.Select(folder => new VirtualDirectory(prefix + folder.Name, folder.Name,
                folder.Files.Count)) ?? [];
            if (!query.FoldersOnly && !query.Recursive)
                files = node?.Files ?? Enumerable.Empty<IGameFile>();
        }
        else if (query.IncludeDirectories && query.FoldersOnly)
        {
            folders = files.Select(file => file.Name.Replace('\\', '/'))
                .Where(path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(path => path[prefix.Length..])
                .Where(path => path.Contains('/'))
                .GroupBy(path => path.Split('/')[0], StringComparer.OrdinalIgnoreCase)
                .Select(group => new VirtualDirectory(prefix + group.Key, group.Key, group.Count()))
                .OrderBy(folder => folder.Name, StringComparer.OrdinalIgnoreCase);
        }

        var displayedFolders = new List<VirtualDirectory>();
        var folderCount = 0;
        foreach (var folder in folders)
        {
            token.ThrowIfCancellationRequested();
            if (folderCount++ >= query.FolderOffset && displayedFolders.Count < query.Limit)
                displayedFolders.Add(folder);
        }

        if (query.FoldersOnly)
            return new(0, query.Offset, [], displayedFolders, folderCount);

        var hashes = query.Hashes?.ToHashSet();
        var dependencies = query.DependencyHashes?.ToHashSet();
        var extension = query.Extension?.Trim().TrimStart('.');
        if (dependenciesByArchive is not null)
        {
            files = files.Where(file =>
                sourcePaths.TryGetValue(file.GetArchive().ArchiveAbsolutePath, out var source) &&
                dependenciesByArchive.TryGetValue(source.Id, out var targets) && targets.Contains(file.Key));
        }

        files = AssetBrowserViewModel.SearchFiles(files, query.Text);
        if (scope != ArchiveBrowserScope.Archive &&
            !(scope == ArchiveBrowserScope.AllSources && dependenciesByArchive is not null))
            files = files.GroupBy(file => file.Key).Select(group => group.First());

        var matches = new List<WorkspaceResource>();
        var matchCount = 0;
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            var name = file.Name.Replace('\\', '/');
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                (!query.Recursive && name.AsSpan(prefix.Length).Contains('/')) ||
                (hashes is not null && !hashes.Contains(file.Key)) ||
                (dependencies is not null && !dependencies.Contains(file.Key)) ||
                (!string.IsNullOrEmpty(extension) && !extension.Equals(file.Extension.TrimStart('.'), StringComparison.OrdinalIgnoreCase)))
                continue;

            var source = sourcePaths[file.GetArchive().ArchiveAbsolutePath];
            var knownType = knownTypes.GetValueOrDefault(new(source.Id, file.Key));
            if (!string.IsNullOrWhiteSpace(rootType) && !string.Equals(rootType, knownType, StringComparison.OrdinalIgnoreCase))
                continue;

            if (matchCount++ >= query.Offset && matches.Count < query.Limit)
                matches.Add(new(source, new(file.Key, file.Name, file.Size, file.Extension), knownType));
        }

        return new(matchCount, query.Offset, matches, displayedFolders, folderCount, HasMore: matchCount > query.Offset + matches.Count);
    }

    private static RedFileSystemModel? FindFolder(RedFileSystemModel root, string path)
    {
        var node = root;
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var child = node.RedFileSystemModels.FirstOrDefault(folder => folder.Name == part);
            if (child is null)
                return null;
            node = child;
        }

        return node;
    }
}
