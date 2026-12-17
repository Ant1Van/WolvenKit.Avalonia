using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Splat;
using WolvenKit.App;
using WolvenKit.App.Helpers;
using WolvenKit.App.Interaction;
using WolvenKit.App.Interaction.Options;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Scripting;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.App.ViewModels.Tools.EditorDifficultyLevel;
using WolvenKit.Common;
using WolvenKit.Common.Services;
using WolvenKit.Core.Exceptions;
using WolvenKit.Core.Interfaces;
using WolvenKit.Core.Services;
using WolvenKit.RED4.Types;

namespace WolvenKit.Desktop.Views.Documents;

public partial class RedDocumentViewMenuBar : UserControl
{
    private readonly AppScriptService? _scriptService;
    private readonly ISettingsManager? _settingsManager;
    private readonly IProjectManager? _projectManager;
    private readonly ILoggerService? _loggerService;
    private readonly INotificationService? _notificationService;
    private readonly IAppArchiveManager? _archiveManager;
    private readonly IModifierViewStateService? _modifierStateService;
    private readonly IProgressService<double>? _progressService;
    private readonly DocumentTools? _documentTools;
    private readonly ICvmTools? _cvmTools;
    private readonly Cr2WTools? _cr2WTools;

    private RedDocumentTabViewModel? _currentTab;
    private ScriptFileViewModel? _fileValidationScript;
    private bool _isRunningValidation;

    public RedDocumentViewToolbarModel? ViewModel { get; private set; }

    public RedDocumentViewMenuBar()
    {
        InitializeComponent();

        _scriptService = Locator.Current.GetService<AppScriptService>();
        _settingsManager = Locator.Current.GetService<ISettingsManager>();
        _projectManager = Locator.Current.GetService<IProjectManager>();
        _loggerService = Locator.Current.GetService<ILoggerService>();
        _notificationService = Locator.Current.GetService<INotificationService>();
        _archiveManager = Locator.Current.GetService<IAppArchiveManager>();
        _modifierStateService = Locator.Current.GetService<IModifierViewStateService>();
        _progressService = Locator.Current.GetService<IProgressService<double>>();
        _documentTools = Locator.Current.GetService<DocumentTools>();
        _cvmTools = Locator.Current.GetService<ICvmTools>();
        _cr2WTools = Locator.Current.GetService<Cr2WTools>();

        var cruidService = Locator.Current.GetService<CRUIDService>();
        var lipsyncTools = Locator.Current.GetService<SceneLipsyncTools>();

        if (_settingsManager is not null
            && _modifierStateService is not null
            && _projectManager is not null
            && _documentTools is not null
            && cruidService is not null
            && _cvmTools is not null
            && _loggerService is not null
            && _notificationService is not null
            && _archiveManager is not null
            && lipsyncTools is not null)
        {
            ViewModel = new RedDocumentViewToolbarModel(
                _settingsManager,
                _modifierStateService,
                _projectManager,
                _documentTools,
                cruidService,
                _cvmTools,
                _loggerService,
                _notificationService,
                _archiveManager,
                lipsyncTools);

            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            _modifierStateService.ModifierStateChanged += OnModifierStateChanged;
        }

        LoadValidationScript();
        RefreshMenuState();
    }

    public RedDocumentTabViewModel? CurrentTab
    {
        get => _currentTab;
        set
        {
            _currentTab = value;
            ViewModel?.SetCurrentTab(value);
            ViewModel?.RefreshMenuVisibility(true);
            RefreshMenuState();
        }
    }

    public void FocusSearchBar()
    {
        SearchBar.Focus();
        SearchBar.SelectAll();
    }

