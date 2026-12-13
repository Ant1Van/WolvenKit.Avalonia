using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Xml.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using WolvenKit.Common;
using WolvenKit.Common.Model;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;

namespace WolvenKit.App.ViewModels.Dialogs;

/// <summary>
/// Cross-platform port of upstream WolvenKit.App.ViewModels.Dialogs.NewFileViewModel
/// and AppViewModel.OpenFromNewFileAsync, loading WolvenKitFileDefinitions.xml and
/// all RED4 CR2W file types from FileTypeHelper.FileTypes.
/// </summary>
public partial class NewFileViewModel : ObservableObject
{
    private readonly string _projectRoot;
    private readonly string _projectName;
    private readonly string? _authorName;
    private readonly string? _targetFolderRelative;

    public NewFileViewModel(
        string projectRoot,
        string projectName,
        string? authorName = null,
        string? targetFolderRelative = null)
    {
        _projectRoot = Path.GetFullPath(projectRoot);
        _projectName = string.IsNullOrWhiteSpace(projectName) ? "Mod" : projectName.Trim();
        _authorName = string.IsNullOrWhiteSpace(authorName) ? null : authorName.Trim();
        _targetFolderRelative = string.IsNullOrWhiteSpace(targetFolderRelative)
            ? null
            : targetFolderRelative.Replace('\\', '/').Trim('/');

        Categories = new ObservableCollection<FileCategoryModel>(LoadCategories());
        SelectedCategory = Categories.FirstOrDefault();
    }

    public string Title => "Create new file";

    [ObservableProperty] private ObservableCollection<FileCategoryModel> _categories = new();

    [ObservableProperty] private FileCategoryModel? _selectedCategory;

    [ObservableProperty] private AddFileModel? _selectedFile;

    [ObservableProperty] private string? _fileName;

    [ObservableProperty] private string? _fullPath;

    [ObservableProperty] private string? _whyNotCreate;

    [ObservableProperty] private bool _useAuthorNameAsSubfolder;

    public bool CanCreate =>
        SelectedFile is not null &&
        !string.IsNullOrWhiteSpace(FileName) &&
        !string.IsNullOrWhiteSpace(FullPath) &&
        string.IsNullOrEmpty(WhyNotCreate);

    partial void OnSelectedFileChanged(AddFileModel? value)
    {
        if (value is null)
        {
            FullPath = null;
            WhyNotCreate = "";
            OnPropertyChanged(nameof(CanCreate));
            return;
        }

        var ext = (value.Extension ?? "").ToLowerInvariant();
        FileName = value.Type switch
        {
            EWolvenKitFile.TweakXl => $"untitled.{ext}",
            EWolvenKitFile.RedScript => $"untitled.{ext}",
            EWolvenKitFile.ArchiveXl => $"{_projectName}.{ext}",
            EWolvenKitFile.CETLua => $"init.{ext}",
            _ => $"{(value.Name ?? "file").Split(' ').First()}1.{ext}"
        };
        UpdateFullPath();
    }

    partial void OnFileNameChanged(string? value) => UpdateFullPath();

    partial void OnUseAuthorNameAsSubfolderChanged(bool value) => UpdateFullPath();

    private void UpdateFullPath()
    {
        if (SelectedFile is null || string.IsNullOrWhiteSpace(FileName))
        {
            FullPath = null;
            WhyNotCreate = "";
            OnPropertyChanged(nameof(CanCreate));
            return;
        }

        var raw = FileName.Trim().Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        var extension = string.IsNullOrEmpty(SelectedFile.Extension) ? "" : "." + SelectedFile.Extension;
        var withExt = string.IsNullOrEmpty(extension) || raw.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
            ? raw
            : raw + extension;

        var baseDir = GetDefaultDir(SelectedFile.Type);
        var candidate = Path.GetFullPath(Path.Combine(baseDir, withExt));
        var rootWithSep = _projectRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        if (!candidate.StartsWith(rootWithSep, comparison))
        {
            FullPath = candidate;
            WhyNotCreate = "Path must stay inside the project folder.";
        }
        else if (File.Exists(candidate) || Directory.Exists(candidate))
        {
            FullPath = candidate;
            WhyNotCreate = "Filename already in use";
        }
        else
        {
            FullPath = candidate;
            WhyNotCreate = "";
        }

        OnPropertyChanged(nameof(CanCreate));
    }

