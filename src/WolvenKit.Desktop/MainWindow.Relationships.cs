using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using WolvenKit.Relationships;

namespace WolvenKit.Desktop;

public partial class MainWindow
{
    private readonly RelationshipSnapshotStore? relationshipStore;
    private static readonly HttpClient RelationshipDownloads = new() { Timeout = TimeSpan.FromMinutes(10) };

    private async void RetryLiveDependencies(object? sender, RoutedEventArgs e) => await viewModel.RetryLiveDependenciesAsync();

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
                return "WolvenKit Resources installed and indexed. Build local coverage to confirm current archive relationships. " + store.RecoveryNotice;
            });
        }
        catch (Exception error) { viewModel.ReportError(error.Message); }
    }

    private async void DownloadRelationships(object? sender, RoutedEventArgs e)
    {
        if (viewModel.IsBusy || !TryRelationshipStore(out var store)) return;
        await viewModel.RunRelationshipMaintenanceAsync(async token =>
        {
            await store.InstallResourcesAsync(RelationshipDownloads, ResourcesDecoder(), ReportRelationshipProgress, token);
            return "Resources downloaded, decoded, indexed and installed for offline use. " + store.RecoveryNotice;
        });
    }

    private static ResourcesKarkDecoder ResourcesDecoder()
    {
        var rid = System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
        var library = OperatingSystem.IsMacOS() ? "libwkcodec.dylib" : OperatingSystem.IsWindows() ? "wkcodec.dll" : "libwkcodec.so";
        return new(Path.Combine(AppContext.BaseDirectory, "worker", "native", rid, library));
    }

    private void ReportRelationshipProgress(string message) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => viewModel.Status = message);

    private async void UpdateInstallationRelationships(object? sender, RoutedEventArgs e)
    {
        if (viewModel.IsBusy || !TryRelationshipStore(out var store)) return;
        if (viewModel.RelationshipSources().Count == 0)
        {
            viewModel.ReportError("Choose the game installation or connect an archive first.");
            return;
        }
        await viewModel.RunRelationshipMaintenanceAsync(async token =>
        {
            var result = await store.GenerateInstallationAsync(viewModel.RelationshipSources,
                viewModel.GenerateArchiveRelationshipsAsync, ReportRelationshipProgress, token);
            return $"Relationship update complete · {result.Total} archives · {result.Built} updated · {result.Reused} unchanged · {result.Incomplete:N0} incomplete resources in updated archives. Unchanged coverage is retained. {store.RecoveryNotice}";
        });
    }

    private async void RestoreRelationships(object? sender, RoutedEventArgs e)
    {
        if (viewModel.IsBusy || !TryRelationshipStore(out var store)) return;
        await viewModel.RunRelationshipMaintenanceAsync(async token =>
        {
            await store.RestorePreviousAsync(token);
            return store.Status;
        });
    }

    private async void GenerateRelationships(object? sender, RoutedEventArgs e)
    {
        if (viewModel.IsBusy || !TryRelationshipStore(out var store)) return;
        if (viewModel.SelectedArchive is not { } selected)
        {
            viewModel.ReportError("Select the source archive before generating its relationship snapshot.");
            return;
        }
        await viewModel.RunRelationshipMaintenanceAsync(async token =>
        {
            var progress = new Progress<(int Read, int Total)>(value =>
                viewModel.Status = $"Reading imports in {selected.Name} · {value.Read:N0}/{value.Total:N0}");
            var result = await store.GenerateAsync(selected.Id, viewModel.GenerateArchiveRelationshipsAsync,
                (read, total) => ((IProgress<(int, int)>)progress).Report((read, total)), token);
            return $"Relationship snapshot saved · {result.Read:N0}/{result.Total:N0} resources · {result.Incomplete:N0} partial or unreadable. {store.RecoveryNotice}";
        });
    }

    private bool TryRelationshipStore(out RelationshipSnapshotStore store)
    {
        if (relationshipStore is { } available)
        {
            store = available;
            return true;
        }
        store = null!;
        viewModel.ReportError("Authenticated relationship storage is unavailable on this platform or Keychain session. The live Worker remains available according to platform policy.");
        return false;
    }
}
