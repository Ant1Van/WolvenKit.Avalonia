using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Common;
using WolvenKit.Common.Model.Arguments;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.Core.Services;

namespace WolvenKit.App.ViewModels.Exporters;

public partial class ExportViewModel : AbstractImportExportViewModel
{
    private readonly AppViewModel _appViewModel;
    private readonly ILoggerService _loggerService;
    private readonly IProjectManager _projectManager;
    private readonly IProgressService<double> _progressService;
    private readonly ImportExportHelper _importExportHelper;

    [ObservableProperty] private bool _hasItems;

    public ExportViewModel(
        AppViewModel appViewModel,
        IAppArchiveManager archiveManager,
        INotificationService notificationService,
        ISettingsManager settingsManager,
        ILoggerService loggerService,
        IProjectManager projectManager,
        IProgressService<double> progressService,
        ImportExportHelper importExportHelper) : base(archiveManager, notificationService, settingsManager, "Export Tool", "Export Tool")
    {
        _appViewModel = appViewModel;
        _loggerService = loggerService;
        _projectManager = projectManager;
        _progressService = progressService;
        _importExportHelper = importExportHelper;

        PropertyChanged += ImportExportViewModel_PropertyChanged;
    }

    #region Commands

    [RelayCommand(CanExecute = nameof(IsAnyFileSelected))]
    private void ImportSettings()
    {
        foreach (var item in Items.Where(x => x.IsChecked))
        {
            if (item.Properties is not ExportArgs)
            {
                continue;
            }

            if (Activator.CreateInstance(item.Properties.GetType()) is ImportExportArgs a)
            {
                item.SetProperties(a);
            }
        }
    }

    #endregion

    protected override async Task ExecuteProcessBulkAsync(bool all = false)
    {
        if (!Items.Any())
        {
            return;
        }

        var modDir = _projectManager.ActiveProject?.ModDirectory
            ?? (_archiveManager.ProjectArchive as FileSystemArchive)?.Project.ModDirectory;
        var rawDir = _projectManager.ActiveProject?.RawDirectory
            ?? (_archiveManager.ProjectArchive as FileSystemArchive)?.Project.RawDirectory;

        if (string.IsNullOrWhiteSpace(modDir) || string.IsNullOrWhiteSpace(rawDir))
        {
            _loggerService.Error("No project loaded!");
            return;
        }

        Directory.CreateDirectory(rawDir);

        IsProcessing = true;
        var progress = 0;
        _progressService.Report(0.1);

        var successful = 0;
        _importExportHelper.ClearFileLookup();

        var failedItems = new List<string>();
        var toBeExported = Items
            .Where(importExportItem => importExportItem.IsChecked ||
                                       (all && (VisibleItemPaths.Count == 0 || VisibleItemPaths.Contains(importExportItem.BaseFile))))
            .Cast<ExportableItemViewModel>()
            .ToList();
        var total = toBeExported.Count;

        if (total == 0)
        {
            IsProcessing = false;
            return;
        }

        await Parallel.ForEachAsync(toBeExported, async (item, _) =>
        {
            if (await ExportSingleAsync(item, modDir, rawDir))
            {
                Interlocked.Increment(ref successful);
            }
            else
            {
                lock (failedItems)
                {
                    failedItems.Add(item.BaseFile);
                }
            }

            Interlocked.Increment(ref progress);
            _progressService.Report(progress / (float)total);
        });

        IsProcessing = false;
        _progressService.IsIndeterminate = false;

        if (successful > 0)
        {
            _notificationService.Success(
                $"{successful}/{total} files have been processed and are available in the Project Explorer's 'raw' section");
            _loggerService.Success(
                $"{successful}/{total} files have been processed and are available in the Project Explorer's 'raw' section");
        }

        if (failedItems.Count > 0)
        {
            var failedItemsErrorString = $"The following items failed:\n{string.Join("\n", failedItems)}";
            _notificationService.Error(failedItemsErrorString);
            _loggerService.Error(failedItemsErrorString);
        }

        _progressService.Completed();
    }

    private async Task<bool> ExportSingleAsync(ExportableItemViewModel item, string modDir, string rawDir)
    {
        var fi = new FileInfo(item.BaseFile);
        if (!fi.Exists)
        {
            return false;
        }

        if (item.Properties is not ExportArgs e)
        {
            throw new NotImplementedException();
        }

        var settings = new GlobalExportArgs().Register(e);
        if (!_importExportHelper.Finalize(settings))
        {
            return false;
        }

        return await _importExportHelper.Export(fi, settings, new DirectoryInfo(modDir), new DirectoryInfo(rawDir));
    }

    protected override async Task LoadFilesAsync()
    {
        var modDir = _projectManager.ActiveProject?.ModDirectory;
        if (string.IsNullOrWhiteSpace(modDir) || !Directory.Exists(modDir))
        {
            Items.Clear();
            HasItems = false;
            ProcessAllCommand.NotifyCanExecuteChanged();
            return;
        }

        var files = Directory.GetFiles(modDir, "*", SearchOption.AllDirectories)
            .Where(ImportExportHelper.CanExportFilepath)
            .ToList();

        if (Enumerable.SequenceEqual(Items.Select(x => x.BaseFile), files))
        {
            HasItems = Items.Any();
            return;
        }

        _progressService.IsIndeterminate = true;

        Items.Clear();
        foreach (var filePath in files)
        {
            if (!Items.Any(x => x.BaseFile.Equals(filePath)))
            {
                var vm = await Task.Run(() => new ExportableItemViewModel(filePath));
                Items.Add(vm);
            }
        }

        ProcessAllCommand.NotifyCanExecuteChanged();
        ProcessSelectedCommand.NotifyCanExecuteChanged();
        _progressService.IsIndeterminate = false;
        HasItems = Items.Any();
    }

    public Task InitCollectionEditor(CallbackArguments args)
    {
        _loggerService.Warning($"Collection editor for {args.PropertyName} is not yet wired in the Avalonia UI.");
        return Task.CompletedTask;
    }
}
