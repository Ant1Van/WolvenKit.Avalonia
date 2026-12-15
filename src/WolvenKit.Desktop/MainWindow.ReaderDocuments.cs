using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Splat;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Application;
using WolvenKit.Common;
using WolvenKit.Contracts;
using WolvenKit.Core.Services;
using WolvenKit.RED4.Archive;

namespace WolvenKit.Desktop;

public partial class MainWindow
{
    private readonly Dictionary<RedDocumentViewModel, WorkspaceResource> readerDocumentSources = [];
    private AppViewModel? readerShell;
    private IArchiveManager? readerArchives;
    private RedDocumentViewModel? activeReaderDocument;
    private bool selectingReaderDocument;
    private bool openingReaderDocument;

    private void ConnectReaderDocuments(AppViewModel? shell, IArchiveManager? archives, IModifierViewStateService? modifiers)
    {
        if (shell is null || archives is null)
            return;

        readerShell = shell;
        readerArchives = archives;
        ReaderDocumentList.ItemsSource = shell.DockedViews;
        shell.PropertyChanged += ReaderShellChanged;

        AddHandler(KeyDownEvent, (_, e) =>
        {
            modifiers?.OnKeystateChanged(e);
            var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            if (e.Key == Key.S && (e.KeyModifiers & primary) != 0 && activeReaderDocument is not null)
            {
                if ((e.KeyModifiers & KeyModifiers.Shift) != 0)
                {
                    e.Handled = true;
                    _ = SaveActiveDocumentAsAsync();
                }
                else if (!activeReaderDocument.IsReadOnly)
                {
                    e.Handled = true;
                    _ = SaveActiveDocumentAsync();
                }
            }
        }, RoutingStrategies.Tunnel);

        if (modifiers is not null)
        {
            AddHandler(KeyUpEvent, (_, e) => modifiers.OnKeystateChanged(e), RoutingStrategies.Tunnel);
        }

        if (Splat.Locator.Current.GetService<WolvenKit.App.ViewModels.Tools.TweakBrowserViewModel>() is { } tweakVm)
        {
            TweakBrowserHost.Connect(
                tweakVm,
                () => viewModel.InstallationRoot,
                () => viewModel.ProjectRootPath,
                viewModel.ReportStatus,
                viewModel.ReportError,
                () => viewModel.ProjectExplorer.Refresh());
        }
        if (Splat.Locator.Current.GetService<WolvenKit.App.ViewModels.Tools.LocKeyBrowserViewModel>() is { } locKeyVm)
        {
            LocKeyBrowserHost.Connect(locKeyVm, viewModel.ReportStatus);
        }
        if (Splat.Locator.Current.GetService<WolvenKit.App.ViewModels.Tools.LogViewModel>() is { } logVm)
        {
            LogToolHost.Connect(logVm);
        }
        if (Splat.Locator.Current.GetService<WolvenKit.App.ViewModels.Exporters.ExportViewModel>() is { } exportVm)
        {
            ExportToolHost.Connect(exportVm, viewModel.ReportStatus, viewModel.ReportError, () => viewModel.ProjectExplorer.Refresh());
        }
        if (Splat.Locator.Current.GetService<WolvenKit.App.ViewModels.Importers.ImportViewModel>() is { } importVm)
        {
            ImportToolHost.Connect(importVm, viewModel.ReportStatus, viewModel.ReportError, () => viewModel.ProjectExplorer.Refresh());
        }
        if (Splat.Locator.Current.GetService<WolvenKit.App.Services.AppScriptService>() is { } appScriptService)
        {
            appScriptService.SetAppViewModel(shell);
            shell.FileOpenRequested += path => _ = OpenProjectFileAsync(path);
            if (Splat.Locator.Current.GetService<WolvenKit.App.ViewModels.Dialogs.ScriptManagerViewModel>() is { } scriptManagerVm)
            {
                ScriptManagerHost.Connect(scriptManagerVm, appScriptService, viewModel.ReportStatus, viewModel.ReportError, () => viewModel.ProjectExplorer.Refresh());
            }
        }
    }

