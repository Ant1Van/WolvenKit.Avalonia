using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Splat;
using WolvenKit.Presentation;
using WolvenKit.Projects;

namespace WolvenKit.Desktop;

public partial class ProjectExplorerView : UserControl
{
    private static readonly DataFormat<DraggedEntry> InternalEntry =
        DataFormat.CreateInProcessFormat<DraggedEntry>("wk-project-entry");
    private WorkbenchViewModel? workbench;
    private Action? showArchives;
    private Action<string>? openFile;
    private Action<string>? exportFile;
    private Action<string>? importFile;
    private Action<string>? convertToJson;
    private Action<string>? convertFromJson;
    private Action<string>? copyRelativePath;
    private Action<string>? revealInFileManager;
    private (PointerPressedEventArgs Press, Point Position, FolderNode Node, Guid Session)? drag;
    private bool connected;
    private bool preparing;
    private bool dragInProgress;

    public ProjectExplorerView()
    {
        InitializeComponent();
        FilesTree.AddHandler(TreeViewItem.ExpandedEvent, Expand);
        FilesTree.AddHandler(TreeViewItem.CollapsedEvent, Collapse);
        FilesTree.DoubleTapped += (_, _) =>
        {
            if (workbench is not null && Explorer.SelectedTree is { IsDirectory: false } node &&
                Explorer.ClipboardPath(node) is { } path)
                openFile?.Invoke(path);
        };
        FilesList.DoubleTapped += (_, _) =>
        {
            if (workbench is null || Explorer.SelectedList is not { } node)
                return;
            if (node.IsDirectory)
                Explorer.SelectFolder(node);
            else if (Explorer.ClipboardPath(node) is { } path)
                openFile?.Invoke(path);
        };
        WireEntries(FilesTree);
        WireEntries(FilesList);
        DetachedFromVisualTree += (_, _) => DisconnectChanges();
        AttachedToVisualTree += (_, _) => ConnectChanges();
        AddHandler(KeyDownEvent, HandleShortcut, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    internal void Connect(WorkbenchViewModel model, Action activateArchives, Action<string>? onOpenFile = null,
        Action<string>? onConvertToJson = null, Action<string>? onConvertFromJson = null,
        Action<string>? onCopyRelativePath = null, Action<string>? onRevealInFileManager = null,
        Action<string>? onExportFile = null, Action<string>? onImportFile = null)
    {
        workbench = model;
        showArchives = activateArchives;
        openFile = onOpenFile;
        exportFile = onExportFile;
        importFile = onImportFile;
        convertToJson = onConvertToJson;
        convertFromJson = onConvertFromJson;
        copyRelativePath = onCopyRelativePath;
        revealInFileManager = onRevealInFileManager;
        DataContext = model.ProjectExplorer;
        ConnectChanges();
    }

    private ProjectExplorerViewModel Explorer => workbench!.ProjectExplorer;
    private Window? Owner => TopLevel.GetTopLevel(this) as Window;
    private bool CanAct => workbench is { HasProject: true, IsBusy: false } && !preparing && Owner is not null;

    private void ConnectChanges()
    {
        if (workbench is null || connected) return;
        connected = true;
        Explorer.Changed += OnChanges;
        // A hidden tab can miss watcher notifications while detached.
        OnChanges(new ProjectChanges(Explorer.Session, [], Rescan: true));
    }

    private void DisconnectChanges()
    {
        if (workbench is null || !connected) return;
        connected = false;
        Explorer.Changed -= OnChanges;
    }

    private void OnChanges(ProjectChanges batch) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (connected && workbench is not null)
                Explorer.Reconcile(batch);
        }, DispatcherPriority.Background);

