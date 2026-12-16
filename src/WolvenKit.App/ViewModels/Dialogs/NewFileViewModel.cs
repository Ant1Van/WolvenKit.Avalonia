using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Controls;
using WolvenKit.Common;
using WolvenKit.Common.Model;
using WolvenKit.Common.Services;
using WolvenKit.Core.Extensions;
using WolvenKit.Core.Interfaces;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.Types;

namespace WolvenKit.App.ViewModels.Dialogs;

/// <summary>
/// Cross-platform port of upstream WolvenKit.App.ViewModels.Dialogs.NewFileViewModel,
/// supporting both the upstream DI-driven DialogViewModel workflow and direct project-root creation.
/// </summary>
public partial class NewFileViewModel : DialogViewModel
{
    public delegate Task ReturnHandler(NewFileViewModel? file);
    public ReturnHandler? FileHandler;

    private readonly IProjectManager? _projectManager;
    private readonly ISettingsManager? _settingsManager;
    private readonly ILoggerService? _loggerService;
    private readonly RedTypeTemplateService? _redTypeTemplateService;

    private readonly string? _projectRoot;
    private readonly string _projectName;
    private readonly string? _authorName;
    private readonly string? _targetFolderRelative;

    public NewFileViewModel(
        IProjectManager projectManager,
        ISettingsManager settingsManager,
        ILoggerService loggerService,
        RedTypeTemplateService redTypeTemplateService)
    {
        _projectManager = projectManager;
        _settingsManager = settingsManager;
        _loggerService = loggerService;
        _redTypeTemplateService = redTypeTemplateService;
        _projectName = projectManager.ActiveProject?.Name ?? "Mod";
        _authorName = projectManager.ActiveProject?.Author;

        Title = "Create new file";

        try
        {
            Categories = new ObservableCollection<FileCategoryModel>(LoadCategories());
            SelectedCategory = Categories.FirstOrDefault();
            _redTypeTemplateDropdownViewModel = new RedTypeTemplateDropdownViewModel(_redTypeTemplateService, _loggerService);
        }
        catch (Exception e)
        {
            _loggerService.Error(e);
            throw;
        }
    }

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

