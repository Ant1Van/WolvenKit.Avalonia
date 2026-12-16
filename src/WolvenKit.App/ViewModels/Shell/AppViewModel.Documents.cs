using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WolvenKit.App.Factories;
using WolvenKit.App.Interaction;
using WolvenKit.App.Models;
using WolvenKit.App.Models.Docking;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.Common;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.Core.Services;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;

namespace WolvenKit.App.ViewModels.Shell;

public partial class AppViewModel : ObservableObject
{
    private readonly IDocumentViewmodelFactory _documentViewmodelFactory;
    private readonly IArchiveManager _archiveManager;
    private readonly IProjectManager _projectManager;
    private readonly Red4ParserService _parser;
    private readonly ILoggerService _loggerService;
    private readonly IProgressService<double> _progressService;

    public AppViewModel(IDocumentViewmodelFactory documentViewmodelFactory, IArchiveManager archiveManager,
        Red4ParserService parser, ILoggerService loggerService, IProgressService<double> progressService, IProjectManager projectManager)
    {
        _documentViewmodelFactory = documentViewmodelFactory;
        _archiveManager = archiveManager;
        _parser = parser;
        _loggerService = loggerService;
        _progressService = progressService;
        _projectManager = projectManager;
        DockedViews.CollectionChanged += DockedViews_OnCollectionChanged;
    }

    [ObservableProperty]
    private ObservableCollection<IDockElement> _dockedViews = new();

    [ObservableProperty]
    private IDocumentViewModel? _activeDocument;

    [ObservableProperty]
    private string _title = "WolvenKit";

    [ObservableProperty]
    private DialogViewModel? _activeDialog;

    [ObservableProperty]
    private DialogViewModel? _activeOverlay;

    public bool HasActiveDialog => ActiveDialog is not null;

    partial void OnActiveDialogChanged(DialogViewModel? value) => OnPropertyChanged(nameof(HasActiveDialog));

    public Task SetActiveDialog(DialogViewModel? modalVm)
    {
        ActiveDialog = modalVm;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void CloseDialog()
    {
        ActiveDialog = null;
    }

    [RelayCommand]
    private async Task SaveFile()
    {
        if (ActiveDocument is DocumentViewModel doc)
        {
            await doc.Save(null!);
        }
        else if (ActiveDocument?.SaveCommand.CanExecute(null) == true)
        {
            ActiveDocument.SaveCommand.Execute(null);
        }
    }

    public Task<bool> AddFileToModAsync(ulong hash)
    {
        if (_projectManager.ActiveProject is not { } activeProject)
        {
            return Task.FromResult(false);
        }

        var lookup = _archiveManager.Lookup(hash);
        if (!lookup.HasValue || lookup.Value is not IGameFile gameFile)
        {
            return Task.FromResult(false);
        }

        var relativePath = gameFile.Name.Replace('\\', Path.DirectorySeparatorChar);
        var fullPath = Path.Combine(activeProject.ModDirectory, relativePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var fs = new FileStream(fullPath, FileMode.Create, FileAccess.Write);
        gameFile.Extract(fs);
        return Task.FromResult(true);
    }

    [RelayCommand]
    private async Task OpenRedFileAsync(FileEntry? file)
    {
        if (file is null)
        {
            return;
        }

        _progressService.IsIndeterminate = true;
        try
        {
            await using MemoryStream stream = new();
            await file.ExtractAsync(stream);
            if (OpenStream(stream, file.FileName, out var redfile))
            {
                var fileViewModel =
                    _documentViewmodelFactory.RedDocumentViewModel(redfile, file.FileName, this, file.Archive is not FileSystemArchive);
                if (!DockedViews.Contains(fileViewModel))
                {
                    DockedViews.Add(fileViewModel);
                }

                ActiveDocument = fileViewModel;
                UpdateTitle();
            }
        }
        catch (Exception e)
        {
            _loggerService.Error(e.Message);
        }
        finally
        {
            _progressService.IsIndeterminate = false;
        }
    }

    private bool OpenFileFromProject(ResourcePath path)
    {
        if (path == 0 || _archiveManager.ProjectArchive is not FileSystemArchive projArchive)
        {
            return false;
        }

        foreach (var (hash, file) in projArchive.Files)
        {
            if (path != hash || GetRedFile(file) is not { } fileViewModel)
            {
                continue;
            }

            if (!DockedViews.Contains(fileViewModel))
            {
                DockedViews.Add(fileViewModel);
            }

            ActiveDocument = fileViewModel;
            UpdateTitle();

            return true;

        }

        return false;
    }

    private RedDocumentViewModel? GetRedFile(IGameFile file)
    {
        if (_archiveManager.ProjectArchive is not FileSystemArchive projArchive)
        {
            return null;
        }

        using MemoryStream stream = new();
        file.Extract(stream);

        if (OpenStream(stream, file.FileName, out var redFile))
        {
            return _documentViewmodelFactory.RedDocumentViewModel(redFile,
                Path.Combine(projArchive.Project.ModDirectory, file.FileName),
                this);
        }

        return null;
    }

    public void OpenFileFromDepotPath(ResourcePath path)
    {
        foreach (var file in DockedViews.OfType<IDocumentViewModel>())
        {
            if (file is not RedDocumentViewModel redDocumentViewModel || redDocumentViewModel.RelativePath != path)
            {
                continue;
            }

            ActiveDocument = file;
            UpdateTitle();
            return;
        }

        if (OpenFileFromProject(path))
        {
            return;
        }

        OpenFileFromHash(path);
    }

    private void OpenFileFromHash(ResourcePath hash)
    {
        if (hash == 0)
        {
            return;
        }

        _progressService.IsIndeterminate = true;

        using MemoryStream stream = new();
        try
        {
            var file = _archiveManager.Lookup(hash);
            if (file is not { HasValue: true, Value: FileEntry fe })
            {
                return;
            }

            fe.Extract(stream);

            if (!OpenStream(stream, fe.FileName, out var redfile))
            {
                return;
            }

            var resourcePath = hash.GetResolvedText() ?? $"{Path.GetFileNameWithoutExtension(fe.FileName)}{fe.Extension}";
            var fileViewModel = _documentViewmodelFactory.RedDocumentViewModel(redfile, resourcePath, this, true);
            if (!DockedViews.Contains(fileViewModel))
            {
                DockedViews.Add(fileViewModel);
            }

            ActiveDocument = fileViewModel;
            UpdateTitle();
        }
        catch (Exception e)
        {
            _loggerService.Error(e.Message);
        }
        finally
        {
            _progressService.IsIndeterminate = false;
            stream.Close();
        }
    }
    private bool OpenStream(Stream stream, string path, [NotNullWhen(true)] out CR2WFile? file)
    {
        using var reader = new BinaryReader(stream);

        if (!_parser.TryReadRed4File(reader, out file))
        {
            _loggerService.Error($"Failed to read cr2w file {path}");
            return false;
        }

        return true;
    }

    [MemberNotNull(nameof(Title))]
    public void UpdateTitle()
    {
        var title = "";
        if (ActiveDocument is not null)
        {
            title += ActiveDocument.Header + " - ";
        }

        if (_projectManager.ActiveProject is not null)
        {
            title += _projectManager.ActiveProject.Name + " - ";
        }

        title += "WolvenKit";
        Title = title;
    }

    public event EventHandler? OpenDocumentChanged;
    private void DockedViews_OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var dockElement in (e.OldItems ?? Array.Empty<object>()).OfType<IDockElement>())
        {
            dockElement.PropertyChanged -= DockedView_OnPropertyChanged;
            DockedViewVisibleChanged?.Invoke(sender, new DockedViewVisibleChangedEventArgs(dockElement));

            if (dockElement is RedDocumentViewModel redDocument)
            {
                redDocument.Dispose();
            }
        }

        foreach (var dockElement in (e.NewItems ?? Array.Empty<object>()).OfType<IDockElement>())
        {
            DockedViewVisibleChanged?.Invoke(sender, new DockedViewVisibleChangedEventArgs(dockElement));
            dockElement.PropertyChanged += DockedView_OnPropertyChanged;
        }

        OpenDocumentChanged?.Invoke(this, EventArgs.Empty);

    }

