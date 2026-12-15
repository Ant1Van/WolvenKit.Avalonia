using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Exporters;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Common;
using WolvenKit.Common.Extensions;
using WolvenKit.Common.Model;
using WolvenKit.Common.Model.Arguments;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.Core.Services;
using WolvenKit.Modkit.RED4.Opus;
using WolvenKit.RED4.CR2W;

namespace WolvenKit.App.ViewModels.Importers;

public partial class ImportViewModel : AbstractImportExportViewModel
{
    private readonly AppViewModel _appViewModel;
    private readonly ILoggerService _loggerService;
    private readonly IProjectManager _projectManager;
    private readonly IProgressService<double> _progressService;
    private readonly Red4ParserService _parserService;
    private readonly ImportExportHelper _importExportHelper;

    public ImportViewModel(
        AppViewModel appViewModel,
        IAppArchiveManager archiveManager,
        INotificationService notificationService,
        ISettingsManager settingsManager,
        ILoggerService loggerService,
        IProjectManager projectManager,
        IProgressService<double> progressService,
        Red4ParserService parserService,
        ImportExportHelper importExportHelper) : base(archiveManager, notificationService, settingsManager, "Import Tool", "Import Tool")
    {
        _appViewModel = appViewModel;
        _loggerService = loggerService;
        _projectManager = projectManager;
        _progressService = progressService;
        _parserService = parserService;
        _importExportHelper = importExportHelper;

        PropertyChanged += ImportExportViewModel_PropertyChanged;
    }

    #region Commands

    [RelayCommand(CanExecute = nameof(IsAnyFileSelected))]
    private void DefaultSettings()
    {
        foreach (var item in Items.Where(x => x.IsChecked))
        {
            if (item.Properties is not XbmImportArgs)
            {
                continue;
            }

            item.SetProperties(ImportableItemViewModel.LoadXbmDefaultSettings(item.BaseFile));
            _loggerService?.Info($"Loaded settings for \"{item.Name}\": Parsed filename");
        }
    }

