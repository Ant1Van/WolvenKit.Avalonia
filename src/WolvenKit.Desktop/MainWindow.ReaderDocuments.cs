using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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

        if (modifiers is not null)
        {
            AddHandler(KeyDownEvent, (_, e) => modifiers.OnKeystateChanged(e), RoutingStrategies.Tunnel);
            AddHandler(KeyUpEvent, (_, e) => modifiers.OnKeystateChanged(e), RoutingStrategies.Tunnel);
        }
    }

    private async Task AddReaderResourceToModAsync(WorkspaceResource selection)
    {
        if (readerArchives is not { } manager)
            return;
        if (!viewModel.HasProject || string.IsNullOrEmpty(viewModel.ProjectLocation))
        {
            viewModel.ReportError("Open or create a project before adding a resource to the mod.");
            return;
        }
        var modDir = Path.Combine(viewModel.ProjectLocation, "source", "archive");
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
        ReaderDocumentTitle.Text = document?.FilePath ?? "Resource Properties";
        ReaderDocumentInfo.Text = file is null ? "Select a resource to inspect its read-only CR2W data."
            : $"{file.RootChunk.GetType().Name} · CR2W {file.MetaData.Version} · Buffers: {file.Info.BufferInfo.Length} · Reference slots: {file.Info.ImportInfo.Length}";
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
        ReaderReload.IsEnabled = ReaderClose.IsEnabled = document is not null;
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

    private void CloseDocument(object? sender, RoutedEventArgs e)
    {
        if (readerShell is not { ActiveDocument: RedDocumentViewModel document } shell)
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
}
