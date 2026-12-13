using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using WolvenKit.Relationships;

namespace WolvenKit.Desktop;

public partial class MainWindow
{
    private readonly RelationshipSnapshotStore? relationshipStore;
    private static readonly HttpClient RelationshipDownloads = new() { Timeout = TimeSpan.FromMinutes(10) };

    private async void ImportRelationships(object? sender, RoutedEventArgs e)
    {
        if (viewModel.IsBusy || !TryRelationshipStore(out var store)) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Import WolvenKit Resources 2.3.0",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Relationship database") { Patterns = ["*.zip", "*.kark", "*.db"] }]
            });
            if (files.SingleOrDefault()?.TryGetLocalPath() is not { } path) return;
            await viewModel.RunRelationshipMaintenanceAsync(async token =>
            {
                await store.ImportResourceFileAsync(path, ResourcesDecoder(), text => ReportRelationshipProgress(text), token);
                return "WolvenKit Resources installed and indexed for offline dependency lookup. " + store.RecoveryNotice;
            });
        }
        catch (Exception error) { viewModel.ReportError(error.Message); }
    }

    private async void DownloadRelationships(object? sender, RoutedEventArgs e)
    {
        if (viewModel.IsBusy || !TryRelationshipStore(out var store)) return;
        try
        {
            await viewModel.RunRelationshipMaintenanceAsync(async token =>
            {
                await store.InstallResourcesAsync(RelationshipDownloads, ResourcesDecoder(), ReportRelationshipProgress, token);
                return "Resources downloaded, decoded, indexed and installed for offline use. " + store.RecoveryNotice;
            });
        }
        catch (Exception error) { viewModel.ReportError(error.Message); }
    }

    private static ResourcesKarkDecoder ResourcesDecoder() =>
        new(WolvenKit.Codec.NativeCodecBackendFactory.ResolveLibraryPath(), WolvenKit.Core.Compression.Oodle.Decompress);

    private void ReportRelationshipProgress(string message) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => viewModel.Status = message);

    private bool TryRelationshipStore(out RelationshipSnapshotStore store)
    {
        if (relationshipStore is { } available)
        {
            store = available;
            return true;
        }
        store = null!;
        viewModel.ReportError("Wolvenkit-Resources storage is unavailable on this platform or Keychain session.");
        return false;
    }
}
