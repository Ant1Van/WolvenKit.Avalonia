using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Splat;
using WolvenKit.App.Helpers;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Common.Conversion;
using WolvenKit.Common.Interfaces;
using WolvenKit.Common.Model;
using WolvenKit.Common.Model.Arguments;
using WolvenKit.Common.Services;
using WolvenKit.Core.Interfaces;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Archive.IO;
using WolvenKit.RED4.CR2W.JSON;
using WolvenKit.RED4.Types;

namespace WolvenKit.Desktop;

public partial class MainWindow
{
    private ChunkViewModel? SelectedAnyChunk() =>
        activeReaderDocument?.SelectedTabItemViewModel is RDTDataViewModel { SelectedChunk: { } chunk } ? chunk : null;

    private void ChunkContextMenuOpening(object? sender, CancelEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var chunk = SelectedAnyChunk();
        var editable = chunk is { IsReadOnly: false };
        var hasRef = chunk is not null && TryGetChunkDepotPath(chunk, out _);
        var isHandle = editable && chunk!.PropertyType.IsAssignableTo(typeof(IRedBaseHandle)) && !chunk.IsArray;
        var hasHandleValue = isHandle && chunk!.Data is IRedBaseHandle h && h.GetValue() is not null;
        var isArray = editable && (chunk!.ResolvedData is IRedArray || chunk.Parent?.ResolvedData is IRedArray);
        var isArrayItem = editable && chunk!.IsInArray && chunk.Parent?.ResolvedData is IRedArray;
        var canSaveBuffer = chunk?.Data is IRedBufferWrapper { Buffer.MemSize: > 0 };
        var canLoadBuffer = editable && chunk!.PropertyType.IsAssignableTo(typeof(IRedBufferWrapper));
        var isCruid = editable && RedPropertyEditor.UnwrapData(chunk!.Data) is CRUID;
        var canReset = editable && chunk is { IsInArray: false, Parent: not null };
        var isDynClass = editable && chunk!.ResolvedData is IDynamicClass;
        var isDynProp = editable && chunk!.Parent?.ResolvedData is IDynamicClass;

        foreach (var item in menu.Items.OfType<Control>())
        {
            var tag = item.Tag as string;
            item.IsVisible = tag switch
            {
                "ref" => hasRef,
                "handle" => isHandle,
                "handle-clear" => hasHandleValue,
                "array" => isArray,
                "array-item" => isArrayItem,
                "dyn-class" => isDynClass,
                "dyn-prop" => isDynProp,
                "dyn" => isDynClass || isDynProp,
                "buffer-save" => canSaveBuffer,
                "buffer-load" => canLoadBuffer,
                "buffer" => canSaveBuffer || canLoadBuffer,
                "cruid" => isCruid,
                "reset" => canReset,
                "edit" => editable,
                "any" => chunk is not null,
                _ => true
            };
        }
    }

    private static bool TryGetChunkDepotPath(ChunkViewModel chunk, out ResourcePath depotPath)
    {
        switch (RedPropertyEditor.UnwrapData(chunk.Data))
        {
            case IRedRef r when (ulong)r.DepotPath != 0:
                depotPath = r.DepotPath;
                return true;
            case ResourcePath rp when (ulong)rp != 0:
                depotPath = rp;
                return true;
            default:
                depotPath = default;
                return false;
        }
    }

    private void OpenChunkReference(object? sender, RoutedEventArgs e)
    {
        if (SelectedAnyChunk() is not { } chunk || !TryGetChunkDepotPath(chunk, out var depotPath)) return;
        readerShell?.OpenFileFromDepotPath(depotPath);
    }

