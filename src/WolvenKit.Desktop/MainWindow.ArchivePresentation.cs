using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using System.ComponentModel;
using WolvenKit.Application;
using WolvenKit.Presentation;

namespace WolvenKit.Desktop;

public partial class MainWindow
{
    private sealed record TreeAnchor(ScrollViewer Scroll, ScrollContentPresenter Viewport, FolderNode Node, double Y, long Intent);
    private TreeAnchor? archiveAnchor;
    private long treeScrollIntent;
    private ResourceKey? archiveFileSelection;

    private void ConnectArchivePresentation()
    {
        ResourceList.AddHandler(ContextRequestedEvent, SelectContextResource, RoutingStrategies.Tunnel);
        ArchiveTree.AddHandler(PointerWheelChangedEvent, (_, _) => treeScrollIntent++, RoutingStrategies.Tunnel);
        ArchiveTree.AddHandler(PointerPressedEvent, (_, _) => treeScrollIntent++, RoutingStrategies.Tunnel);
        ArchiveTree.AddHandler(KeyDownEvent, (_, _) => treeScrollIntent++, RoutingStrategies.Tunnel);
        ArchiveTree.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(ArchiveTree).Properties.IsLeftButtonPressed) treeScrollIntent++;
        }, RoutingStrategies.Tunnel);
        viewModel.ArchiveTreeUpdating += CaptureArchiveTreeAnchor;
        viewModel.ArchiveTreeUpdated += RestoreArchiveTreeAnchor;
        viewModel.ArchiveFilesUpdating += () => archiveFileSelection = (ResourceList.SelectedItem as WorkspaceResource)?.Key;
        viewModel.ArchiveFilesUpdated += () =>
        {
            if (ResourceList.SelectedItem is not null || archiveFileSelection is not { } key) return;
            ResourceList.SelectedItem = viewModel.Resources.FirstOrDefault(file => file.Key == key) ??
                viewModel.Resources.FirstOrDefault(file => file.Key.Hash == key.Hash);
        };
    }

    private void SelectContextResource(object? sender, ContextRequestedEventArgs e)
    {
        if (!e.TryGetPosition(ResourceList, out _) || e.Source is not Visual visual) return;
        var row = visual as ListBoxItem ?? visual.GetVisualAncestors().OfType<ListBoxItem>().FirstOrDefault();
        ResourceList.SelectedItem = row?.DataContext as WorkspaceResource;
    }

    private void ResourceMenuOpening(object? sender, CancelEventArgs e) =>
        e.Cancel = viewModel.IsBusy || ResourceList.SelectedItem is not WorkspaceResource;

    private async void AddResourceToMod(object? sender, RoutedEventArgs e)
    {
        var selected = ResourceList.SelectedItems?.OfType<WorkspaceResource>().ToArray() ?? [];
        if (selected.Length == 0 && ResourceList.SelectedItem is WorkspaceResource single)
            selected = [single];
        if (selected.Length == 0) return;
        foreach (var resource in selected)
            await AddReaderResourceToModAsync(resource);
        if (selected.Length > 1)
            viewModel.ReportStatus($"Added {selected.Length} resources to mod.");
    }

    private async void CopyResourceRelativePath(object? sender, RoutedEventArgs e)
    {
        if (ResourceList.SelectedItem is not WorkspaceResource resource) return;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(resource.Entry.Name);
            viewModel.ReportStatus($"Copied relative path: {resource.Entry.Name}");
        }
    }

    private async void FindCatalogUses(object? sender, RoutedEventArgs e) =>
        await FindCatalogRelationshipsAsync(DependencyDirection.UsedBy);

    private async void FindCatalogUsing(object? sender, RoutedEventArgs e) =>
        await FindCatalogRelationshipsAsync(DependencyDirection.Using);

    private Task FindCatalogRelationshipsAsync(DependencyDirection direction) =>
        ResourceList.SelectedItem is WorkspaceResource resource
            ? MeasureAssetBrowserAsync("catalog-dependencies", () => viewModel.FindCatalogDependenciesAsync(resource, direction))
            : Task.CompletedTask;

    private IEnumerable<Grid> VisibleArchiveHeaders() =>
        ArchiveTree.GetVisualDescendants().OfType<Grid>()
            .Where(header => header.Name == "ArchiveNodeHeader" && header.IsEffectivelyVisible);

    private void CaptureArchiveTreeAnchor()
    {
        archiveAnchor = null;
        if (!ArchiveTree.IsEffectivelyVisible) return;
        var scroll = ArchiveTree.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        var viewport = scroll?.GetVisualDescendants().OfType<ScrollContentPresenter>().FirstOrDefault();
        if (scroll is null || viewport is null) return;
        foreach (var header in VisibleArchiveHeaders())
        {
            if (header.DataContext is not FolderNode { IsDirectory: true } node ||
                header.TranslatePoint(default, viewport) is not { } point ||
                point.Y + header.Bounds.Height <= 0 || point.Y >= viewport.Bounds.Height) continue;
            if (archiveAnchor is null || point.Y < archiveAnchor.Y)
                archiveAnchor = new(scroll, viewport, node, point.Y, treeScrollIntent);
        }
    }

    private void RestoreArchiveTreeAnchor()
    {
        var anchor = archiveAnchor;
        if (anchor is null) return;
        var restored = false;
        void RestoreAfterLayout(object? sender, EventArgs args)
        {
            if (restored) return;
            restored = true;
            ArchiveTree.LayoutUpdated -= RestoreAfterLayout;
            if (!ReferenceEquals(archiveAnchor, anchor) || anchor.Intent != treeScrollIntent || !ArchiveTree.IsEffectivelyVisible) return;
            archiveAnchor = null;
            var header = VisibleArchiveHeaders().FirstOrDefault(item => ReferenceEquals(item.DataContext, anchor.Node));
            if (header?.TranslatePoint(default, anchor.Viewport) is not { } point) return;
            var delta = point.Y - anchor.Y;
            if (Math.Abs(delta) < 0.5) return;
            var offset = anchor.Scroll.Offset;
            anchor.Scroll.Offset = new Vector(offset.X, Math.Clamp(offset.Y + delta, 0,
                Math.Max(0, anchor.Scroll.Extent.Height - anchor.Scroll.Viewport.Height)));
        }
        ArchiveTree.LayoutUpdated += RestoreAfterLayout;
        // Batches that only change coverage may leave the geometry untouched.
        RequestAnimationFrame(_ => RequestAnimationFrame(_ => RestoreAfterLayout(null, EventArgs.Empty)));
    }

    private async void OpenSelectedResource(object? sender, RoutedEventArgs e) => await OpenResourceSelectionAsync();

    private async void OpenDoubleTappedResource(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual visual &&
            (visual is ListBoxItem || visual.GetVisualAncestors().OfType<ListBoxItem>().Any()))
            await OpenResourceSelectionAsync();
    }

    private async void OpenResourceOnEnter(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await OpenResourceSelectionAsync();
    }

    private async Task OpenResourceSelectionAsync()
    {
        if (!viewModel.IsBusy && ResourceList.SelectedItem is WorkspaceResource file)
            await MeasureAssetBrowserAsync("open-resource", () => OpenReaderDocumentAsync(file));
    }
}
