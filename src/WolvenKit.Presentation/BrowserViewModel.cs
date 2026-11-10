using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WolvenKit.Contracts;
namespace WolvenKit.Presentation;

public sealed class BrowserViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IArchiveService service;
    private CancellationTokenSource? currentOperation;
    private long generation;
    private bool isBusy;
    private string error = "", status = "Open a local .archive file to browse resources.", filter = "", path = "";
    private ArchiveListing? archive;
    private ResourceDocument? document;
    private IReadOnlyList<ResourceEntry> visibleEntries = [];
    public BrowserViewModel(IArchiveService service) { this.service = service; CancelCommand = new RelayCommand(() => currentOperation?.Cancel(), () => IsBusy); }
    public RelayCommand CancelCommand { get; }
    public bool IsBusy { get => isBusy; private set { if (SetProperty(ref isBusy, value)) { CancelCommand.NotifyCanExecuteChanged(); OnPropertyChanged(nameof(CanOpen)); } } }
    public bool CanOpen => !IsBusy;
    public string Error { get => error; private set { if (SetProperty(ref error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => Error.Length > 0;
    public string Status { get => status; private set => SetProperty(ref status, value); }
    public ArchiveListing? Archive { get => archive; private set { if (SetProperty(ref archive, value)) { OnPropertyChanged(nameof(ArchiveTitle)); OnPropertyChanged(nameof(HasArchive)); } } }
    public bool HasArchive => Archive is not null;
    public string ArchiveTitle => Archive?.Name ?? "Archive Resources";
    public ResourceDocument? Document { get => document; private set { if (SetProperty(ref document, value)) { OnPropertyChanged(nameof(DocumentTitle)); OnPropertyChanged(nameof(DocumentInfo)); OnPropertyChanged(nameof(Properties)); OnPropertyChanged(nameof(HasDocument)); OnPropertyChanged(nameof(Diagnostics)); } } }
    public bool HasDocument => Document is not null;
    public string DocumentTitle => Document?.Name ?? "Resource Properties";
    public string DocumentInfo => Document is null ? "Select a CR2W resource from the list." : $"{Document.RootType}   Buffers: {Document.BufferCount}   References: {Document.ImportCount}";
    public string Diagnostics => Document is null ? "" : string.Join("\n", Document.Diagnostics);
    public IReadOnlyList<PropertyNode> Properties => Document?.Properties ?? [];
    public IReadOnlyList<ResourceEntry> VisibleEntries { get => visibleEntries; private set { SetProperty(ref visibleEntries, value); OnPropertyChanged(nameof(ResourceCount)); } }
    public string ResourceCount => Archive is null ? "No archive open" : $"Showing {VisibleEntries.Count} of {Archive.Entries.Count}";
    public string Filter { get => filter; set { if (SetProperty(ref filter, value)) ApplyFilter(); } }
    public async Task OpenAsync(string archivePath)
    {
        var id = ++generation; currentOperation?.Cancel(); using var operation = new CancellationTokenSource(); currentOperation = operation;
        IsBusy = true; Error = ""; Document = null; Archive = null; VisibleEntries = []; Status = "Opening the archive and loading resource names…";
        try
        {
            var result = await service.OpenAsync(archivePath, operation.Token);
            if (id != generation) return;
            path = archivePath; Archive = result; ApplyFilter(); Status = $"Resources: {result.Entries.Count}. The archive is open read-only.";
        }
        catch (OperationCanceledException) { if (id == generation) Status = "Operation canceled."; }
        catch (Exception ex) { if (id == generation) { Error = ex.Message; Status = "Could not open the archive. Choose another file or try again."; } }
        finally { if (id == generation) { currentOperation = null; IsBusy = false; } }
    }
    public async Task SelectAsync(ResourceEntry entry)
    {
        if (Archive is null) return;
        var id = ++generation; currentOperation?.Cancel(); using var operation = new CancellationTokenSource(); currentOperation = operation;
        IsBusy = true; Error = ""; Document = null; Status = "Reading the resource…";
        try
        {
            var result = await service.ReadAsync(path, entry.Hash, operation.Token);
            if (id != generation) return; Document = result; Status = "Resource opened read-only.";
        }
        catch (OperationCanceledException) { if (id == generation) Status = "Read canceled. You can select the resource again."; }
        catch (Exception ex) { if (id == generation) { Error = ex.Message; Status = "Could not open the resource. Select another entry."; } }
        finally { if (id == generation) { currentOperation = null; IsBusy = false; } }
    }
    public void ReportError(string message) { Error = message; Status = "Operation failed."; }
    private void ApplyFilter() => VisibleEntries = Archive?.Entries.Where(e => e.Name.Contains(Filter, StringComparison.OrdinalIgnoreCase) || e.Hash.ToString().Contains(Filter, StringComparison.Ordinal)).ToArray() ?? [];
    public async ValueTask DisposeAsync() { ++generation; currentOperation?.Cancel(); await service.DisposeAsync(); }
}