    private void WireEntries(ItemsControl control)
    {
        control.ContextMenu = new ContextMenu
        {
            ItemsSource = new[]
            {
                Menu("Open", OpenSelectedFile),
                Menu("Export (to raw)", ExportSelectedFile),
                Menu("Import (to archive)", ImportSelectedFile),
                Menu("Convert to JSON", ConvertSelectedToJson),
                Menu("Convert from JSON", ConvertSelectedFromJson),
                Menu("Copy Relative Path", CopySelectedRelativePath),
                Menu("Show in File Manager", RevealSelectedInFileManager),
                Menu("New Folder…", CreateFolder),
                Menu("New File…", CreateFile),
                Menu("Copy", Copy),
                Menu("Paste…", Paste),
                Menu("Rename…", Rename),
                Menu("Move…", Move),
                Menu("Delete (Move to Trash)…", Delete),
                Menu("Open in Asset Browser", Asset),
                Menu("Refresh", Refresh)
            }
        };
        control.AddHandler(PointerPressedEvent, (sender, e) => StartPointer(control, e),
            RoutingStrategies.Tunnel, handledEventsToo: true);
        control.AddHandler(PointerMovedEvent, DragIfMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        control.AddHandler(PointerReleasedEvent, (_, _) => drag = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        DragDrop.AddDragOverHandler(control, PreviewDrop);
        DragDrop.AddDropHandler(control, Drop);
    }

    private void OpenSelectedFile(object? sender, RoutedEventArgs args)
    {
        if (!CanAct) return;
        var selected = Explorer.SelectedList ?? Explorer.SelectedTree;
        if (selected is { IsDirectory: false } && Explorer.ClipboardPath(selected) is { } path)
            openFile?.Invoke(path);
    }

    private void ExportSelectedFile(object? sender, RoutedEventArgs args)
    {
        if (!CanAct) return;
        var selected = Explorer.SelectedList ?? Explorer.SelectedTree;
        if (selected is { IsDirectory: false } && Explorer.ClipboardPath(selected) is { } path)
            exportFile?.Invoke(path);
    }

    private void ImportSelectedFile(object? sender, RoutedEventArgs args)
    {
        if (!CanAct) return;
        var selected = Explorer.SelectedList ?? Explorer.SelectedTree;
        if (selected is { IsDirectory: false } && Explorer.ClipboardPath(selected) is { } path)
            importFile?.Invoke(path);
    }

    private void ConvertSelectedToJson(object? sender, RoutedEventArgs args)
    {
        if (!CanAct) return;
        var selected = Explorer.SelectedList ?? Explorer.SelectedTree;
        if (selected is { IsDirectory: false } && Explorer.ClipboardPath(selected) is { } path)
            convertToJson?.Invoke(path);
    }

    private void ConvertSelectedFromJson(object? sender, RoutedEventArgs args)
    {
        if (!CanAct) return;
        var selected = Explorer.SelectedList ?? Explorer.SelectedTree;
        if (selected is { IsDirectory: false } && Explorer.ClipboardPath(selected) is { } path)
            convertFromJson?.Invoke(path);
    }

    private void CopySelectedRelativePath(object? sender, RoutedEventArgs args)
    {
        if (!CanAct) return;
        var selected = Explorer.SelectedList ?? Explorer.SelectedTree;
        if (selected is not null && Explorer.ClipboardPath(selected) is { } path)
            copyRelativePath?.Invoke(path);
    }

    private void RevealSelectedInFileManager(object? sender, RoutedEventArgs args)
    {
        if (!CanAct) return;
        var selected = Explorer.SelectedList ?? Explorer.SelectedTree;
        if (selected is not null && Explorer.ClipboardPath(selected) is { } path)
            revealInFileManager?.Invoke(path);
    }

    private static MenuItem Menu(string label, EventHandler<RoutedEventArgs> action)
    {
        var item = new MenuItem { Header = label };
        item.Click += action;
        return item;
    }

    private void Expand(object? sender, RoutedEventArgs args)
    {
        if (workbench is not null && args.Source is TreeViewItem { DataContext: FolderNode node })
            Explorer.SetExpanded(node, true);
    }

    private void Collapse(object? sender, RoutedEventArgs args)
    {
        if (workbench is not null && args.Source is TreeViewItem { DataContext: FolderNode node })
            Explorer.SetExpanded(node, false);
    }

    private static FolderNode? HitNode(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>()
            .FirstOrDefault(item => item is ListBoxItem or TreeViewItem)?.DataContext as FolderNode;

    private void StartPointer(ItemsControl control, PointerPressedEventArgs args)
    {
        drag = null;
        if (!CanAct || dragInProgress || HitNode(args.Source) is not { IsPlaceholder: false, IsMore: false } node) return;
        var point = args.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed)
        {
            if (control is TreeView tree) tree.SelectedItem = node;
            else if (control is ListBox list) list.SelectedItem = node;
        }
        var onExpander = (args.Source as Visual)?.GetSelfAndVisualAncestors()
            .TakeWhile(visual => visual is not TreeViewItem).Any(visual => visual is ToggleButton) == true;
        if (point.Properties.IsLeftButtonPressed && !onExpander)
            drag = (args, point.Position, node, Explorer.Session);
    }

    private async void DragIfMoved(object? sender, PointerEventArgs args)
    {
        if (!CanAct || dragInProgress || drag is not { } start || start.Session != Explorer.Session) return;
        var point = args.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) { drag = null; return; }
        var distance = point.Position - start.Position;
        if (Math.Abs(distance.X) < 5 && Math.Abs(distance.Y) < 5) return;
        drag = null;
        dragInProgress = true;
        try
        {
            var data = CreateInternalDragData(start.Session, start.Node.Path);
            await DragDrop.DoDragDropAsync(start.Press, data, DragDropEffects.Copy | DragDropEffects.Move);
        }
        catch (Exception e) { workbench!.ReportError(e.Message); }
        finally { dragInProgress = false; }
    }

    private static DataTransfer CreateInternalDragData(Guid session, string path)
    {
        // AvaloniaNative does not export in-process formats. AppKit needs a writable
        // pasteboard type on the same item; the actual project entry stays in-process.
        var item = DataTransferItem.CreateText("WolvenKit project item");
        item.Set(InternalEntry, new DraggedEntry(session, path));
        var data = new DataTransfer();
        data.Add(item);
        return data;
    }

    private void PreviewDrop(object? sender, DragEventArgs args)
    {
        var effect = DragDropEffects.None;
        if (CanAct)
        {
            var item = args.DataTransfer.TryGetValue(InternalEntry);
            if (item is not null && item.Session == Explorer.Session)
                effect = args.KeyModifiers.HasFlag(KeyModifiers.Control) ? DragDropEffects.Copy : DragDropEffects.Move;
            else if (item is null && args.DataTransfer.Contains(DataFormat.File))
                effect = DragDropEffects.Copy;
        }
        args.DragEffects &= effect;
        args.Handled = true;
    }

    private async void Drop(object? sender, DragEventArgs args)
    {
        PreviewDrop(sender, args);
        if (args.DragEffects == DragDropEffects.None) return;
        var target = Explorer.DestinationFolder(HitNode(args.Source));
        var session = Explorer.Session;
        var copy = args.DragEffects == DragDropEffects.Copy;
        var item = args.DataTransfer.TryGetValue(InternalEntry);
        ProjectMutation[] requests;
        if (item is not null)
        {
            if (item.Session != session) return;
            var destination = target + "/" + Path.GetFileName(item.Path);
            if (!copy && destination == item.Path) return;
            requests = [new(copy ? ProjectMutationKind.Copy : ProjectMutationKind.Move, item.Path, destination)];
        }
        else
        {
            requests = (args.DataTransfer.TryGetFiles() ?? [])
                .Select(file => file.TryGetLocalPath()).OfType<string>()
                .Select(path => new ProjectMutation(ProjectMutationKind.ExternalCopy, path,
                    target + "/" + Path.GetFileName(path))).ToArray();
            if (requests.Length == 0) { workbench!.ReportError("The drop contains no local files."); return; }
        }
        await RunPlan(requests, session);
    }

    private async void CreateFolder(object? sender, RoutedEventArgs args)
    {
        if (!CanAct) return;
        var session = Explorer.Session;
        var parent = Explorer.DestinationFolder(Explorer.Selection);
        if (await PromptName("New Folder", "", "Folder name") is { } name)
            await RunPlan([new(ProjectMutationKind.CreateFolder, parent + "/" + name)], session);
    }

    private async void CreateFile(object? sender, RoutedEventArgs args)
    {
        if (!CanAct || Owner is null || workbench?.ProjectRootPath is not { } rootPath) return;
        try
        {
            var targetFolder = Explorer.DestinationFolder(Explorer.Selection);
            var settings = Splat.Locator.Current.GetService<WolvenKit.App.Services.ISettingsManager>();
            var vm = new WolvenKit.App.ViewModels.Dialogs.NewFileViewModel(
                rootPath,
                workbench.ProjectName,
                authorName: settings?.ModderName,
                targetFolderRelative: targetFolder)
            {
                UseAuthorNameAsSubfolder = settings?.UseAuthorNameAsSubfolder == true
            };
            var dialog = new NewFileDialog(vm);
            await dialog.ShowDialog(Owner);
            if (dialog.CreatedFilePath is { } createdPath)
            {
                Explorer.Refresh();
                workbench.ReportStatus($"Created: {Path.GetRelativePath(rootPath, createdPath)}");
                openFile?.Invoke(createdPath);
            }
        }
        catch (Exception error)
        {
            workbench.ReportError($"Create file failed: {error.Message}");
        }
    }

    private async void Rename(object? sender, RoutedEventArgs args)
    {
        if (!CanAct || Explorer.Selection is not { IsMore: false, IsPlaceholder: false } item) return;
        var session = Explorer.Session;
        var folder = item.Path[..Math.Max(0, item.Path.LastIndexOf('/'))];
        if (await PromptName("Rename", Path.GetFileName(item.Path), "New name") is { } name)
        {
            if (name.Contains('/') || name.Contains((char)92))
            {
                workbench!.ReportError("Enter one file or folder name. Use Move to change directories.");
                return;
            }
            await RunPlan([new(ProjectMutationKind.Rename, item.Path, folder + "/" + name)], session);
        }
    }

    private async void Move(object? sender, RoutedEventArgs args)
    {
        if (!CanAct || Explorer.Selection is not { IsMore: false, IsPlaceholder: false } item) return;
        var session = Explorer.Session;
        if (await PromptName("Move", item.Path, "Destination path relative to the project root") is { } destination)
            await RunPlan([new(ProjectMutationKind.Move, item.Path, destination)], session);
    }

    private async void Delete(object? sender, RoutedEventArgs args)
    {
        if (!CanAct || Explorer.Selection is not { IsMore: false, IsPlaceholder: false } item) return;
        await RunPlan([new(ProjectMutationKind.Trash, item.Path)], Explorer.Session);
    }

    private async void Copy(object? sender, RoutedEventArgs args)
    {
        if (!CanAct || Explorer.Selection is not { IsMore: false, IsPlaceholder: false } item || Owner?.Clipboard is not { } clipboard)
            return;
        try
        {
            if (Explorer.ClipboardPath(item) is { } path) await clipboard.SetTextAsync(path);
        }
        catch (Exception e) { workbench!.ReportError(e.Message); }
    }

    private async void Paste(object? sender, RoutedEventArgs args)
    {
        if (!CanAct || Owner?.Clipboard is not { } clipboard) return;
        var session = Explorer.Session;
        var target = Explorer.DestinationFolder(Explorer.Selection);
        try
        {
            var path = await clipboard.TryGetTextAsync();
            if (session != Explorer.Session) return;
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            {
                workbench!.ReportError("The clipboard must contain an absolute local file path.");
                return;
            }
            await RunPlan([Explorer.Paste(path, target)], session);
        }
        catch (Exception e) { workbench!.ReportError(e.Message); }
    }

    private async void Asset(object? sender, RoutedEventArgs args)
    {
        if (!CanAct || Explorer.Selection is not { } item) return;
        if (Explorer.DepotPath(item) is null)
        {
            workbench!.ReportError("Select a file under the project's Archive section.");
            return;
        }
        if (await workbench!.FindProjectResourceAsync(item)) showArchives?.Invoke();
    }

    private async void Refresh(object? sender, RoutedEventArgs args)
    {
        if (CanAct) await workbench!.RefreshProjectAsync();
    }

    private void Up(object? sender, RoutedEventArgs args) => Explorer.Up();
    private void Next(object? sender, RoutedEventArgs args) => Explorer.TurnPage(1);
    private void Previous(object? sender, RoutedEventArgs args) => Explorer.TurnPage(-1);

    private void HandleShortcut(object? sender, KeyEventArgs args)
    {
        if (!CanAct || args.Source is TextBox) return;
        if (args.Key == Key.F2) Rename(sender, args);
        else if (args.Key == Key.F7) CreateFolder(sender, args);
        else if (args.KeyModifiers.HasFlag(KeyModifiers.Control) || args.KeyModifiers.HasFlag(KeyModifiers.Meta))
        {
            if (args.Key == Key.C) Copy(sender, args);
            else if (args.Key == Key.V) Paste(sender, args);
            else return;
        }
        else return;
        args.Handled = true;
    }

    private async Task RunPlan(ProjectMutation[] requests, Guid session)
    {
        if (!CanAct || session != Explorer.Session) return;
        preparing = true;
        try
        {
            var model = workbench!;
            if (await model.PreviewProjectAsync(requests) is not { } plan || session != Explorer.Session) return;
            var details = new StackPanel { Spacing = 6 };
            var choices = new Dictionary<int, ComboBox>();
            foreach (var item in plan.Items)
            {
                details.Children.Add(Line(Describe(item)));
                if (item.State == ProjectItemState.Conflict)
                {
                    var choice = new ComboBox { ItemsSource = new[] { "Skip", "Keep Both" }, SelectedIndex = 0,
                        HorizontalAlignment = HorizontalAlignment.Left };
                    choices.Add(item.Id, choice);
                    details.Children.Add(choice);
                    details.Children.Add(Line("Replace is unavailable because safe replacement has not been verified."));
                }
            }
            if (plan.Items.Count == 0) details.Children.Add(Line("There are no changes to apply."));
            var warning = plan.Items.Any(item => item.ChangesDepotPath);
            if (warning)
            {
                details.Children.Insert(0, Line("Moving or renaming these archive paths will not update references inside CR2W or other resources."));
            }

            var canApply = plan.Items.Any(row => row.State is ProjectItemState.Ready or ProjectItemState.Conflict);
            if (!await Dialog("Project changes", details, canApply ? "Apply" : null) || session != Explorer.Session) return;
            var decisions = choices.ToDictionary(row => row.Key, row => row.Value.SelectedIndex == 1
                ? ProjectConflictDecision.KeepBoth : ProjectConflictDecision.Skip);
            var result = await model.ApplyProjectAsync(plan, decisions, warning);
            if (result is not null && session == Explorer.Session && result.Items.Any(item => item.State != ProjectItemState.Applied))
            {
                var lines = new StackPanel { Spacing = 6 };
                lines.Children.Add(Line(model.Status));
                foreach (var item in result.Items) lines.Children.Add(Line(Describe(item)));
                await Dialog("Project changes result", lines, null);
            }
        }
        catch (Exception e) { workbench!.ReportError(e.Message); }
        finally { preparing = false; }
    }

    private async Task<string?> PromptName(string title, string value, string prompt)
    {
        var input = new TextBox { Text = value, PlaceholderText = prompt };
        var form = new StackPanel { Spacing = 6, Children = { Line(prompt), input } };
        return await Dialog(title, form, "Preview") && !string.IsNullOrWhiteSpace(input.Text) ? input.Text : null;
    }

    private Task<bool> Dialog(string title, Control body, string? accept)
    {
        var owner = Owner;
        if (owner is null) return Task.FromResult(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var window = new Window { Title = title, Width = 560, MaxHeight = 640, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
        var cancel = new Button { Content = accept is null ? "Close" : "Cancel", IsCancel = true };
        cancel.Click += (_, _) => window.Close(false);
        buttons.Children.Add(cancel);
        if (accept is not null)
        {
            var proceed = new Button { Content = accept, IsDefault = true };
            proceed.Click += (_, _) => window.Close(true);
            buttons.Children.Add(proceed);
        }
        var layout = new DockPanel { Margin = new Thickness(18), LastChildFill = true };
        buttons.Margin = new Thickness(0, 14, 0, 0);
        DockPanel.SetDock(buttons, Avalonia.Controls.Dock.Bottom);
        layout.Children.Add(buttons);
        layout.Children.Add(new ScrollViewer { Content = body, MaxHeight = 490 });
        window.Content = layout;
        return window.ShowDialog<bool>(owner);
    }

    private static TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static string Describe(ProjectOperationItem item)
    {
        var file = item.Kind is ProjectMutationKind.Copy or ProjectMutationKind.ExternalCopy or ProjectMutationKind.Move or ProjectMutationKind.Rename
            ? $"{item.Source} → {item.Destination}" : item.Destination ?? item.Source;
        var result = $"{item.Kind} · {file}";
        if (item.State != ProjectItemState.Ready) result += $" · {item.State}";
        if (item.Reason is { Length: > 0 }) result += $" · {item.Reason}";
        if (item.RecoveryPath is { Length: > 0 }) result += $" · Recovery path {item.RecoveryPath}";
        return result;
    }

    private sealed record DraggedEntry(Guid Session, string Path);
}