    private async void OpenSettings(object? sender, RoutedEventArgs e)
    {
        if (readerSettings is null) return;
        var locKeyService = Splat.Locator.Current.GetService<WolvenKit.Common.Services.ILocKeyService>();
        if (locKeyService is null) return;
        var dialog = new SettingsDialog(readerSettings, locKeyService);
        await dialog.ShowDialog(this);
        viewModel.ReportStatus("Settings saved.");
    }

    private async Task OpenProjectFileAsync(string fullPath)
    {
        if (readerShell is not { } shell || openingReaderDocument)
            return;

        if (!IsBinaryCr2wFile(fullPath))
        {
            OpenWithDefaultApp(fullPath);
            return;
        }

        openingReaderDocument = true;
        try
        {
            var document = await shell.OpenLocalFileAsync(fullPath);
            if (document is null)
            {
                OpenWithDefaultApp(fullPath);
                return;
            }
            viewModel.ReportStatus($"Opened for editing: {Path.GetFileName(fullPath)}");
        }
        catch (Exception error)
        {
            viewModel.ReportError(error.Message);
        }
        finally
        {
            openingReaderDocument = false;
        }
    }

    private static bool IsBinaryCr2wFile(string fullPath)
    {
        try
        {
            Span<byte> magic = stackalloc byte[4];
            using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return fs.Read(magic) == 4 &&
                magic[0] == (byte)'C' && magic[1] == (byte)'R' &&
                magic[2] == (byte)'2' && magic[3] == (byte)'W';
        }
        catch
        {
            return false;
        }
    }