    private async void AddChunkReferenceToMod(object? sender, RoutedEventArgs e)
    {
        if (SelectedAnyChunk() is not { } chunk || !TryGetChunkDepotPath(chunk, out var depotPath)) return;
        if (readerArchives is not { } manager || viewModel.ProjectModDirectory is not { } modDir)
        {
            viewModel.ReportError("Open or create a project before adding a referenced resource to the mod.");
            return;
        }
        try
        {
            var lookup = manager.Lookup((ulong)depotPath);
            if (!lookup.HasValue || lookup.Value is not FileEntry entry)
            {
                viewModel.ReportError($"Could not find referenced file in loaded archives: {depotPath.GetResolvedText() ?? ((ulong)depotPath).ToString()}");
                return;
            }
            var relative = entry.FileName.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)
                .TrimStart(Path.DirectorySeparatorChar);
            var destination = Path.GetFullPath(Path.Combine(modDir, relative));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await using (var fs = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None))
                await entry.ExtractAsync(fs);
            viewModel.ProjectExplorer.Refresh();
            viewModel.ReportStatus($"Added referenced file to mod: {entry.FileName}");
        }
        catch (Exception error) { viewModel.ReportError($"Add reference failed: {error.Message}"); }
    }

    private async void CreateChunkHandle(object? sender, RoutedEventArgs e)
    {
        if (SelectedEditableChunk() is not { } chunk || !chunk.PropertyType.IsAssignableTo(typeof(IRedBaseHandle)) || !chunk.PropertyType.IsGenericType)
            return;
        try
        {
            var baseType = chunk.PropertyType.GetGenericArguments()[0];
            var subtypes = GetConcreteSubtypes(baseType);
            if (subtypes.Length == 0)
            {
                viewModel.ReportError($"No concrete subtypes found for {baseType.Name}.");
                return;
            }
            var chosen = subtypes.Length == 1 ? subtypes[0] : await PickRedTypeAsync(baseType.Name, subtypes);
            if (chosen is null) return;

            var handle = (IRedBaseHandle)RedTypeManager.CreateRedType(chunk.PropertyType);
            var instance = (RedBaseClass)RedTypeManager.CreateRedType(chosen);
            handle.SetValue(instance);
            chunk.Data = handle;
            chunk.RecalculateProperties();
            chunk.IsExpanded = true;
            activeReaderDocument?.SetIsDirty(true);
            viewModel.ReportStatus($"Created handle {chosen.Name} on {chunk.DisplayName}.");
        }
        catch (Exception error) { viewModel.ReportError($"Create handle failed: {error.Message}"); }
    }

    private void ClearChunkHandle(object? sender, RoutedEventArgs e)
    {
        if (SelectedEditableChunk() is not { Data: IRedBaseHandle } chunk) return;
        try
        {
            var empty = (IRedBaseHandle)RedTypeManager.CreateRedType(chunk.PropertyType);
            chunk.Data = empty;
            chunk.RecalculateProperties();
            activeReaderDocument?.SetIsDirty(true);
            viewModel.ReportStatus($"Cleared handle on {chunk.DisplayName}.");
        }
        catch (Exception error) { viewModel.ReportError($"Clear handle failed: {error.Message}"); }
    }

    private void MoveChunkArrayItemUp(object? sender, RoutedEventArgs e) => MoveChunkArrayItem(-1);
    private void MoveChunkArrayItemDown(object? sender, RoutedEventArgs e) => MoveChunkArrayItem(1);

    private void MoveChunkArrayItem(int delta)
    {
        if (SelectedEditableChunk() is not { IsInArray: true, Parent: { ResolvedData: IRedArray array } parent } chunk)
            return;
        var index = chunk.NodeIdxInParent;
        var next = index + delta;
        if (index < 0 || next < 0 || next >= array.Count) return;
        try
        {
            var item = array[index];
            array.RemoveAt(index);
            array.Insert(next, item);
            parent.RecalculateProperties();
            activeReaderDocument?.SetIsDirty(true);
            viewModel.ReportStatus($"Moved item [{index}] → [{next}] in {parent.DisplayName}.");
        }
        catch (Exception error) { viewModel.ReportError($"Move item failed: {error.Message}"); }
    }

    private void ClearChunkArray(object? sender, RoutedEventArgs e)
    {
        if (SelectedEditableChunk() is not { } chunk) return;
        var target = chunk.ResolvedData is IRedArray ? chunk : (chunk.Parent?.ResolvedData is IRedArray ? chunk.Parent : null);
        if (target?.ResolvedData is not IRedArray array) return;
        try
        {
            var count = array.Count;
            array.Clear();
            target.RecalculateProperties();
            activeReaderDocument?.SetIsDirty(true);
            viewModel.ReportStatus($"Cleared {count} items from {target.DisplayName}.");
        }
        catch (Exception error) { viewModel.ReportError($"Clear array failed: {error.Message}"); }
    }

    private void DeleteDuplicateArrayEntries(object? sender, RoutedEventArgs e)
    {
        if (SelectedEditableChunk() is not { } chunk) return;
        var target = chunk.ResolvedData is IRedArray ? chunk : (chunk.Parent?.ResolvedData is IRedArray ? chunk.Parent : null);
        if (target?.ResolvedData is not IRedArray array) return;
        try
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var removed = 0;
            for (var i = 0; i < array.Count;)
            {
                var key = array[i] is IRedType red ? RedJsonSerializer.Serialize(red) : (array[i]?.ToString() ?? "");
                if (!seen.Add(key))
                {
                    array.RemoveAt(i);
                    removed++;
                }
                else i++;
            }
            if (removed > 0)
            {
                target.RecalculateProperties();
                activeReaderDocument?.SetIsDirty(true);
            }
            viewModel.ReportStatus($"Removed {removed} duplicate entries from {target.DisplayName}.");
        }
        catch (Exception error) { viewModel.ReportError($"Delete duplicates failed: {error.Message}"); }
    }

    private async void SaveChunkBufferToDisk(object? sender, RoutedEventArgs e)
    {
        if (SelectedAnyChunk() is not { Data: IRedBufferWrapper { Buffer.MemSize: > 0 } wrapper } chunk) return;
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Buffer to Disk",
                SuggestedFileName = $"{chunk.PropertyName}.bin",
                DefaultExtension = "bin"
            });
            if (file?.TryGetLocalPath() is not { } path) return;
            await File.WriteAllBytesAsync(path, wrapper.Buffer.GetBytes());
            viewModel.ReportStatus($"Saved buffer ({wrapper.Buffer.MemSize:N0} bytes) to {Path.GetFileName(path)}.");
        }
        catch (Exception error) { viewModel.ReportError($"Save buffer failed: {error.Message}"); }
    }

    private async void LoadChunkBufferFromDisk(object? sender, RoutedEventArgs e)
    {
        if (SelectedEditableChunk() is not { } chunk || !chunk.PropertyType.IsAssignableTo(typeof(IRedBufferWrapper))) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Load Buffer from Disk",
                AllowMultiple = false
            });
            if (files.SingleOrDefault()?.TryGetLocalPath() is not { } path) return;
            var bytes = await File.ReadAllBytesAsync(path);
            if (chunk.Data is RedDummy)
            {
                if (chunk.PropertyType == typeof(DataBuffer)) chunk.Data = new DataBuffer();
                else if (chunk.PropertyType == typeof(SharedDataBuffer)) chunk.Data = new SharedDataBuffer();
                else if (chunk.PropertyType == typeof(SerializationDeferredDataBuffer)) chunk.Data = new SerializationDeferredDataBuffer();
            }
            ((IRedBufferWrapper)chunk.Data).Buffer.SetBytes(bytes);
            chunk.RecalculateProperties();
            activeReaderDocument?.SetIsDirty(true);
            viewModel.ReportStatus($"Loaded buffer ({bytes.Length:N0} bytes) from {Path.GetFileName(path)}.");
        }
        catch (Exception error) { viewModel.ReportError($"Load buffer failed: {error.Message}"); }
    }

    private async void CopyChunkAsJson(object? sender, RoutedEventArgs e)
    {
        if (SelectedAnyChunk() is not { } chunk || Clipboard is null) return;
        try
        {
            var json = RedJsonSerializer.Serialize(chunk.ResolvedData);
            await Clipboard.SetTextAsync(json);
            viewModel.ReportStatus($"Copied {chunk.DisplayName} as JSON.");
        }
        catch (Exception error) { viewModel.ReportError($"Copy JSON failed: {error.Message}"); }
    }

    private async void PasteChunkFromJson(object? sender, RoutedEventArgs e)
    {
        if (SelectedEditableChunk() is not { } chunk || Clipboard is null) return;
        try
        {
            var text = await Clipboard.TryGetTextAsync();
            if (string.IsNullOrWhiteSpace(text)) return;

            if (chunk.ResolvedData is IRedArray array)
            {
                var pasted = RedJsonSerializer.Deserialize(array.InnerType, text) as IRedType;
                if (pasted is null)
                {
                    viewModel.ReportError($"Clipboard JSON does not match array element type {array.InnerType.Name}.");
                    return;
                }
                array.Add(pasted);
                chunk.RecalculateProperties();
                chunk.IsExpanded = true;
                activeReaderDocument?.SetIsDirty(true);
                viewModel.ReportStatus($"Pasted item into {chunk.DisplayName}.");
                return;
            }

            var targetType = chunk.Data is RedDummy ? chunk.PropertyType : chunk.Data.GetType();
            var value = RedJsonSerializer.Deserialize(targetType, text) as IRedType;
            if (value is null)
            {
                viewModel.ReportError($"Clipboard JSON does not match {targetType.Name}.");
                return;
            }
            chunk.Data = value;
            chunk.RecalculateProperties();
            activeReaderDocument?.SetIsDirty(true);
            viewModel.ReportStatus($"Pasted JSON into {chunk.DisplayName}.");
        }
        catch (Exception error) { viewModel.ReportError($"Paste JSON failed: {error.Message}"); }
    }

    private async void CopyChunkValue(object? sender, RoutedEventArgs e)
    {
        if (SelectedAnyChunk() is not { } chunk || Clipboard is null) return;
        var text = TryGetChunkDepotPath(chunk, out var depot)
            ? (depot.GetResolvedText() ?? ((ulong)depot).ToString())
            : (chunk.Value ?? "");
        await Clipboard.SetTextAsync(text);
        viewModel.ReportStatus($"Copied value: {text}");
    }

    private async void CopyChunkXPath(object? sender, RoutedEventArgs e)
    {
        if (SelectedAnyChunk() is not { } chunk || Clipboard is null) return;
        await Clipboard.SetTextAsync(chunk.XPath);
        viewModel.ReportStatus($"Copied XPath: {chunk.XPath}");
    }

    private void GenerateChunkCruid(object? sender, RoutedEventArgs e)
    {
        if (SelectedEditableChunk() is not { } chunk || RedPropertyEditor.UnwrapData(chunk.Data) is not CRUID) return;
        var generated = RedPropertyEditor.GenerateRandomCruid();
        chunk.Data = chunk.Data is CVariant ? new CVariant { Value = generated } : generated;
        viewModel.ReportStatus($"Generated new CRUID on {chunk.DisplayName}.");
    }

    private async void AddDynamicProperty(object? sender, RoutedEventArgs e)
    {
        if (SelectedEditableChunk() is not { ResolvedData: IDynamicClass and RedBaseClass dynClass } chunk) return;
        try
        {
            var picked = await PickDynamicPropertyAsync();
            if (picked is null) return;
            var (propName, propType) = picked.Value;
            var instance = RedTypeManager.CreateRedType(propType);
            dynClass.AddDynamicProperty(propName, propType);
            dynClass.SetProperty(propName, instance);
            chunk.RecalculateProperties();
            chunk.IsExpanded = true;
            activeReaderDocument?.SetIsDirty(true);
            viewModel.ReportStatus($"Added dynamic property '{propName}' ({propType.Name}) to {chunk.DisplayName}.");
        }
        catch (Exception error) { viewModel.ReportError($"Add dynamic property failed: {error.Message}"); }
    }

    private void DeleteDynamicProperty(object? sender, RoutedEventArgs e)
    {
        if (SelectedEditableChunk() is not { Parent: { ResolvedData: IDynamicClass and RedBaseClass dynClass } parent } chunk) return;
        try
        {
            dynClass.RemoveDynamicProperty(chunk.PropertyName);
            parent.RecalculateProperties();
            activeReaderDocument?.SetIsDirty(true);
            viewModel.ReportStatus($"Deleted dynamic property '{chunk.PropertyName}' from {parent.DisplayName}.");
        }
        catch (Exception error) { viewModel.ReportError($"Delete dynamic property failed: {error.Message}"); }
    }

    private async Task<(string Name, Type Type)?> PickDynamicPropertyAsync()
    {
        Type[] commonTypes =
        [
            typeof(CName), typeof(CString), typeof(CBool), typeof(CFloat), typeof(CDouble),
            typeof(CInt32), typeof(CUInt32), typeof(CInt64), typeof(CUInt64), typeof(CUInt8),
            typeof(CColor), typeof(Vector2), typeof(Vector3), typeof(Vector4),
            typeof(ResourcePath), typeof(NodeRef), typeof(TweakDBID), typeof(CRUID),
            typeof(LocalizationString), typeof(CVariant)
        ];
        var redClassTypes = GetConcreteSubtypes(typeof(RedBaseClass));
        var allTypes = commonTypes.Concat(redClassTypes).Distinct().ToArray();

        (string Name, Type Type)? result = null;
        var dialog = new Avalonia.Controls.Window
        {
            Title = "Add Dynamic Property",
            Width = 440,
            Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Avalonia.Media.Brush.Parse("#25272C")
        };
        var nameBox = new TextBox { PlaceholderText = "Property name (e.g. myProperty)" };
        var filterBox = new TextBox { PlaceholderText = "Filter RED4 type…", Margin = new Avalonia.Thickness(0, 8, 0, 6) };
        var list = new ListBox { ItemsSource = allTypes.Select(t => t.Name).ToArray(), SelectedIndex = 0 };
        var visible = allTypes;
        filterBox.TextChanged += (_, _) =>
        {
            var q = (filterBox.Text ?? "").Trim();
            visible = string.IsNullOrEmpty(q)
                ? allTypes
                : allTypes.Where(t => t.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToArray();
            list.ItemsSource = visible.Select(t => t.Name).ToArray();
            if (visible.Length > 0) list.SelectedIndex = 0;
        };
        var okBtn = new Button { Content = "Add", IsDefault = true };
        var cancelBtn = new Button { Content = "Cancel", IsCancel = true };
        void Accept()
        {
            var propName = (nameBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(propName) || list.SelectedIndex < 0 || list.SelectedIndex >= visible.Length)
                return;
            result = (propName, visible[list.SelectedIndex]);
            dialog.Close();
        }
        okBtn.Click += (_, _) => Accept();
        cancelBtn.Click += (_, _) => dialog.Close();
        list.DoubleTapped += (_, _) => Accept();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Avalonia.Thickness(0, 10, 0, 0)
        };
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(okBtn);

        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Margin = new Avalonia.Thickness(12)
        };
        Grid.SetRow(nameBox, 0);
        Grid.SetRow(filterBox, 1);
        Grid.SetRow(list, 2);
        Grid.SetRow(buttons, 3);
        grid.Children.Add(nameBox);
        grid.Children.Add(filterBox);
        grid.Children.Add(list);
        grid.Children.Add(buttons);
        dialog.Content = grid;
        await dialog.ShowDialog(this);
        return result;
    }

    private async void AddEmbeddedFile(object? sender, RoutedEventArgs e)
    {
        if (activeReaderDocument is not { IsReadOnly: false } document) return;
        try
        {
            var subtypes = GetConcreteSubtypes(typeof(CResource));
            var chosenType = await PickRedTypeAsync("CResource (Embedded File)", subtypes);
            if (chosenType is null) return;
            var defaultName = $"embedded_{document.Cr2wFile.EmbeddedFiles.Count + 1}.bin";
            var fileName = await PromptTextAsync("Embedded File Path", "Depot / file name for the embedded resource:", defaultName);
            if (string.IsNullOrWhiteSpace(fileName)) return;

            var instance = (RedBaseClass)RedTypeManager.CreateRedType(chosenType);
            document.Cr2wFile.EmbeddedFiles.Add(new CR2WEmbedded
            {
                FileName = fileName.Trim(),
                Content = instance
            });
            document.PopulateItems(true);
            document.SelectedTabItemViewModel = document.TabItemViewModels.LastOrDefault();
            document.SetIsDirty(true);
            UpdateReaderDocumentTitle(document);
            viewModel.ReportStatus($"Added embedded file '{fileName.Trim()}' ({chosenType.Name}).");
        }
        catch (Exception error) { viewModel.ReportError($"Add embedded file failed: {error.Message}"); }
    }

    private void DeleteEmbeddedFile(object? sender, RoutedEventArgs e)
    {
        if (activeReaderDocument is not { IsReadOnly: false, SelectedTabItemViewModel: RDTDataViewModel { IsEmbeddedFile: true } embeddedTab } document)
        {
            viewModel.ReportStatus("Select an embedded file tab to delete it.");
            return;
        }
        try
        {
            var rootData = embeddedTab.GetRootChunk()?.Data;
            var match = document.Cr2wFile.EmbeddedFiles.FirstOrDefault(f =>
                ReferenceEquals(f.Content, rootData) ||
                string.Equals(f.FileName.GetResolvedText(), embeddedTab.FilePath, StringComparison.OrdinalIgnoreCase));
            if (match is null) return;
            document.Cr2wFile.EmbeddedFiles.Remove(match);
            document.PopulateItems(true);
            document.SetIsDirty(true);
            UpdateReaderDocumentTitle(document);
            viewModel.ReportStatus($"Deleted embedded file '{embeddedTab.FilePath}'.");
        }
        catch (Exception error) { viewModel.ReportError($"Delete embedded file failed: {error.Message}"); }
    }

    private async Task<string?> PromptTextAsync(string title, string prompt, string initialValue)
    {
        string? result = null;
        var dialog = new Avalonia.Controls.Window
        {
            Title = title,
            Width = 440,
            Height = 160,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Avalonia.Media.Brush.Parse("#25272C")
        };
        var box = new TextBox { Text = initialValue, Margin = new Avalonia.Thickness(0, 8, 0, 0) };
        var okBtn = new Button { Content = "OK", IsDefault = true };
        var cancelBtn = new Button { Content = "Cancel", IsCancel = true };
        okBtn.Click += (_, _) => { result = box.Text; dialog.Close(); };
        cancelBtn.Click += (_, _) => dialog.Close();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Avalonia.Thickness(0, 12, 0, 0)
        };
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(okBtn);
        var panel = new StackPanel { Margin = new Avalonia.Thickness(14) };
        panel.Children.Add(new TextBlock { Text = prompt, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        panel.Children.Add(box);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        await dialog.ShowDialog(this);
        return result;
    }

    private void ExpandChunkAll(object? sender, RoutedEventArgs e)
    {
        if (SelectedAnyChunk() is { } chunk) SetSubtreeExpanded(chunk, true, 0);
    }

    private void CollapseChunkAll(object? sender, RoutedEventArgs e)
    {
        if (SelectedAnyChunk() is { } chunk) SetSubtreeExpanded(chunk, false, 0);
    }

    private static void SetSubtreeExpanded(ChunkViewModel node, bool expanded, int depth)
    {
        if (depth > 8) return;
        node.IsExpanded = expanded;
        foreach (var child in node.TVProperties)
            SetSubtreeExpanded(child, expanded, depth + 1);
    }

    private async void SaveDocumentAs(object? sender, RoutedEventArgs e) => await SaveActiveDocumentAsAsync();

    private async Task SaveActiveDocumentAsAsync()
    {
        if (activeReaderDocument is not { } document) return;
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save CR2W As",
                SuggestedFileName = Path.GetFileName(document.FilePath)
            });
            if (file?.TryGetLocalPath() is not { } path) return;
            if (!document.SaveSync(null, path))
            {
                viewModel.ReportError($"Failed to save {Path.GetFileName(path)}.");
                return;
            }
            viewModel.ProjectExplorer.Refresh();
            viewModel.ReportStatus($"Saved copy: {path}");
        }
        catch (Exception error) { viewModel.ReportError($"Save As failed: {error.Message}"); }
    }

    private async void SaveAllDocuments(object? sender, RoutedEventArgs e)
    {
        if (readerShell is not { } shell) return;
        var dirtyDocs = shell.DockedViews.OfType<RedDocumentViewModel>().Where(d => !d.IsReadOnly && d.IsDirty).ToArray();
        if (dirtyDocs.Length == 0)
        {
            viewModel.ReportStatus("All editable documents are already saved.");
            return;
        }
        var saved = 0;
        foreach (var doc in dirtyDocs)
        {
            try
            {
                await doc.Save(null);
                if (!doc.IsDirty) saved++;
            }
            catch (Exception error)
            {
                viewModel.ReportError($"Failed to save {Path.GetFileName(doc.FilePath)}: {error.Message}");
            }
        }
        UpdateReaderDocumentTitle(activeReaderDocument);
        viewModel.ProjectExplorer.Refresh();
        viewModel.ReportStatus($"Saved {saved} of {dirtyDocs.Length} modified document(s).");
    }

    private async Task<bool> ConfirmCloseDocumentAsync(RedDocumentViewModel document)
    {
        if (document.IsReadOnly || !document.IsDirty) return true;
        var choice = "cancel";
        var dialog = new Avalonia.Controls.Window
        {
            Title = "Unsaved Changes",
            Width = 420,
            Height = 150,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Avalonia.Media.Brush.Parse("#25272C")
        };
        var saveBtn = new Button { Content = "Save", IsDefault = true };
        var discardBtn = new Button { Content = "Don't Save" };
        var cancelBtn = new Button { Content = "Cancel", IsCancel = true };
        saveBtn.Click += (_, _) => { choice = "save"; dialog.Close(); };
        discardBtn.Click += (_, _) => { choice = "discard"; dialog.Close(); };
        cancelBtn.Click += (_, _) => { choice = "cancel"; dialog.Close(); };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Avalonia.Thickness(0, 14, 0, 0)
        };
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(discardBtn);
        buttons.Children.Add(saveBtn);
        var panel = new StackPanel { Margin = new Avalonia.Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = $"Save changes to '{Path.GetFileName(document.FilePath)}' before closing?",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap
        });
        panel.Children.Add(buttons);
        dialog.Content = panel;
        await dialog.ShowDialog(this);

        if (choice == "cancel") return false;
        if (choice == "save")
        {
            await document.Save(null);
            return !document.IsDirty;
        }
        return true;
    }

    public static (string? ArchivePath, int ResourceFilesCopied) PackProjectToDirectory(
        string projectRootPath,
        string modName,
        IHashService hashService,
        ILoggerService logger)
    {
        var modDir = Path.Combine(projectRootPath, "source", "archive");
        var resourcesDir = Path.Combine(projectRootPath, "source", "resources");
        var packedRoot = Path.Combine(projectRootPath, "packed");
        var hasArchiveFiles = Directory.Exists(modDir) && Directory.EnumerateFiles(modDir, "*", SearchOption.AllDirectories).Any();
        var hasResourceFiles = Directory.Exists(resourcesDir) && Directory.EnumerateFiles(resourcesDir, "*", SearchOption.AllDirectories).Any();

        if (!hasArchiveFiles && !hasResourceFiles)
            throw new InvalidOperationException("No files in source/archive or source/resources to pack.");

        string? archivePath = null;
        if (hasArchiveFiles)
        {
            var packedModDir = Path.Combine(packedRoot, "archive", "pc", "mod");
            Directory.CreateDirectory(packedModDir);
            archivePath = Path.Combine(packedModDir, modName + ".archive");
            var writer = new ArchiveWriter(hashService, logger);
            using var fs = new FileStream(archivePath, FileMode.Create, FileAccess.Write, FileShare.None);
            if (!writer.WriteArchive(new DirectoryInfo(modDir), fs))
                throw new IOException("ArchiveWriter failed to pack the mod.");
        }

        var copiedResources = 0;
        if (hasResourceFiles)
        {
            foreach (var srcFile in Directory.EnumerateFiles(resourcesDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(resourcesDir, srcFile);
                var dstFile = Path.Combine(packedRoot, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dstFile)!);
                File.Copy(srcFile, dstFile, overwrite: true);
                copiedResources++;
            }
        }

        return (archivePath, copiedResources);
    }

    public static int InstallPackedToGame(string packedRoot, string gameRoot)
    {
        if (!Directory.Exists(packedRoot))
            return 0;
        var isMacArchiveLayout = Directory.Exists(Path.Combine(gameRoot, "archive", "Mac"));
        var installed = 0;
        foreach (var srcFile in Directory.EnumerateFiles(packedRoot, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(packedRoot, srcFile);
            if (isMacArchiveLayout)
            {
                var normalized = rel.Replace('\\', '/');
                if (normalized.StartsWith("archive/pc/mod/", StringComparison.OrdinalIgnoreCase))
                    rel = Path.Combine("archive", "Mac", "mod", normalized["archive/pc/mod/".Length..]);
            }
            var dstFile = Path.Combine(gameRoot, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dstFile)!);
            File.Copy(srcFile, dstFile, overwrite: true);
            installed++;
        }
        return installed;
    }

    private void OpenPackedFolder(object? sender, RoutedEventArgs e)
    {
        if (!viewModel.HasProject || viewModel.ProjectRootPath is not { } rootPath) return;
        var packedRoot = Path.Combine(rootPath, "packed");
        Directory.CreateDirectory(packedRoot);
        try
        {
            if (OperatingSystem.IsMacOS())
                Process.Start(new ProcessStartInfo("open", $"\"{packedRoot}\"") { UseShellExecute = false });
            else if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{packedRoot}\"") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo("xdg-open", $"\"{packedRoot}\"") { UseShellExecute = false });
        }
        catch (Exception error) { viewModel.ReportError($"Could not open packed folder: {error.Message}"); }
    }

    private async void InstallMod(object? sender, RoutedEventArgs e)
    {
        if (!viewModel.HasProject || viewModel.ProjectRootPath is not { } rootPath)
        {
            viewModel.ReportError("Open or create a project before installing.");
            return;
        }
        if (viewModel.InstallationRoot is not { } gameRoot || !Directory.Exists(gameRoot))
        {
            viewModel.ReportError("Select a Cyberpunk 2077 installation (Choose Installation…) before installing the mod.");
            return;
        }
        try
        {
            var hashService = Locator.Current.GetService<IHashService>()
                ?? throw new InvalidOperationException("IHashService is unavailable.");
            var logger = Locator.Current.GetService<ILoggerService>()
                ?? throw new InvalidOperationException("ILoggerService is unavailable.");
            var modName = string.IsNullOrWhiteSpace(viewModel.ProjectName) ? "mod" : viewModel.ProjectName;
            viewModel.ReportStatus($"Packing and installing {modName}…");

            var count = await Task.Run(() =>
            {
                PackProjectToDirectory(rootPath, modName, hashService, logger);
                return InstallPackedToGame(Path.Combine(rootPath, "packed"), gameRoot);
            });

            viewModel.ReportStatus($"Installed {count} packed file(s) to {gameRoot}");
        }
        catch (Exception error)
        {
            viewModel.ReportError($"Install Mod failed: {error.Message}");
        }
    }

    private async Task ExportProjectFileAsync(string fullPath)
    {
        if (!File.Exists(fullPath) || viewModel.ProjectRootPath is not { } rootPath)
            return;
        try
        {
            var modTools = Locator.Current.GetService<IModTools>()
                ?? throw new InvalidOperationException("IModTools is unavailable.");
            var modDir = new DirectoryInfo(viewModel.ProjectModDirectory ?? Path.Combine(rootPath, "source", "archive"));
            var rawDir = new DirectoryInfo(Path.Combine(rootPath, "source", "raw"));
            rawDir.Create();

            var fileInfo = new FileInfo(fullPath);
            var baseDir = fullPath.StartsWith(modDir.FullName, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                ? modDir
                : fileInfo.Directory ?? modDir;

            var depotPath = readerSettings?.MaterialRepositoryPath;
            if (string.IsNullOrWhiteSpace(depotPath))
            {
                depotPath = Path.Combine(WolvenKit.App.Services.ISettingsManager.GetAppData(), "Depot");
                if (readerSettings is not null)
                    readerSettings.MaterialRepositoryPath = depotPath;
            }
            Directory.CreateDirectory(depotPath);

            var args = new GlobalExportArgs();
            args.Get<GeneralExportArgs>().MaterialRepositoryPath = depotPath;
            args.Get<MeshExportArgs>().MaterialRepo = depotPath;
            viewModel.ReportStatus($"Exporting {fileInfo.Name}…");
            var ok = await Task.Run(() => modTools.Export(fileInfo, args, baseDir, rawDir));
            viewModel.ProjectExplorer.Refresh();
            if (ok)
                viewModel.ReportStatus($"Exported {fileInfo.Name} to source/raw.");
            else
                viewModel.ReportError($"Export did not produce output for {fileInfo.Name}. Check Log for details.");
        }
        catch (Exception error)
        {
            viewModel.ReportError($"Export failed: {error.Message}");
        }
    }

    private async Task ImportProjectFileAsync(string fullPath)
    {
        if (!File.Exists(fullPath) || viewModel.ProjectRootPath is not { } rootPath)
            return;
        try
        {
            var modTools = Locator.Current.GetService<IModTools>()
                ?? throw new InvalidOperationException("IModTools is unavailable.");
            var modDir = new DirectoryInfo(viewModel.ProjectModDirectory ?? Path.Combine(rootPath, "source", "archive"));
            var rawDir = new DirectoryInfo(Path.Combine(rootPath, "source", "raw"));
            modDir.Create();

            var fileInfo = new FileInfo(fullPath);
            var baseDir = fullPath.StartsWith(rawDir.FullName, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                ? rawDir
                : fileInfo.Directory ?? rawDir;
            var rel = Path.GetRelativePath(baseDir.FullName, fileInfo.FullName);
            var rawRelative = new RedRelativePath(baseDir, rel);

            var args = new GlobalImportArgs();
            viewModel.ReportStatus($"Importing {fileInfo.Name}…");
            var ok = await Task.Run(() => modTools.Import(rawRelative, args, modDir));
            viewModel.ProjectExplorer.Refresh();
            if (ok)
                viewModel.ReportStatus($"Imported {fileInfo.Name} to source/archive.");
            else
                viewModel.ReportError($"Import did not produce output for {fileInfo.Name}. Check Log for details.");
        }
        catch (Exception error)
        {
            viewModel.ReportError($"Import failed: {error.Message}");
        }
    }

    private async Task CopyProjectRelativePathAsync(string fullPath)
    {
        if (Clipboard is null) return;
        var relative = viewModel.ProjectModDirectory is { } modDir &&
            fullPath.StartsWith(Path.GetFullPath(modDir) + Path.DirectorySeparatorChar,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            ? Path.GetRelativePath(modDir, fullPath).Replace('/', '\\')
            : (viewModel.ProjectRootPath is { } root ? Path.GetRelativePath(root, fullPath) : fullPath);
        await Clipboard.SetTextAsync(relative);
        viewModel.ReportStatus($"Copied relative path: {relative}");
    }

    private void RevealInFileManager(string fullPath)
    {
        try
        {
            if (OperatingSystem.IsMacOS())
                Process.Start(new ProcessStartInfo("open", $"-R \"{fullPath}\"") { UseShellExecute = false });
            else if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{fullPath}\"") { UseShellExecute = true });
            else
            {
                var dir = File.Exists(fullPath) ? Path.GetDirectoryName(fullPath)! : fullPath;
                Process.Start(new ProcessStartInfo("xdg-open", $"\"{dir}\"") { UseShellExecute = false });
            }
        }
        catch (Exception error) { viewModel.ReportError($"Could not open file manager: {error.Message}"); }
    }
}
