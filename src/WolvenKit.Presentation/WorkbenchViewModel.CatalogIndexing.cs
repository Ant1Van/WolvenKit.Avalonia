using CommunityToolkit.Mvvm.ComponentModel;
using WolvenKit.Application;

namespace WolvenKit.Presentation;

public sealed partial class WorkbenchViewModel
{
    private CancellationTokenSource? catalogIndexing;
    private bool autoIndex;
    private bool indexFinished;
    [ObservableProperty] private string catalogIndexStatus = "";

    public void StartCatalogIndexing()
    {
        if (workspace.UsesReaderArchives || workspace.Installation is null) return;
        autoIndex = true;
        indexFinished = false;
        TryStartCatalogIndexing();
    }

    private void TryStartCatalogIndexing()
    {
        if (!autoIndex || indexFinished || IsBusy || catalogIndexing is not null) return;
        if (Documents.Count != 0)
        {
            CatalogIndexStatus = "CR2W Inspector is using the archive Worker. Indexing resumes when the last document closes.";
            return;
        }
        var cancel = new CancellationTokenSource();
        catalogIndexing = cancel;
        CancelCommand.NotifyCanExecuteChanged();
        _ = IndexCatalogAsync(cancel);
    }

    private async Task IndexCatalogAsync(CancellationTokenSource cancel)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancel.Token);
            var coverage = await workspace.IndexInstallationAsync(
                (ready, total) =>
                {
                    CatalogIndexStatus = $"Game installation · {ready}/{total} archives indexed";
                    ScheduleArchiveFolderRefresh();
                }, cancel.Token, pauseForDocuments: true);
            cancel.Token.ThrowIfCancellationRequested();
            CatalogIndexStatus = $"{coverage.State} · {coverage.Detail}";
            indexFinished = !coverage.CanContinue;
            ScheduleArchiveFolderRefresh();
        }
        catch (OperationCanceledException)
        {
            if (!autoIndex) CatalogIndexStatus = "Background archive indexing canceled. Rescan to resume.";
        }
        catch (Exception error)
        {
            indexFinished = true;
            CatalogIndexStatus = $"Archive indexing stopped · {error.Message}";
        }
        finally
        {
            catalogIndexing = null;
            cancel.Dispose();
            CancelCommand.NotifyCanExecuteChanged();
            TryStartCatalogIndexing();
        }
    }

    private void CancelActiveWork()
    {
        if (operation is not null)
        {
            operation.Cancel();
            return;
        }
        autoIndex = false;
        catalogIndexing?.Cancel();
    }
}
