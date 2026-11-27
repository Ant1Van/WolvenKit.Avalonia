namespace WolvenKit.Application;

public enum ArchiveSourceKind { Manual, RedMod, LegacyMod, Expansion, Base }

public sealed record ArchiveSource(string Path, string RelativePath, ArchiveSourceKind Kind);
public sealed record InstallationSources(GameInstallation Installation, IReadOnlyList<ArchiveSource> Archives, IReadOnlyList<string> Warnings)
{
    internal IReadOnlyList<string> RedModLoadOrder { get; init; } = [];
}

public static class ArchiveSources
{
    private static readonly string[] BaseOrder = ["memoryresident", "ep1", "basegame", "audio", "lang"];

    public static IReadOnlyList<ArchiveSource> Discover(string installation, CancellationToken token = default) =>
        Scan(installation, token).Archives;

    public static InstallationSources Scan(string installation, CancellationToken token = default, ArchiveLayout? expectedLayout = null)
    {
        token.ThrowIfCancellationRequested();
        var selected = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installation));
        var components = new Stack<string>();
        for (var part = selected; part is not null; part = Path.GetDirectoryName(part))
            components.Push(part);
        while (components.TryPop(out var part))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (IsLink(part))
                    throw new InvalidDataException("Installation paths cannot traverse a symbolic link or reparse point.");
            }
            catch (FileNotFoundException) { break; }
            catch (DirectoryNotFoundException) { break; }
        }

        var root = selected;
        if (File.Exists(selected) && Path.GetFileName(selected).Equals("Cyberpunk2077.exe", StringComparison.OrdinalIgnoreCase) &&
            Directory.GetParent(selected) is { } x64 && x64.Name.Equals("x64", StringComparison.OrdinalIgnoreCase) &&
            x64.Parent is { } bin && bin.Name.Equals("bin", StringComparison.OrdinalIgnoreCase) && bin.Parent is { } game)
            root = game.FullName;
        else if (Directory.Exists(selected) && Path.GetFileName(selected).Equals("Cyberpunk2077.app", StringComparison.OrdinalIgnoreCase) &&
            Directory.Exists(Path.Combine(selected, "Contents")))
            root = Directory.GetParent(selected)!.FullName;

        var archive = Path.Combine(root, "archive");
        var layouts = new[] { "pc", "Mac" }.Select(name => Path.Combine(archive, name))
            .Where(path => IsDirectory(archive) && IsDirectory(path) && IsDirectory(Path.Combine(path, "content")))
            .ToArray();
        if (layouts.Length != 1)
            throw new InvalidDataException("Select a Cyberpunk 2077 installation with one archive/pc or archive/Mac layout.");
        var layout = layouts[0];
        var kind = Path.GetFileName(layout) == "Mac" ? ArchiveLayout.Mac : ArchiveLayout.Pc;
        if (expectedLayout is { } expected && expected != kind)
            throw new InvalidDataException("The saved game layout has changed. Confirm the installation again.");
        var inspection = new ScanBudget(token);
        var baseArchives = OrderedGame(Path.Combine(layout, "content"), inspection).ToArray();
        if (baseArchives.Length == 0)
            throw new InvalidDataException("No supported base archives were found in the installation.");

        // ArchiveManager keeps the directory enumeration order, and sorts each REDmod folder descending.
        var redmodFolders = Directories(Path.Combine(root, "mods"), inspection)
            .Select(path => (Path: path, Archives: Archives(Path.Combine(path, "archives"), inspection, recursive: true)
                .OrderDescending(StringComparer.Ordinal).ToArray())).ToArray();
        var legacyDirectory = Path.Combine(layout, "mod");
        var legacy = new HashSet<string>(Archives(legacyDirectory, inspection),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var warnings = ReadRedModWarnings(root, token).ToList();
        var modlist = Path.Combine(legacyDirectory, "modlist.txt");
        if (IsDirectory(legacyDirectory) && File.Exists(modlist) && !IsLink(modlist))
            foreach (var name in ReadModList(modlist, warnings))
            {
                inspection.Visit();
                if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(['/', '\\', ':']) >= 0)
                    continue;
                var candidate = Path.Combine(legacyDirectory, name);
                if (!name.EndsWith(".archive", StringComparison.OrdinalIgnoreCase)) continue;
                if (File.Exists(candidate) && !IsLink(candidate)) legacy.Add(candidate);
                else if (warnings.Count < 100) warnings.Add($"Legacy mod archive is missing or inaccessible: {name}.");
            }
        var result = new List<ArchiveSource>();
        Add(redmodFolders.OrderBy(folder => folder.Path, StringComparer.Ordinal).SelectMany(folder => folder.Archives), ArchiveSourceKind.RedMod);
        Add(legacy.Order(StringComparer.Ordinal), ArchiveSourceKind.LegacyMod);
        Add(OrderedGame(Path.Combine(layout, "ep1"), inspection), ArchiveSourceKind.Expansion);
        Add(baseArchives, ArchiveSourceKind.Base);
        return new(new(root, kind), result, warnings)
        {
            RedModLoadOrder = redmodFolders.SelectMany(folder => folder.Archives).ToArray()
        };

        void Add(IEnumerable<string> paths, ArchiveSourceKind kind)
        {
            foreach (var path in paths)
            {
                token.ThrowIfCancellationRequested();
                result.Add(new(path, Path.GetRelativePath(root, path).Replace('\\', '/'), kind));
            }
        }
    }

    private static IEnumerable<string> ReadModList(string path, List<string> warnings)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 1024 * 1024)
        {
            warnings.Add("Legacy mod archive list exceeds 1 MiB.");
            yield break;
        }
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line) yield return line;
    }

    private static IReadOnlyList<string> ReadRedModWarnings(string root, CancellationToken token)
    {
        var path = root;
        foreach (var part in new[] { "r6", "cache", "modded" })
        {
            path = Path.Combine(path, part);
            if (!IsDirectory(path)) return [];
        }
        var metadata = Path.Combine(path, "mods.json");
        if (!File.Exists(metadata) || IsLink(metadata)) return [];
        var warnings = new List<string>();
        try
        {
            using var stream = File.OpenRead(metadata);
            if (stream.Length > 1024 * 1024) return ["REDmod deployment metadata exceeds 1 MiB."];
            using var document = System.Text.Json.JsonDocument.Parse(stream);
            foreach (var mod in document.RootElement.GetProperty("mods").EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                if (!mod.GetProperty("enabled").GetBoolean()) continue;
                var name = mod.GetProperty("folder").GetString();
                if (string.IsNullOrEmpty(name) || name is "." or ".." || name.IndexOfAny(['/', '\\', ':']) >= 0)
                {
                    warnings.Add("REDmod metadata contains an invalid folder name.");
                    continue;
                }
                if (!mod.GetProperty("deployed").GetBoolean()) warnings.Add($"REDmod is enabled but not deployed: {name}.");
                var mods = Path.Combine(root, "mods");
                if (!IsDirectory(mods) || !IsDirectory(Path.Combine(mods, name)))
                    warnings.Add($"REDmod is enabled but its folder is missing: {name}.");
            }
        }
        catch (Exception error) when (error is System.Text.Json.JsonException or InvalidOperationException
            or KeyNotFoundException or IOException or UnauthorizedAccessException)
        {
            warnings.Add("Could not read REDmod deployment metadata.");
        }
        return warnings;
    }

    public static IReadOnlyList<string> DetectCandidates()
    {
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var steam = OperatingSystem.IsMacOS()
            ? Path.Combine(user, "Library/Application Support/Steam")
            : OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam")
                : Path.Combine(user, ".local/share/Steam");
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var roots = SteamLibraries(steam).Prepend(steam)
            .Select(path => Path.Combine(path, "steamapps", "common", "Cyberpunk 2077"))
            .ToList();
        if (OperatingSystem.IsWindows()) roots.AddRange(WindowsInstallationHints());
        return roots.Where(Directory.Exists).Distinct(comparer).Take(64).ToArray();
    }

    private static IReadOnlyList<string> SteamLibraries(string steam)
    {
        var path = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        try
        {
            if (!File.Exists(path) || IsLink(path)) return [];
            using var stream = File.OpenRead(path);
            if (stream.Length > 1024 * 1024) return [];
            using var reader = new StreamReader(stream);
            var libraries = new List<string>();
            while (libraries.Count < 64 && reader.ReadLine() is { } line)
            {
                var value = line.Trim();
                if (!value.StartsWith("\"path\"", StringComparison.Ordinal)) continue;
                value = value[6..].Trim();
                if (value.Length < 3 || value[0] != '"' || value[^1] != '"') continue;
                value = value[1..^1].Replace("\\\\", "\\", StringComparison.Ordinal);
                if (Path.IsPathFullyQualified(value)) libraries.Add(value);
            }
            return libraries;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static IReadOnlyList<string> WindowsInstallationHints()
    {
        var roots = new List<string>();
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
        {
            try
            {
                using var hive = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view);
                using var uninstall = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;
                foreach (var name in uninstall.GetSubKeyNames().Take(4096))
                {
                    using var item = uninstall.OpenSubKey(name);
                    if (item?.GetValue("DisplayName") is string title && title.Contains("Cyberpunk 2077", StringComparison.OrdinalIgnoreCase) &&
                        item.GetValue("InstallLocation") is string location && Path.IsPathFullyQualified(location))
                        roots.Add(location);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return roots;
    }

    private static IEnumerable<string> OrderedGame(string path, ScanBudget inspection) =>
        Archives(path, inspection).Select(file =>
        {
            var name = Path.GetFileName(file);
            var separator = name.IndexOf('_');
            return (File: file, Rank: separator < 0 ? -1 : Array.IndexOf(BaseOrder, name[..separator]));
        }).Where(item => item.Rank >= 0).OrderBy(item => item.Rank).ThenBy(item => item.File, StringComparer.Ordinal)
            .Select(item => item.File);

    private static IEnumerable<string> Archives(string folder, ScanBudget inspection, bool recursive = false, int depth = 0)
    {
        if (!IsDirectory(folder)) yield break;
        if (depth > 24) throw new InvalidDataException("Archive discovery exceeded its directory depth limit.");
        foreach (var entry in Directory.EnumerateFiles(folder))
        {
            inspection.Visit();
            if (Path.GetExtension(entry).Equals(".archive", StringComparison.OrdinalIgnoreCase) && !IsLink(entry))
                yield return entry;
        }
        if (recursive)
            foreach (var child in Directories(folder, inspection))
                foreach (var file in Archives(child, inspection, true, depth + 1))
                    yield return file;
    }

    private static IEnumerable<string> Directories(string folder, ScanBudget inspection)
    {
        if (!IsDirectory(folder)) yield break;
        foreach (var path in Directory.EnumerateDirectories(folder))
        {
            inspection.Visit();
            if (IsDirectory(path)) yield return path;
        }
    }

    private static bool IsDirectory(string path) => Directory.Exists(path) && !IsLink(path);

    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private sealed class ScanBudget(CancellationToken token)
    {
        private int visited;
        private readonly System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();

        public void Visit()
        {
            token.ThrowIfCancellationRequested();
            if (++visited > 4096 || elapsed.Elapsed > TimeSpan.FromSeconds(10))
                throw new InvalidDataException("Archive discovery exceeded its scan limit. Choose a smaller installation.");
        }
    }
}