    private void LoadValidationScript()
    {
        if (_scriptService is null || _settingsManager is null)
        {
            return;
        }

        _fileValidationScript = _scriptService.GetScripts(ISettingsManager.GetWScriptDir())
            .Where(s => s.Name == "run_FileValidation_on_active_tab")
            .Select(s => new ScriptFileViewModel(_settingsManager, ScriptSource.User, s))
            .FirstOrDefault();

        var systemScriptsDir = Path.Combine(AppContext.BaseDirectory, "Resources", "Scripts");
        if (_fileValidationScript is null && Directory.Exists(systemScriptsDir))
        {
            _fileValidationScript = _scriptService.GetScripts(systemScriptsDir)
                .Where(s => s.Name == "run_FileValidation_on_active_tab")
                .Select(s => new ScriptFileViewModel(_settingsManager, ScriptSource.System, s))
                .FirstOrDefault();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(RefreshMenuState);
    }

    private void OnModifierStateChanged()
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(RefreshMenuState);
    }

    private void OnSubmenuOpened(object? sender, RoutedEventArgs e)
    {
        _modifierStateService?.RefreshModifierStates();
        ViewModel?.RefreshMenuVisibility();
        RefreshMenuState();
    }

    public void RefreshMenuState()
    {
        var vm = ViewModel;
        if (vm is null)
        {
            return;
        }

        // Editor mode color indicator (Easy=Cyan, Default=Yellow, Advanced=Red)
        var editorColor = vm.EditorLevel switch
        {
            EditorDifficultyLevel.Easy => Brush.Parse("#52F1FF"),
            EditorDifficultyLevel.Advanced => Brush.Parse("#DF2935"),
            _ => Brush.Parse("#FFEA0A"),
        };
        EditorModeMenuItem.Foreground = editorColor;
        EditorModeIcon.Foreground = editorColor;

        var contentType = vm.ContentType;
        var isMesh = contentType == RedDocumentItemType.Mesh;
        var isApp = contentType == RedDocumentItemType.App;
        var isEnt = contentType == RedDocumentItemType.Ent;
        var isJson = contentType == RedDocumentItemType.Json;
        var isMi = contentType == RedDocumentItemType.Mi;
        var isMlsetup = contentType == RedDocumentItemType.Mlsetup;
        var isScene = contentType == RedDocumentItemType.Scene;
        var isPhysmatlib = contentType == RedDocumentItemType.Physmatlib;
        var isShift = vm.IsShiftKeyDown;

        // Top-level visibility
        MaterialsMenuItem.IsVisible = isMesh || isMi || isMlsetup;
        CleanUpMenuItem.IsVisible = isMesh || isJson || isApp;
        ArchiveXlMenuItem.IsVisible = isMesh;
        AppearancesMenuItem.IsVisible = isApp || isEnt;
        AppearancesMenuItem.Header = isEnt ? "Components" : "Appearances";
        SceneMenuItem.IsVisible = isScene;
        GenerateCruidMenuItem.IsVisible = vm.GenerateNewCruidCommand.CanExecute(null);
        RegenerateIdsMenuItem.IsVisible = isPhysmatlib;

        // Materials items
        CopyMaterialsFromMeshItem.IsVisible = vm.CopyMaterialFromMeshCommand.CanExecute(null);
        CopyMaterialsToMeshesItem.IsVisible = vm.CopyMaterialToMeshesCommand.CanExecute(null);
        ScrollToMaterialItem.IsVisible = vm.ScrollToMaterialCommand.CanExecute(null);
        ToggleEnableMaskItem.IsVisible = vm.ToggleEnableMaskCommand.CanExecute(null);
        ToggleLocalInstanceItem.IsVisible = vm.ToggleLocalInstanceCommand.CanExecute(null);
        AddDependenciesItem.IsVisible = isMesh && vm.AddDependenciesCommand.CanExecute(null);
        AddDependenciesFullItem.IsVisible = isMesh && vm.AddDependenciesFullCommand.CanExecute(null);
        GenerateMissingMaterialsItem.IsVisible = vm.GenerateMissingMaterialsCommand.CanExecute(null);
        FlattenMiChainItem.IsVisible = vm.FlattenMiChainCommand.CanExecute(null);
        ConvertFromPreloadItem.IsVisible = isMesh && vm.ConvertFromPreloadMaterialsCommand.CanExecute(null);
        ConvertToPreloadItem.IsVisible = isMesh && vm.ConvertToPreloadMaterialsCommand.CanExecute(null);
        PreloadSubmenuItem.IsVisible = ConvertFromPreloadItem.IsVisible || ConvertToPreloadItem.IsVisible;

        // Clean up items
        DeleteUnusedAnimComponentsItem.IsVisible = isApp && vm.DeleteUnusedAnimationComponentsCommand.CanExecute(null);
        FindUnusedAppDepsItem.IsVisible = isApp;
        DeleteUnusedMaterialsItem.IsVisible = isMesh && !isShift;
        ClearAllMaterialsItem.IsVisible = isMesh && isShift;
        AdjustSubmeshCountItem.IsVisible = isMesh && vm.AdjustSubmeshCountCommand.CanExecute(null);
        CleanUpMeshSeparator.IsVisible = isMesh;
        ClearChunkMaterialsItem.IsVisible = isMesh && vm.ClearChunkMaterialsCommand.CanExecute(null);
        DeleteChunkByIndexItem.IsVisible = isMesh && vm.DeleteChunkByIndexCommand.CanExecute(null);
        DeleteDuplicateEntriesItem.IsVisible = isJson && vm.DeleteDuplicateEntriesCommand.CanExecute(null);

        // ArchiveXL items
        ClearChunkMaterialsAxlItem.IsVisible = isMesh && vm.ClearChunkMaterialsCommand.CanExecute(null);
        SelectTemplateAppearanceItem.IsVisible = isMesh && vm.SelectTemplateAppearanceCommand.CanExecute(null);

        // Appearances / Components items
        RegenerateAllCruidsItem.IsVisible = vm.RegenerateAllCRUIDsCommand.CanExecute(null);
        RegenerateVisualControllersItem.IsVisible = isApp;
        RegenerateResolvedDepsItem.IsVisible = isApp || isEnt;
        AppDeleteSubmenuItem.IsVisible = isApp;
        ConnectToEntItem.IsVisible = isApp;
        ForceLodZeroItem.IsVisible = vm.ForceLodLevelZeroCommand.CanExecute(null);
    }