    [RelayCommand(CanExecute = nameof(IsAnyFileSelected))]
    private void ImportSettings()
    {
        foreach (var item in Items.Where(x => x.IsChecked))
        {
            if (item.Properties is not XbmImportArgs)
            {
                continue;
            }

            if (ImportableItemViewModel.TryLoadXbmSettingsFromGame(item.BaseFile, _archiveManager, _projectManager, _parserService, out var args))
            {
                item.SetProperties(args);
                _loggerService?.Info($"Loaded settings for \"{item.Name}\": Parsed game file");
            }
            else
            {
                item.SetProperties(ImportableItemViewModel.LoadXbmDefaultSettings(item.BaseFile));
                _loggerService?.Warning($"Could not load settings for \"{item.Name}\" from game");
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

        Directory.CreateDirectory(modDir);

        IsProcessing = true;
        var progress = 0;
        _progressService.Report(0.1);

        var importItems = Items
            .Where(x => x.IsChecked || (all && (VisibleItemPaths.Count == 0 || VisibleItemPaths.Contains(x.BaseFile))))
            .Where(x => !x.Extension.Equals(nameof(ERawFileFormat.wav), StringComparison.OrdinalIgnoreCase))
            .Cast<ImportableItemViewModel>()
            .ToList();

        var importGroups = importItems
            .GroupBy(x => x.Extension.ToLowerInvariant())
            .OrderBy(x => x.Key)
            .ToDictionary(
                x => x.Key,
                x => x.OrderBy(GetImportExportProcessingOrder).ToList()
            );

        var total = importItems.Count;
        var successful = 0;
        var failedItems = new List<string>();

        foreach (var importGroup in importGroups)
        {
            await Parallel.ForEachAsync(importGroup.Value, async (item, _) =>
            {
                if (await ImportSingleAsync(item, rawDir, modDir))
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
                _progressService.Report(progress / (float)Math.Max(1, total));
            });
        }

        var wavItems = Items
            .Where(x => x.IsChecked || (all && (VisibleItemPaths.Count == 0 || VisibleItemPaths.Contains(x.BaseFile))))
            .Where(x => x.Extension.Equals(nameof(ERawFileFormat.wav), StringComparison.OrdinalIgnoreCase))
            .Select(x => x.BaseFile)
            .ToList();
        if (wavItems.Count > 0)
        {
            await Task.Run(() => OpusTools.ImportWavs(_archiveManager, wavItems, new DirectoryInfo(rawDir), new DirectoryInfo(modDir)));
        }

        IsProcessing = false;
        _progressService.IsIndeterminate = false;

        if (successful > 0)
        {
            _notificationService.Success(
                $"{successful}/{total} files have been processed and are available in the Project Explorer's 'archive' section");
            _loggerService.Success(
                $"{successful}/{total} files have been processed and are available in the Project Explorer's 'archive' section");
        }

        if (failedItems.Count > 0)
        {
            var failedItemsErrorString = $"The following items failed:\n{string.Join("\n", failedItems)}";
            _notificationService.Error(failedItemsErrorString);
            _loggerService.Error(failedItemsErrorString);
            if (failedItems.Any(s => s.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase)))
            {
                _loggerService.Error("You can try exporting them without material or garment support, or use the experimental exporter.");
            }
        }

        _progressService.Completed();
    }

    private async Task<bool> ImportSingleAsync(ImportableItemViewModel item, string rawDirPath, string modDirPath)
    {
        var fi = new FileInfo(item.BaseFile);
        if (!fi.Exists)
        {
            return false;
        }

        if (item.Properties is not ImportArgs prop)
        {
            throw new ArgumentException("incorrect type, expected ImportArgs", nameof(item));
        }

        var settings = new GlobalImportArgs().Register(prop);
        if (!_importExportHelper.Finalize(prop, settings))
        {
            return false;
        }

        var rawDir = new DirectoryInfo(rawDirPath);
        var redrelative = new RedRelativePath(rawDir, fi.GetRelativePath(rawDir));

        try
        {
            return await _importExportHelper.Import(redrelative, settings, new DirectoryInfo(modDirPath));
        }
        catch (Exception e)
        {
            _loggerService.Error($"Could not import {item.Name}");
            _loggerService.Error(e);
        }

        return false;
    }

    private static int GetImportExportProcessingOrder(ImportableItemViewModel item)
    {
        if (item.Properties is GltfImportArgs args)
        {
            return args.ImportFormat switch
            {
                GltfImportAsFormat.Mesh => 0,
                GltfImportAsFormat.Rig => 0,
                GltfImportAsFormat.Anims => 0,
                GltfImportAsFormat.PhysicalScene => 0,
                GltfImportAsFormat.MeshWithRig => 1,
                GltfImportAsFormat.Morphtarget => 1,
                _ => 2,
            };
        }
        return 100;
    }

    protected override async Task LoadFilesAsync()
    {
        var rawDir = _projectManager.ActiveProject?.RawDirectory;
        if (string.IsNullOrWhiteSpace(rawDir) || !Directory.Exists(rawDir))
        {
            Items.Clear();
            ProcessAllCommand.NotifyCanExecuteChanged();
            return;
        }

        var files = Directory.GetFiles(rawDir, "*", SearchOption.AllDirectories)
            .Where(ImportExportHelper.CanImportFilepath)
            .ToList();

        if (Enumerable.SequenceEqual(Items.Select(x => x.BaseFile), files))
        {
            return;
        }

        _progressService.IsIndeterminate = true;

        Items.Clear();
        foreach (var filePath in files)
        {
            try
            {
                if (!Items.Any(x => x.BaseFile.Equals(filePath)))
                {
                    var vm = await Task.Run(() =>
                        new ImportableItemViewModel(filePath, _archiveManager, _projectManager, _parserService));
                    Items.Add(vm);
                }
            }
            catch
            {
                _loggerService.Error($"Skipping {filePath} (failed to read)");
            }
        }

        ProcessAllCommand.NotifyCanExecuteChanged();
        ProcessSelectedCommand.NotifyCanExecuteChanged();
        _progressService.IsIndeterminate = false;
    }

    public Task InitCollectionEditor(CallbackArguments args)
    {
        _loggerService.Warning($"Collection editor for {args.PropertyName} is not yet wired in the Avalonia UI.");
        return Task.CompletedTask;
    }
}