    private void OpenWithDefaultApp(string fullPath)
    {
        try
        {
            if (OperatingSystem.IsMacOS())
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("open", $"\"{fullPath}\"") { UseShellExecute = false });
            else if (OperatingSystem.IsWindows())
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(fullPath) { UseShellExecute = true });
            else
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("xdg-open", $"\"{fullPath}\"") { UseShellExecute = false });
            viewModel.ReportStatus($"Opened in default application: {Path.GetFileName(fullPath)}");
        }
        catch (Exception error)
        {
            viewModel.ReportError($"Could not open '{Path.GetFileName(fullPath)}' in default application: {error.Message}");
        }
    }

    private async Task AddReaderResourceToModAsync(WorkspaceResource selection)
    {
        if (readerArchives is not { } manager)
            return;
        if (!viewModel.HasProject || viewModel.ProjectModDirectory is not { } modDir)
        {
            viewModel.ReportError("Open or create a project before adding a resource to the mod.");
            return;
        }
        var archive = manager.Archives.Lookup(selection.Archive.Path);
        if (!archive.HasValue || !archive.Value.Files.TryGetValue(selection.Entry.Hash, out var file))
        {
            viewModel.ReportError($"Could not locate {selection.Entry.Name} in {selection.Archive.Name}.");
            return;
        }
        try
        {
            var relative = selection.Entry.Name.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)
                .TrimStart(Path.DirectorySeparatorChar);
            var destination = Path.GetFullPath(Path.Combine(modDir, relative));
            var rootWithSep = Path.GetFullPath(modDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!destination.StartsWith(rootWithSep, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                viewModel.ReportError($"Invalid depot path for extraction: {selection.Entry.Name}");
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await using (var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await file.ExtractAsync(output);
            }
            viewModel.ProjectExplorer.Refresh();
            viewModel.ReportStatus($"Added to mod: {selection.Entry.Name}");
        }
        catch (Exception error)
        {
            viewModel.ReportError($"Failed to add {selection.Entry.Name} to mod: {error.Message}");
        }
    }

    private async Task OpenReaderDocumentAsync(WorkspaceResource selection)
    {
        if (readerShell is not { } shell || readerArchives is not { } manager || openingReaderDocument)
            return;

        openingReaderDocument = true;
        try
        {
            var path = selection.Archive.Path;
            var archive = manager.Archives.Lookup(path);
            if (!archive.HasValue || !archive.Value.Files.TryGetValue(selection.Entry.Hash, out var file) || file is not FileEntry entry)
            {
                viewModel.ReportError($"Could not locate {selection.Entry.Name} in {selection.Archive.Name}.");
                return;
            }

            var previous = shell.ActiveDocument;
            await shell.OpenRedFileCommand.ExecuteAsync(entry);
            if (shell.ActiveDocument is not RedDocumentViewModel document || ReferenceEquals(document, previous))
            {
                viewModel.ReportError($"Could not read CR2W data for {selection.Entry.Name}.");
                return;
            }

            readerDocumentSources.Add(document, selection);
            viewModel.RecordReaderType(selection.Key, document.Cr2wFile.RootChunk.GetType().Name);
            viewModel.SelectReaderDocumentSource(selection);
            viewModel.ReportStatus("Document opened read-only.");
        }
        catch (Exception error)
        {
            viewModel.ReportError(error.Message);
        }
        finally
        {
            openingReaderDocument = false;
        }
    }

    private void ReaderShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppViewModel.ActiveDocument))
            ShowReaderDocument(readerShell?.ActiveDocument as RedDocumentViewModel);
    }

    private void ShowReaderDocument(RedDocumentViewModel? document)
    {
        if (activeReaderDocument is not null)
            activeReaderDocument.PropertyChanged -= ActiveReaderDocumentChanged;
        activeReaderDocument = document;
        if (activeReaderDocument is not null)
            activeReaderDocument.PropertyChanged += ActiveReaderDocumentChanged;

        selectingReaderDocument = true;
        try
        {
            ReaderDocumentList.SelectedItem = document;
        }
        finally
        {
            selectingReaderDocument = false;
        }

        ReaderDataTabs.DataContext = document;
        var file = document?.Cr2wFile;
        UpdateReaderDocumentTitle(document);
        ReaderDocumentInfo.Text = file is null ? "Select a resource to inspect its CR2W data."
            : $"{file.RootChunk.GetType().Name} · CR2W {file.MetaData.Version} · Buffers: {file.Info.BufferInfo.Length} · Reference slots: {file.Info.ImportInfo.Length}" +
              (document!.IsReadOnly ? " · Read-only" : " · Editable");
        var hierarchy = new List<string>();
        for (var type = file?.RootChunk.GetType(); type is not null && type != typeof(object); type = type.BaseType)
            hierarchy.Add(type.Name);
        ReaderClassHierarchy.Text = string.Join(" → ", hierarchy);
        ReaderImports.ItemsSource = file?.Info.GetImports()
            .Select(path => new ImportMetadata(path.GetRedHash(), path.GetResolvedText() ?? path.GetRedHash().ToString()))
            .ToArray();
        ReaderBuffers.ItemsSource = file?.Info.BufferInfo
            .Select(buffer => new BufferMetadata(buffer.index, buffer.flags, buffer.memSize, buffer.diskSize, buffer.offset))
            .ToArray();
        var source = document is not null ? readerDocumentSources.GetValueOrDefault(document) : null;
        viewModel.SelectReaderDocumentSource(source);
        ReaderSave.IsEnabled = document is { IsReadOnly: false };
        ReaderSaveAs.IsEnabled = document is not null;
        ReaderSaveAll.IsEnabled = readerShell?.DockedViews.OfType<RedDocumentViewModel>().Any(d => !d.IsReadOnly) == true;
        ReaderAddEmbedded.IsEnabled = document is { IsReadOnly: false };
        ReaderDeleteEmbedded.IsEnabled = document is { IsReadOnly: false, SelectedTabItemViewModel: RDTDataViewModel { IsEmbeddedFile: true } };
        ReaderReload.IsEnabled = ReaderClose.IsEnabled = document is not null;
    }

    private void ActiveReaderDocumentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not RedDocumentViewModel doc) return;
        if (e.PropertyName is nameof(RedDocumentViewModel.IsDirty) or nameof(RedDocumentViewModel.Header))
        {
            UpdateReaderDocumentTitle(doc);
            ReaderSave.IsEnabled = !doc.IsReadOnly;
            ReaderSaveAll.IsEnabled = readerShell?.DockedViews.OfType<RedDocumentViewModel>().Any(d => !d.IsReadOnly) == true;
        }
        if (e.PropertyName is nameof(RedDocumentViewModel.SelectedTabItemViewModel))
        {
            ReaderDeleteEmbedded.IsEnabled = !doc.IsReadOnly && doc.SelectedTabItemViewModel is RDTDataViewModel { IsEmbeddedFile: true };
        }
    }

    private void UpdateReaderDocumentTitle(RedDocumentViewModel? document)
    {
        if (document is null)
        {
            ReaderDocumentTitle.Text = "Resource Properties";
            return;
        }
        ReaderDocumentTitle.Text = document.IsDirty ? document.FilePath + " *" : document.FilePath;
    }

    private async void SaveDocument(object? sender, RoutedEventArgs e) => await SaveActiveDocumentAsync();

    private async Task SaveActiveDocumentAsync()
    {
        if (activeReaderDocument is not { IsReadOnly: false } document)
            return;
        try
        {
            await document.Save(null);
            if (!document.IsDirty)
            {
                UpdateReaderDocumentTitle(document);
                viewModel.ProjectExplorer.Refresh();
                viewModel.ReportStatus($"Saved: {Path.GetFileName(document.FilePath)}");
            }
            else
            {
                viewModel.ReportError($"Failed to save {Path.GetFileName(document.FilePath)}.");
            }
        }
        catch (Exception error)
        {
            viewModel.ReportError($"Save failed: {error.Message}");
        }
    }

    private void DocumentSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (!selectingReaderDocument && readerShell is { } shell && e.AddedItems.OfType<RedDocumentViewModel>().FirstOrDefault() is { } document)
        {
            shell.ActiveDocument = document;
            shell.UpdateTitle();
        }
    }

    private void ReloadDocument(object? sender, RoutedEventArgs e)
    {
        if (readerShell?.ActiveDocument is RedDocumentViewModel document && document.Reload(true))
            ShowReaderDocument(document);
    }

    private async void CloseDocument(object? sender, RoutedEventArgs e)
    {
        if (readerShell is not { ActiveDocument: RedDocumentViewModel document } shell)
            return;
        if (!await ConfirmCloseDocumentAsync(document))
            return;

        shell.CloseFile(document);
        readerDocumentSources.Remove(document);
        shell.ActiveDocument = shell.DockedViews.OfType<RedDocumentViewModel>().LastOrDefault();
        shell.UpdateTitle();
    }

    private void CloseReaderDocuments()
    {
        if (readerShell is not { } shell)
            return;

        foreach (var document in shell.DockedViews.OfType<IDocumentViewModel>().ToArray())
            shell.CloseFile(document);

        shell.ActiveDocument = null;
        shell.PropertyChanged -= ReaderShellChanged;
        readerDocumentSources.Clear();
    }

    private void FindReaderProperties(object? sender, TextChangedEventArgs e)
    {
        if (sender is TextBox { DataContext: RDTDataViewModel tab } textBox && textBox.Text != tab.CurrentSearch)
            tab.OnSearchChanged(textBox.Text ?? "");
    }

    private ChunkViewModel? SelectedEditableChunk() =>
        activeReaderDocument is { IsReadOnly: false, SelectedTabItemViewModel: RDTDataViewModel { SelectedChunk: { } chunk } }
            ? chunk
            : null;

    private async void AddChunkArrayItem(object? sender, RoutedEventArgs e)
    {
        if (SelectedEditableChunk() is not { } chunk) return;
        var target = chunk.ResolvedData is WolvenKit.RED4.Types.IRedArray ? chunk : (chunk.Parent?.ResolvedData is WolvenKit.RED4.Types.IRedArray ? chunk.Parent : null);
        if (target?.ResolvedData is not WolvenKit.RED4.Types.IRedArray array) return;
        try
        {
            var innerType = array.InnerType;
            var isHandle = innerType.IsAssignableTo(typeof(WolvenKit.RED4.Types.IRedBaseHandle)) && innerType.IsGenericType;
            var elementBaseType = isHandle ? innerType.GetGenericArguments()[0] : innerType;

            Type chosenType = elementBaseType;
            if (elementBaseType.IsAbstract || elementBaseType.IsAssignableTo(typeof(WolvenKit.RED4.Types.RedBaseClass)))
            {
                var subtypes = GetConcreteSubtypes(elementBaseType);
                if (subtypes.Length == 0)
                {
                    viewModel.ReportError($"No concrete subtypes found for {elementBaseType.Name}.");
                    return;
                }
                if (subtypes.Length == 1)
                {
                    chosenType = subtypes[0];
                }
                else
                {
                    var picked = await PickRedTypeAsync(elementBaseType.Name, subtypes);
                    if (picked is null)
                        return;
                    chosenType = picked;
                }
            }

            WolvenKit.RED4.Types.IRedType created;
            if (isHandle)
            {
                var handleObj = (WolvenKit.RED4.Types.IRedBaseHandle)WolvenKit.RED4.Types.RedTypeManager.CreateRedType(innerType);
                var instance = (WolvenKit.RED4.Types.RedBaseClass)WolvenKit.RED4.Types.RedTypeManager.CreateRedType(chosenType);
                handleObj.SetValue(instance);
                created = handleObj;
            }
            else
            {
                created = WolvenKit.RED4.Types.RedTypeManager.CreateRedType(chosenType);
            }

            array.Add(created);
            target.RecalculateProperties();
            target.IsExpanded = true;
            activeReaderDocument?.SetIsDirty(true);
            viewModel.ReportStatus($"Added {chosenType.Name} to {target.DisplayName}.");
        }
        catch (Exception error) { viewModel.ReportError($"Could not add item: {error.Message}"); }
    }

    public static Type[] GetConcreteSubtypes(Type baseType)
    {
        var assembly = typeof(WolvenKit.RED4.Types.RedBaseClass).Assembly;
        return assembly.GetTypes()
            .Where(t => !t.IsAbstract && !t.IsInterface && baseType.IsAssignableFrom(t))
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task<Type?> PickRedTypeAsync(string baseTypeName, Type[] subtypes)
    {
        var dialog = new Window
        {
            Title = $"Select type ({baseTypeName})",
            Width = 440,
            Height = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Avalonia.Media.Brush.Parse("#25272C")
        };
        var searchBox = new TextBox { PlaceholderText = "Filter RED4 types…" };
        var list = new ListBox
        {
            ItemsSource = subtypes.Select(t => t.Name).ToArray(),
            SelectedIndex = 0
        };
        Type? selected = null;
        void Accept()
        {
            if (list.SelectedItem is string name)
                selected = subtypes.FirstOrDefault(t => t.Name == name);
            dialog.Close();
        }
        searchBox.TextChanged += (_, _) =>
        {
            var q = (searchBox.Text ?? "").Trim();
            var filtered = string.IsNullOrEmpty(q)
                ? subtypes.Select(t => t.Name).ToArray()
                : subtypes.Where(t => t.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Select(t => t.Name).ToArray();
            list.ItemsSource = filtered;
            if (filtered.Length > 0) list.SelectedIndex = 0;
        };
        list.DoubleTapped += (_, _) => Accept();
        var ok = new Button { Content = "Add", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        ok.Click += (_, _) => Accept();
        cancel.Click += (_, _) => dialog.Close();

        var buttons = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Avalonia.Thickness(0, 8, 0, 0)
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Avalonia.Thickness(12) };
        Grid.SetRow(searchBox, 0);
        Grid.SetRow(list, 1);
        Grid.SetRow(buttons, 2);
        list.Margin = new Avalonia.Thickness(0, 8, 0, 0);
        grid.Children.Add(searchBox);
        grid.Children.Add(list);
        grid.Children.Add(buttons);
        dialog.Content = grid;

        await dialog.ShowDialog(this);
        return selected;
    }

    private void DuplicateChunkArrayItem(object? sender, RoutedEventArgs e)
    {
        if (SelectedEditableChunk() is not { IsInArray: true, Parent: { ResolvedData: WolvenKit.RED4.Types.IRedArray array } parent } chunk)
            return;
        try
        {
            var index = chunk.NodeIdxInParent;
            if (index < 0 || index >= array.Count) return;
            var copy = chunk.Data is WolvenKit.RED4.Types.IRedCloneable cloneable
                ? (WolvenKit.RED4.Types.IRedType)cloneable.DeepCopy()
                : chunk.Data;
            array.Insert(index + 1, copy);
            parent.RecalculateProperties();
            activeReaderDocument?.SetIsDirty(true);
            viewModel.ReportStatus($"Duplicated item [{index}] in {parent.DisplayName}.");
        }
        catch (Exception error) { viewModel.ReportError($"Could not duplicate item: {error.Message}"); }
    }

    private void DeleteChunkArrayItem(object? sender, RoutedEventArgs e)
    {
        if (SelectedEditableChunk() is not { IsInArray: true, Parent: { ResolvedData: WolvenKit.RED4.Types.IRedArray array } parent } chunk)
            return;
        try
        {
            var index = chunk.NodeIdxInParent;
            if (index < 0 || index >= array.Count) return;
            array.RemoveAt(index);
            parent.RecalculateProperties();
            activeReaderDocument?.SetIsDirty(true);
            viewModel.ReportStatus($"Deleted item [{index}] from {parent.DisplayName}.");
        }
        catch (Exception error) { viewModel.ReportError($"Could not delete item: {error.Message}"); }
    }

    private void ResetChunkToDefault(object? sender, RoutedEventArgs e)
    {
        if (SelectedEditableChunk() is not { IsInArray: false, Parent: not null } chunk)
            return;
        try
        {
            chunk.Data = new WolvenKit.RED4.Types.RedDummy();
            chunk.RecalculateProperties();
            viewModel.ReportStatus($"Reset {chunk.DisplayName} to default.");
        }
        catch (Exception error) { viewModel.ReportError($"Could not reset property: {error.Message}"); }
    }

    private async Task ConvertProjectFileToJsonAsync(string fullPath)
    {
        if (viewModel.ProjectSourcePath is not { } sourcePath) return;
        try
        {
            var parser = Splat.Locator.Current.GetService<WolvenKit.RED4.CR2W.Red4ParserService>()
                ?? throw new InvalidOperationException("Red4ParserService is unavailable.");
            var modDir = Path.GetFullPath(Path.Combine(sourcePath, "archive"));
            var rawDir = Path.GetFullPath(Path.Combine(sourcePath, "raw"));
            var normalized = Path.GetFullPath(fullPath);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string outPath;
            if (normalized.StartsWith(modDir + Path.DirectorySeparatorChar, comparison))
            {
                var rel = Path.GetRelativePath(modDir, normalized);
                outPath = Path.Combine(rawDir, rel + ".json");
            }
            else
            {
                outPath = normalized + ".json";
            }

            await Task.Run(() =>
            {
                using var fs = File.OpenRead(normalized);
                if (!parser.TryReadRed4File(fs, out var cr2w) || cr2w is null)
                    throw new InvalidDataException($"Could not parse CR2W file: {Path.GetFileName(normalized)}");
                var dto = new WolvenKit.Common.Conversion.RedFileDto(cr2w);
                var json = WolvenKit.RED4.CR2W.JSON.RedJsonSerializer.Serialize(dto);
                Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                File.WriteAllText(outPath, json);
            });
            viewModel.ProjectExplorer.Refresh();
            viewModel.ReportStatus($"Converted to JSON: {Path.GetFileName(outPath)}");
        }
        catch (Exception error) { viewModel.ReportError($"Convert to JSON failed: {error.Message}"); }
    }

    private async Task ConvertProjectFileFromJsonAsync(string fullPath)
    {
        if (viewModel.ProjectSourcePath is not { } sourcePath) return;
        if (!fullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            viewModel.ReportError("Select a .json file to convert back to CR2W.");
            return;
        }
        try
        {
            var cr2wTools = Splat.Locator.Current.GetService<WolvenKit.App.Helpers.Cr2WTools>()
                ?? throw new InvalidOperationException("Cr2WTools is unavailable.");
            var modDir = Path.GetFullPath(Path.Combine(sourcePath, "archive"));
            var rawDir = Path.GetFullPath(Path.Combine(sourcePath, "raw"));
            var normalized = Path.GetFullPath(fullPath);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string outPath;
            if (normalized.StartsWith(rawDir + Path.DirectorySeparatorChar, comparison))
            {
                var rel = Path.GetRelativePath(rawDir, normalized);
                outPath = Path.Combine(modDir, rel[..^".json".Length]);
            }
            else
            {
                outPath = normalized[..^".json".Length];
            }

            await Task.Run(() =>
            {
                var text = File.ReadAllText(normalized);
                var dto = WolvenKit.RED4.CR2W.JSON.RedJsonSerializer.Deserialize<WolvenKit.Common.Conversion.RedFileDto>(text);
                if (dto?.Data is null)
                    throw new InvalidDataException($"Invalid WolvenKit JSON file: {Path.GetFileName(normalized)}");
                Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                if (!cr2wTools.WriteCr2W(dto.Data, outPath))
                    throw new IOException($"Failed to write CR2W file: {outPath}");
            });
            viewModel.ProjectExplorer.Refresh();
            viewModel.ReportStatus($"Converted from JSON: {Path.GetFileName(outPath)}");
        }
        catch (Exception error) { viewModel.ReportError($"Convert from JSON failed: {error.Message}"); }
    }

    private async void PackMod(object? sender, RoutedEventArgs e)
    {
        if (!viewModel.HasProject || viewModel.ProjectRootPath is not { } rootPath)
        {
            viewModel.ReportError("Open or create a project before packing.");
            return;
        }
        try
        {
            var hashService = Splat.Locator.Current.GetService<WolvenKit.Common.Services.IHashService>()
                ?? throw new InvalidOperationException("IHashService is unavailable.");
            var logger = Splat.Locator.Current.GetService<WolvenKit.Core.Interfaces.ILoggerService>()
                ?? throw new InvalidOperationException("ILoggerService is unavailable.");
            var modName = string.IsNullOrWhiteSpace(viewModel.ProjectName) ? "mod" : viewModel.ProjectName;
            viewModel.ReportStatus($"Packing {modName}…");

            var (archivePath, resourceCount) = await Task.Run(() =>
                PackProjectToDirectory(rootPath, modName, hashService, logger));

            var summary = archivePath is not null
                ? $"packed/archive/pc/mod/{modName}.archive ({new FileInfo(archivePath).Length:N0} bytes)"
                : "packed/";
            if (resourceCount > 0)
                summary += $" + {resourceCount} resource file(s)";
            viewModel.ReportStatus($"Packed mod: {summary}");
        }
        catch (Exception error)
        {
            viewModel.ReportError($"Pack Mod failed: {error.Message}");
        }
    }
}