        Title = "Create new file";
        Categories = new ObservableCollection<FileCategoryModel>(LoadCategories());
        SelectedCategory = Categories.FirstOrDefault();
        _redTypeTemplateDropdownViewModel = null!;
    }

    [ObservableProperty]
    private RedTypeTemplateDropdownViewModel _redTypeTemplateDropdownViewModel;

    public string Title { get; set; }

    [ObservableProperty] private string? _text;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OkCommand))]
    private bool _isCreating;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OkCommand))]
    private string? _fileName;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OkCommand))]
    private string? _fullPath;

    [ObservableProperty] private ObservableCollection<FileCategoryModel> _categories = new();

    [ObservableProperty] private FileCategoryModel? _selectedCategory;

    [ObservableProperty] private AddFileModel? _selectedFile;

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

        if (_projectManager is not null)
        {
            var project = _projectManager.ActiveProject;
            if (project is null)
            {
                return;
            }

            var ext = value.Extension.NotNull().ToLowerInvariant();
            FileName = SelectedFile?.Type switch
            {
                EWolvenKitFile.TweakXl => Path.Combine(GetTweakDir(), $"untitled.{ext}"),
                EWolvenKitFile.RedScript => Path.Combine(GetScriptDir(), $"untitled.{ext}"),
                EWolvenKitFile.ArchiveXl => $"{project.Name}.{ext}",
                EWolvenKitFile.CETLua => Path.Combine(GetCetDir(), $"init.{ext}"),
                _ => $"{value.Name.NotNull().Split(' ').First()}1.{ext}",
            };

            if (RedTypeTemplateDropdownViewModel is not null)
            {
                var type = RedTypeTemplateService.ParseType(value.Name ?? "");
                if (type != null)
                {
                    RedTypeTemplateDropdownViewModel.RequestedType = type;
                }
            }

            return;
        }

        var localExt = (value.Extension ?? "").ToLowerInvariant();
        FileName = value.Type switch
        {
            EWolvenKitFile.TweakXl => $"untitled.{localExt}",
            EWolvenKitFile.RedScript => $"untitled.{localExt}",
            EWolvenKitFile.ArchiveXl => $"{_projectName}.{localExt}",
            EWolvenKitFile.CETLua => $"init.{localExt}",
            _ => $"{(value.Name ?? "file").Split(' ').First()}1.{localExt}"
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

        if (_projectManager is not null)
        {
            if (_projectManager.ActiveProject is null)
            {
                FullPath = null;
                WhyNotCreate = "";
                OnPropertyChanged(nameof(CanCreate));
                return;
            }

            var extension = $".{SelectedFile.Extension}";
            var fileName = string.IsNullOrEmpty(FileName) || FileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
                ? FileName
                : FileName + extension;
            FullPath = Path.Combine(GetDefaultDir(SelectedFile.Type), fileName);
            WhyNotCreate = File.Exists(FullPath) ? "Filename already in use" : "";
            OnPropertyChanged(nameof(CanCreate));
            return;
        }

        var raw = FileName.Trim().Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        var ext = string.IsNullOrEmpty(SelectedFile.Extension) ? "" : "." + SelectedFile.Extension;
        var withExt = string.IsNullOrEmpty(ext) || raw.EndsWith(ext, StringComparison.OrdinalIgnoreCase)
            ? raw
            : raw + ext;

        var baseDir = GetDefaultDir(SelectedFile.Type);
        var candidate = Path.GetFullPath(Path.Combine(baseDir, withExt));
        var rootWithSep = _projectRoot!.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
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

    private string GetTweakDir() =>
        _projectManager!.ActiveProject!.GetResourceTweakDirectory(_settingsManager!.UseAuthorNameAsSubfolder);

    private string GetScriptDir() =>
        _projectManager!.ActiveProject!.GetResourceScriptsDirectory(_settingsManager!.UseAuthorNameAsSubfolder);

    private string GetCetDir() => _projectManager!.ActiveProject!.GetResourceCETDirectory();

    public string GetDefaultDir(EWolvenKitFile type)
    {
        if (_projectManager is not null)
        {
            ArgumentNullException.ThrowIfNull(_projectManager.ActiveProject);

            return type switch
            {
                EWolvenKitFile.TweakXl => GetTweakDir(),
                EWolvenKitFile.Cr2w => _projectManager.ActiveProject.ModDirectory,
                EWolvenKitFile.ArchiveXl => _projectManager.ActiveProject.ResourcesDirectory,
                EWolvenKitFile.RedScript => GetScriptDir(),
                EWolvenKitFile.CETLua => GetCetDir(),
                EWolvenKitFile.WScript => throw new NotImplementedException(),
                EWolvenKitFile.Other => throw new NotImplementedException(),
                _ => throw new ArgumentOutOfRangeException(nameof(type)),
            };
        }

        var modDir = Path.Combine(_projectRoot!, "source", "archive");
        var resourcesDir = Path.Combine(_projectRoot!, "source", "resources");

        if (type == EWolvenKitFile.Cr2w &&
            _targetFolderRelative is not null &&
            (_targetFolderRelative.Equals("source/archive", StringComparison.OrdinalIgnoreCase) ||
             _targetFolderRelative.StartsWith("source/archive/", StringComparison.OrdinalIgnoreCase)))
        {
            return Path.GetFullPath(Path.Combine(_projectRoot!, _targetFolderRelative.Replace('/', Path.DirectorySeparatorChar)));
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

    private bool CanExecuteOk() => !IsCreating && FileName is not null && !string.IsNullOrEmpty(FileName) && !File.Exists(FullPath);

    [RelayCommand(CanExecute = nameof(CanExecuteOk))]
    private void Ok()
    {
        IsCreating = true;
        FileHandler?.Invoke(this);
    }

    [RelayCommand]
    private void Cancel()
    {
        FileHandler?.Invoke(null);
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
