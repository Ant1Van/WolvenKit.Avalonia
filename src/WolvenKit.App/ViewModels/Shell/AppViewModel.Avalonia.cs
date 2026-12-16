using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.Core.Interfaces;
using WolvenKit.RED4.Archive.CR2W;

namespace WolvenKit.App.ViewModels.Shell;

/// <summary>
/// Cross-platform Avalonia integration helpers on AppViewModel, preserving compatibility with the
/// desktop workbench and test suite alongside the full upstream AppViewModel implementation.
/// </summary>
public partial class AppViewModel
{
    public event Action<string>? FileOpenRequested;
    public event Action? ModalCloseRequested;

    public bool HasActiveDialog => ActiveDialog is not null;

    partial void OnActiveDialogChanged(DialogViewModel? value) => OnPropertyChanged(nameof(HasActiveDialog));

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
}