    private void OnEditorModeClick_Easy(object? sender, RoutedEventArgs e) => SetEditorLevel(EditorDifficultyLevel.Easy);
    private void OnEditorModeClick_Default(object? sender, RoutedEventArgs e) => SetEditorLevel(EditorDifficultyLevel.Default);
    private void OnEditorModeClick_Advanced(object? sender, RoutedEventArgs e) => SetEditorLevel(EditorDifficultyLevel.Advanced);

    private void SetEditorLevel(EditorDifficultyLevel level)
    {
        if (_settingsManager is not null)
        {
            _settingsManager.DefaultEditorDifficultyLevel = level;
        }

        ViewModel?.SetEditorLevel(level);
        RefreshMenuState();
    }

    private void OnScrollToMaterialClick(object? sender, RoutedEventArgs e) => ViewModel?.ScrollToMaterialCommand.Execute(null);
    private void OnToggleEnableMaskClick(object? sender, RoutedEventArgs e) => ViewModel?.ToggleEnableMaskCommand.Execute(null);
    private void OnToggleLocalInstanceClick(object? sender, RoutedEventArgs e) => ViewModel?.ToggleLocalInstanceCommand.Execute(null);
    private void OnAddDependenciesClick(object? sender, RoutedEventArgs e) => ViewModel?.AddDependenciesCommand.Execute(null);
    private void OnAddDependenciesFullClick(object? sender, RoutedEventArgs e) => ViewModel?.AddDependenciesFullCommand.Execute(null);
    private void OnFlattenMiChainClick(object? sender, RoutedEventArgs e) => ViewModel?.FlattenMiChainCommand.Execute(null);
    private void OnConvertFromPreloadClick(object? sender, RoutedEventArgs e) => ViewModel?.ConvertFromPreloadMaterialsCommand.Execute(null);
    private void OnConvertToPreloadClick(object? sender, RoutedEventArgs e) => ViewModel?.ConvertToPreloadMaterialsCommand.Execute(null);
    private void OnDeleteUnusedMaterialsClick(object? sender, RoutedEventArgs e) => ViewModel?.DeleteUnusedMaterialsCommand.Execute(null);
    private void OnClearAllMaterialsClick(object? sender, RoutedEventArgs e) => ViewModel?.ClearMaterialsCommand.Execute(null);
    private void OnAdjustSubmeshCountClick(object? sender, RoutedEventArgs e) => ViewModel?.AdjustSubmeshCountCommand.Execute(null);
    private void OnClearChunkMaterialsClick(object? sender, RoutedEventArgs e) => ViewModel?.ClearChunkMaterialsCommand.Execute(null);
    private void OnDeleteChunkByIndexClick(object? sender, RoutedEventArgs e) => ViewModel?.DeleteChunkByIndexCommand.Execute(null);
    private void OnDeleteDuplicateEntriesClick(object? sender, RoutedEventArgs e) => ViewModel?.DeleteDuplicateEntriesCommand.Execute(null);
    private void OnSelectTemplateAppearanceClick(object? sender, RoutedEventArgs e) => ViewModel?.SelectTemplateAppearanceCommand.Execute(null);
    private void OnRegenerateAllCruidsClick(object? sender, RoutedEventArgs e) => ViewModel?.RegenerateAllCRUIDsCommand.Execute(null);
    private void OnRegenerateVisualControllersClick(object? sender, RoutedEventArgs e) => ViewModel?.RegenerateVisualControllersCommand.Execute(null);
    private void OnRegenerateResolvedDepsClick(object? sender, RoutedEventArgs e) => ViewModel?.RegenerateResolvedDependenciesCommand.Execute(null);
    private void OnForceLodZeroClick(object? sender, RoutedEventArgs e) => ViewModel?.ForceLodLevelZeroCommand.Execute(null);
    private void OnGenerateLipsyncAnimSetsClick(object? sender, RoutedEventArgs e) => ViewModel?.GenerateLipsyncAnimSetsCommand.Execute(null);
    private void OnGenerateNewCruidClick(object? sender, RoutedEventArgs e) => ViewModel?.GenerateNewCruidCommand.Execute(null);
    private void OnRegenerateIdsClick(object? sender, RoutedEventArgs e) => ViewModel?.RegenerateIdsCommand.Execute(null);

    private async void OnGenerateMissingMaterialsClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel?.RootChunk is not { } cvm || _cvmTools is null)
        {
            return;
        }

        var baseMaterial = await Interactions.ShowInputBoxAsync(
            "Generate missing materials — enter base material depot path (leave empty for default):",
            "");
        if (baseMaterial is null)
        {
            return;
        }

        _cvmTools.GenerateMissingMaterials(cvm, baseMaterial, isLocal: true, resolveSubstitutions: true);
        cvm.Tab?.Parent.SetIsDirty(true);
    }

    private void OnCopyMaterialsFromMeshClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel?.CurrentTab?.Parent.IsDirty == true)
        {
            Interactions.ShowMessageBox("This will reload your file. Press Ctrl+S to save now.", "Save your file!");
            return;
        }

        if (ViewModel?.FilePath is not { } currentPath
            || ViewModel.RootChunk is not { ResolvedData: CMesh }
            || _documentTools is null
            || _projectManager?.ActiveProject is not { } project)
        {
            return;
        }

        var otherMeshFiles = _documentTools.CollectProjectFiles(".mesh")
            .Where(f => !currentPath.EndsWith(f, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var filterDefault = Path.GetDirectoryName(project.GetRelativePath(currentPath)) ?? string.Empty;
        if (Interactions.ShowCopyMeshAppearancesDialogue((otherMeshFiles, filterDefault)) is not { } dialog)
        {
            return;
        }

        var selected = dialog.GetAllSelectedOptions();
        if (selected.Count == 0)
        {
            return;
        }

        var isDirty = selected
            .Select((src, idx) => (src, idx))
            .Aggregate(false, (acc, item) =>
                _documentTools.CopyMeshMaterials(item.src, currentPath, dialog.IsAppend || item.idx > 0) || acc);

        if (isDirty)
        {
            ViewModel.CurrentTab?.Parent.Reload(true);
        }
    }

    private void OnCopyMaterialsToMeshesClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel?.FilePath is not { } currentPath || _documentTools is null || _projectManager?.ActiveProject is not { } project)
        {
            return;
        }

        var otherMeshFiles = _documentTools.CollectProjectFiles(".mesh")
            .Where(f => !currentPath.EndsWith(f, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var filterDefault = Path.GetDirectoryName(project.GetRelativePath(currentPath)) ?? string.Empty;
        if (Interactions.ShowCopyMeshAppearancesDialogue((otherMeshFiles, filterDefault)) is not { } dialog)
        {
            return;
        }

        foreach (var target in dialog.GetAllSelectedOptions())
        {
            _documentTools.CopyMeshMaterials(currentPath, target, dialog.IsAppend);
        }

        _loggerService?.Success("Finished copying mesh materials.");
    }

    private void OnDeleteUnusedAnimationComponentsClick(object? sender, RoutedEventArgs e)
    {
        if (CurrentTab?.FilePath is not { } filePath || _projectManager?.ActiveProject is null || _cr2WTools is null)
        {
            return;
        }

        if (!AppFileHelper.DeleteUnusedAnimComponents(_cr2WTools, _projectManager.ActiveProject, [filePath]).Any())
        {
            return;
        }

        _currentTab?.Parent.Reload(false);
    }

    private async void OnFindUnusedAppDependenciesClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_projectManager?.ActiveProject is not { } project
                || _progressService is null
                || _loggerService is null
                || CurrentTab?.FilePath is not { } currentFile
                || !File.Exists(currentFile))
            {
                return;
            }

            var relativePath = project.GetRelativePath(currentFile);
            _loggerService.Info("Reading references from .app file...");
            var refs = await project.GetAllReferencesAsync(_progressService, _loggerService, [relativePath]);
            if (!refs.TryGetValue(relativePath, out var usedPaths))
            {
                return;
            }

            string[] exts = [".mesh", ".rig", ".animgraph", ".effect", ".facialsetup", ".morphtarget"];
            var unused = project.ModFiles
                .Where(f => exts.Contains(Path.GetExtension(f)) && !usedPaths.Contains(f))
                .ToList();

            if (unused.Count == 0)
            {
                _loggerService.Success("No unused files in project!");
                return;
            }

            Interactions.ShowDictionaryAsCopyableList(new ShowDictAsCopyableListDialogOptions(
                "Unused files in project",
                "The following files seem to be unused in your project",
                new Dictionary<string, List<string>> { { relativePath, unused } },
                true));
        }
        catch (Exception ex)
        {
            _loggerService?.Error($"Failed to find unused project files: {ex.Message}");
        }
    }

    private void ClearAppearancePropertyChild(string propertyName)
    {
        if (ViewModel?.RootChunk?.ResolvedData is not appearanceAppearanceResource
            || ViewModel.RootChunk.GetPropertyChild("appearances") is not { } appearances)
        {
            return;
        }

        appearances.CalculateProperties();
        var count = 0;
        foreach (var appearance in appearances.TVProperties)
        {
            appearance.CalculateProperties();
            if (appearance.GetPropertyChild(propertyName) is not { } child)
            {
                continue;
            }

            child.CalculateProperties();
            if (child.TVProperties.Count == 0)
            {
                continue;
            }

            child.ClearChildren();
            child.RecalculateProperties();
            count++;
        }

        if (count == 0)
        {
            _loggerService?.Success($"No '{propertyName}' in your .app file!");
            return;
        }

        appearances.RecalculateProperties();
        _loggerService?.Success($"Cleared '{propertyName}' in {count} appearances");
        _currentTab?.Parent.SetIsDirty(true);
    }

    private void OnClearPartsOverridesClick(object? sender, RoutedEventArgs e) => ClearAppearancePropertyChild("partsOverrides");
    private void OnClearPartsValuesClick(object? sender, RoutedEventArgs e) => ClearAppearancePropertyChild("partsValues");

    private async void OnConnectToEntFileClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_projectManager?.ActiveProject is not Cp77Project activeProject
                || ViewModel?.RootChunk is not { ResolvedData: appearanceAppearanceResource } rootChunk
                || _documentTools is null
                || _archiveManager is null
                || string.IsNullOrEmpty(rootChunk.Tab?.FilePath))
            {
                return;
            }

            var entFilePath = await Interactions.ShowInputBoxAsync("Enter .ent file path", "");
            if (string.IsNullOrEmpty(entFilePath))
            {
                return;
            }

            if (_archiveManager.GetGameFile(entFilePath, false, false) is not null)
            {
                throw new WolvenKitException(0x3001, "Don't overwrite base game files! Use ArchiveXL resource patching instead!");
            }

            if (!Path.IsPathRooted(entFilePath))
            {
                entFilePath = Path.Combine(activeProject.ModDirectory, entFilePath);
            }

            var appFilePath = rootChunk.Tab.FilePath;
            if (!Path.IsPathRooted(appFilePath))
            {
                appFilePath = Path.Combine(activeProject.ModDirectory, appFilePath);
            }

            _documentTools.ConnectAppToEntFile(appFilePath, entFilePath);
        }
        catch (Exception err)
        {
            _loggerService?.Error($"Failed to connect .app to .ent file: {err.Message}");
        }
    }

    private async void OnFileValidationClick(object? sender, RoutedEventArgs e)
    {
        if (_isRunningValidation || _scriptService is null)
        {
            return;
        }

        if (_fileValidationScript is null || !File.Exists(_fileValidationScript.Path))
        {
            _loggerService?.Warning("File validation script 'run_FileValidation_on_active_tab' not found in Scripts directory.");
            return;
        }

        _isRunningValidation = true;
        try
        {
            _loggerService?.Info("Running file validation, please wait...");
            var code = await File.ReadAllTextAsync(_fileValidationScript.Path);
            await _scriptService.ExecuteAsync(code);
            _loggerService?.Success("File validation complete!");
        }
        catch (Exception ex)
        {
            _loggerService?.Error($"Error while running file validation: {ex.Message}");
        }
        finally
        {
            _isRunningValidation = false;
        }
    }

    private async void OnFindBrokenReferencesClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_projectManager?.ActiveProject is not { } project
                || _progressService is null
                || _loggerService is null
                || _archiveManager is null
                || CurrentTab?.FilePath is not { } s
                || !File.Exists(s))
            {
                return;
            }

            _loggerService.Info("Scanning file for broken references...");
            var allRefs = await project.GetAllReferencesAsync(_progressService, _loggerService, [project.GetRelativePath(s)]);
            var broken = await project.ScanForBrokenReferencePathsAsync(_archiveManager, _loggerService, _progressService, allRefs);
            if (broken.Count == 0)
            {
                _loggerService.Success("No broken references found!");
                return;
            }

            Interactions.ShowDictionaryAsCopyableList(new ShowDictAsCopyableListDialogOptions(
                "Broken references",
                $"The following {broken.Count} files hold broken references:",
                broken,
                true));
        }
        catch (Exception ex)
        {
            _loggerService?.Error($"Error while scanning for broken references: {ex.Message}");
        }
        finally
        {
            if (_progressService is not null)
            {
                _progressService.IsIndeterminate = false;
            }
        }
    }

    private void SearchBar_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ViewModel?.OnSearchChanged(SearchBar.Text ?? string.Empty);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            SearchBar.Text = string.Empty;
            ViewModel?.OnSearchChanged(string.Empty);
            e.Handled = true;
        }
    }

    private void SearchBar_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        var text = SearchBar.Text ?? string.Empty;
        ClearSearchButton.IsVisible = !string.IsNullOrEmpty(text);
        if (string.IsNullOrEmpty(text))
        {
            ViewModel?.OnSearchChanged(string.Empty);
        }
    }

    private void SearchBar_OnClearClick(object? sender, RoutedEventArgs e)
    {
        SearchBar.Text = string.Empty;
        ViewModel?.OnSearchChanged(string.Empty);
    }
}