    public string GetDefaultDir(EWolvenKitFile type)
    {
        var modDir = Path.Combine(_projectRoot, "source", "archive");
        var resourcesDir = Path.Combine(_projectRoot, "source", "resources");

        if (type == EWolvenKitFile.Cr2w &&
            _targetFolderRelative is not null &&
            (_targetFolderRelative.Equals("source/archive", StringComparison.OrdinalIgnoreCase) ||
             _targetFolderRelative.StartsWith("source/archive/", StringComparison.OrdinalIgnoreCase)))
        {
            return Path.GetFullPath(Path.Combine(_projectRoot, _targetFolderRelative.Replace('/', Path.DirectorySeparatorChar)));
        }

        var subFolder = UseAuthorNameAsSubfolder && !string.IsNullOrWhiteSpace(_authorName)
            ? _authorName
            : _projectName;

        return type switch
        {
            EWolvenKitFile.Cr2w => modDir,
            EWolvenKitFile.TweakXl => Path.Combine(resourcesDir, "r6", "tweaks", subFolder),
            EWolvenKitFile.ArchiveXl => resourcesDir,
            EWolvenKitFile.RedScript => Path.Combine(resourcesDir, "r6", "scripts", subFolder),
            EWolvenKitFile.CETLua => Path.Combine(resourcesDir, "bin", "x64", "plugins", "cyber_engine_tweaks", "mods", _projectName),
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
    }

    public async Task<string> CreateFileAsync()
    {
        if (SelectedFile is null || string.IsNullOrWhiteSpace(FullPath) || !CanCreate)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(WhyNotCreate) ? "Select a file type and valid name." : WhyNotCreate);

        var targetPath = FullPath;
        var selected = SelectedFile;
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        await Task.Run(() =>
        {
            switch (selected.Type)
            {
                case EWolvenKitFile.ArchiveXl:
                case EWolvenKitFile.TweakXl:
                case EWolvenKitFile.RedScript:
                case EWolvenKitFile.CETLua:
                    using (var fs = new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        if (!string.IsNullOrEmpty(selected.Template))
                        {
                            using var resource = typeof(NewFileViewModel).Assembly
                                .GetManifestResourceStream($"WolvenKit.App.Resources.{selected.Template}");
                            resource?.CopyTo(fs);
                        }
                    }
                    break;

                case EWolvenKitFile.Cr2w:
                    var rootType = ResolveCr2wRootType(selected)
                        ?? throw new InvalidOperationException($"Could not resolve RED4 root class for '{selected.Name}' (.{selected.Extension}).");
                    var rootChunk = (RedBaseClass)RedTypeManager.CreateRedType(rootType);
                    var cr2w = new CR2WFile { RootChunk = rootChunk };
                    using (var fs = new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var writer = new CR2WWriter(fs))
                    {
                        writer.WriteFile(cr2w);
                    }
                    break;

                default:
                    throw new NotSupportedException($"Unsupported file type: {selected.Type}");
            }
        });

        UpdateFullPath();
        return targetPath;
    }

    public static List<FileCategoryModel> LoadCategories()
    {
        using var stream = typeof(NewFileViewModel).Assembly
            .GetManifestResourceStream("WolvenKit.App.Resources.WolvenKitFileDefinitions.xml")
            ?? throw new InvalidOperationException("Embedded WolvenKitFileDefinitions.xml resource not found.");

        var serializer = new XmlSerializer(typeof(WolvenKitFileDefinitions));
        if (serializer.Deserialize(stream) is not WolvenKitFileDefinitions defs)
            throw new InvalidDataException("Failed to deserialize WolvenKitFileDefinitions.xml.");

        var cr2wCategory = defs.Categories.First(x => x.Name == "CR2W Files");
        cr2wCategory.Files ??= [];

        foreach (var ext in Enum.GetValues<ERedExtension>())
        {
            var rootClass = GetResourceClassFromExtension(ext);
            if (rootClass is null)
                continue;

            cr2wCategory.Files.Add(new AddFileModel(rootClass, $"A .{ext} File", ext.ToString(), EWolvenKitFile.Cr2w, ""));
        }

        cr2wCategory.Files = cr2wCategory.Files.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return defs.Categories;
    }

    public static string? GetResourceClassFromExtension(ERedExtension extension)
    {
        foreach (var fileType in FileTypeHelper.FileTypes)
        {
            if (fileType.Extension == extension)
                return fileType.RootType.Name;
        }
        return null;
    }

    public static Type? ResolveCr2wRootType(AddFileModel file)
    {
        if (!string.IsNullOrWhiteSpace(file.Extension) &&
            Enum.TryParse<ERedExtension>(file.Extension, ignoreCase: true, out var ext))
        {
            foreach (var fileType in FileTypeHelper.FileTypes)
            {
                if (fileType.Extension == ext)
                    return fileType.RootType;
            }
        }

        if (!string.IsNullOrWhiteSpace(file.Name))
            return typeof(RedBaseClass).Assembly.GetType($"WolvenKit.RED4.Types.{file.Name}");

        return null;
    }
}