    public class DockedViewVisibleChangedEventArgs(IDockElement element)
    {
        public IDockElement Element { get; } = element;
    }


    public event EventHandler<DockedViewVisibleChangedEventArgs>? DockedViewVisibleChanged;

    private void DockedView_OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IDockElement.IsVisible) || sender is not IDockElement dockElement)
        {
            return;
        }

        DockedViewVisibleChanged?.Invoke(sender, new DockedViewVisibleChangedEventArgs(dockElement));
    }

    public async Task<RedDocumentViewModel?> OpenLocalFileAsync(string absolutePath)
    {
        if (string.IsNullOrWhiteSpace(absolutePath) || !File.Exists(absolutePath))
        {
            return null;
        }

        var fullPath = Path.GetFullPath(absolutePath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (DockedViews.OfType<RedDocumentViewModel>().FirstOrDefault(doc => string.Equals(doc.FilePath, fullPath, comparison)) is { } existing)
        {
            ActiveDocument = existing;
            UpdateTitle();
            return existing;
        }

        _progressService.IsIndeterminate = true;
        try
        {
            CR2WFile? redfile = null;
            var ok = await Task.Run(() =>
            {
                using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                return OpenStream(stream, fullPath, out redfile);
            });

            if (!ok || redfile is null)
            {
                return null;
            }

            var fileViewModel = _documentViewmodelFactory.RedDocumentViewModel(redfile, fullPath, this, isReadOnly: false);
            if (!DockedViews.Contains(fileViewModel))
            {
                DockedViews.Add(fileViewModel);
            }

            ActiveDocument = fileViewModel;
            UpdateTitle();
            return fileViewModel;
        }
        finally
        {
            _progressService.IsIndeterminate = false;
        }
    }

    public void CloseFile(IDocumentViewModel documentViewModel) => DockedViews.Remove(documentViewModel);

    public bool ShowConfirmationDialog(string dialogMessage, string dialogTitle = "")
    {
        var result = Interactions.ShowConfirmation((
            dialogMessage,
            dialogTitle,
            WMessageBoxImage.Question,
            WMessageBoxButtons.YesNo));

        return result == WMessageBoxResult.Yes;
    }
}
