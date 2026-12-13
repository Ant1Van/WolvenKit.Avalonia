using DynamicData;
using WolvenKit.App.Services;
using WolvenKit.Application;
using WolvenKit.Common;

namespace WolvenKit.Desktop;

public partial class MainWindow
{
    private readonly ISettingsManager? readerSettings;
    private readonly IArchiveManagerLoader? readerArchiveLoader;
    private IReadOnlyList<ArchiveDescriptor> readerInstallationSources = [];

    private void RemoveReaderArchive(string path)
    {
        if (readerArchives is not { } manager)
            return;

        var archive = manager.Archives.Lookup(path);
        manager.Archives.Remove(path);
        if (archive.HasValue && archive.Value is IDisposable disposable)
            disposable.Dispose();
    }

    private async Task LoadReaderInstallationAsync()
    {
        if (readerArchives is not { } manager || readerSettings is not { } settings ||
            readerArchiveLoader is not { } loader || viewModel.HasError || viewModel.InstallationRoot is not { } root)
            return;

        var sources = viewModel.Archives.Where(archive => archive.Source != ArchiveSourceKind.Manual).ToArray();
        var executable = File.Exists(Path.Combine(root, "Cyberpunk2077.app", "Contents", "MacOS", "Cyberpunk2077"))
            ? Path.Combine(root, "Cyberpunk2077.app", "Contents", "MacOS", "Cyberpunk2077")
            : Path.Combine(root, "bin", "x64", "Cyberpunk2077.exe");
        settings.CP77ExecutablePath = executable;
        if (settings.IsHealthy())
            WolvenKit.Core.Compression.Oodle.Load(settings.GetRED4OodleDll());
        var changed = readerInstallationSources.Where(old =>
            !sources.Any(current => current.Path == old.Path && current.Stamp == old.Stamp)).ToArray();
        foreach (var archive in changed)
            RemoveReaderArchive(archive.Path);

        try
        {
            if (manager.IsManagerLoaded)
                await Task.Run(() => manager.LoadGameArchives(new FileInfo(executable)));
            else
                await loader.LoadArchiveManagerAsync();

            await Task.Run(() =>
            {
                var ignoredArchives = manager.GetIgnoredArchiveNames();
                manager.LoadModArchives(new FileInfo(executable), settings.AnalyzeModArchives, ignoredArchives);
                if (Directory.Exists(settings.ExtraModDirPath))
                    manager.LoadAdditionalModArchives(settings.ExtraModDirPath, settings.AnalyzeModArchives, ignoredArchives);
            });
            readerInstallationSources = sources;
            await viewModel.RefreshReaderAssetsAsync();
        }
        catch (Exception error)
        {
            viewModel.ReportError(error.Message);
        }
    }
}
