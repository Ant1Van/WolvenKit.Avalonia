using WolvenKit.Application;
using WolvenKit.Contracts;
using WolvenKit.Presentation;
using WolvenKit.Projects;
using Xunit;
namespace WolvenKit.Tests;

public class WorkbenchTests
{
    [Fact]
    public async Task SelectionRebindingCannotReenterDocumentActivationNotifications()
    {
        var folder=Path.Combine(AppContext.BaseDirectory,"phase2-inputs",Guid.NewGuid().ToString());Directory.CreateDirectory(folder);
        var path=Path.Combine(folder,"fixture.archive");File.WriteAllBytes(path,[0]);
        await using var vm=new WorkbenchViewModel(new ArchiveWorkspace(new PositiveGateway()),new ProjectStore([]));
        await vm.AddArchiveAsync(path);
        var notifications=0;
        vm.PropertyChanged+=async(_,e)=>
        {
            if(e.PropertyName==nameof(vm.Documents)&&vm.SelectedDocument is {} selected)
            {
                notifications++;
                if(notifications<4)await vm.ActivateDocumentAsync(selected);
            }
        };
        await vm.OpenResourceAsync(vm.Resources[0]);
        Assert.Equal(1,notifications);
    }
    [Fact]
    public async Task DocumentControlsExposeLoadingAndDisableActionsUntilCanceled()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "phase2-inputs", Guid.NewGuid().ToString());
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "fixture.archive");
        File.WriteAllBytes(path, [0]);
        var gateway = new PositiveGateway { HoldRead = true };
        await using var vm = new WorkbenchViewModel(new ArchiveWorkspace(gateway), new ProjectStore([]));
        await vm.AddArchiveAsync(path);
        var open = vm.OpenResourceAsync(vm.Resources[0]);
        await gateway.Reading.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var loading = vm.DocumentInfo;
        var canOperate = vm.CanOperate;
        var canCancel = vm.CancelCommand.CanExecute(null);
        vm.CancelCommand.Execute(null);
        await open.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Contains("Loading", loading);
        Assert.False(canOperate);
        Assert.True(canCancel);
        Assert.True(vm.CanOperate);
        var tab = Assert.Single(vm.Documents);
        gateway.HoldRead = false;
        await vm.ActivateDocumentAsync(tab);
        Assert.Equal(DocumentState.Ready, tab.State);
    }

    [Fact]
    public async Task RapidTabSelectionCannotReplaceAnInFlightDocumentAndCanRetryAfterCancel()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "phase2-inputs", Guid.NewGuid().ToString());
        Directory.CreateDirectory(folder);
        var firstPath = Path.Combine(folder, "a.archive");
        var secondPath = Path.Combine(folder, "b.archive");
        File.WriteAllBytes(firstPath, [0]);
        File.WriteAllBytes(secondPath, [0]);
        var gateway = new PositiveGateway();
        await using var vm = new WorkbenchViewModel(new ArchiveWorkspace(gateway), new ProjectStore([]));
        await vm.AddArchiveAsync(firstPath);
        await vm.OpenResourceAsync(vm.Resources[0]);
        var first = vm.SelectedDocument!;
        await vm.AddArchiveAsync(secondPath);
        gateway.HoldRead = true;
        var opening = vm.OpenResourceAsync(vm.Resources[0]);
        var second = vm.SelectedDocument!;
        Assert.NotSame(first, second);
        Assert.Equal(DocumentState.Loading, second.State);
        Assert.False(vm.CanOperate);
        await vm.ActivateDocumentAsync(first);
        Assert.Same(second, vm.SelectedDocument);

        vm.CancelCommand.Execute(null);
        await opening.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(vm.CanOperate);
        await vm.ActivateDocumentAsync(first);
        Assert.Same(first, vm.SelectedDocument);
        gateway.HoldRead = false;
        await vm.ActivateDocumentAsync(second);
        Assert.Same(second, vm.SelectedDocument);
        Assert.Equal(DocumentState.Ready, second.State);
    }

    private sealed class PositiveGateway:IArchiveQueryService
    {
        public Task<ArchivePage> QueryAsync(string path,ArchiveQuery query,CancellationToken token)=>Task.FromResult(new ArchivePage("fixture.archive",1,1,0,[new(1,"base/test.ent",1,".ent")],[],0));
        internal bool HoldRead { get; set; }
        internal TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token)
        {
            Reading.TrySetResult();
            if (HoldRead) await Task.Delay(Timeout.Infinite, token);
            return new("base/test.ent", "Fixture", [], [], 0, 0);
        }
        public Task<ArchiveListing> OpenAsync(string path,CancellationToken token)=>throw new NotSupportedException();
        public Task ReleaseAsync(CancellationToken token=default)=>Task.CompletedTask;
        public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
    }
    [Fact]
    public async Task InvalidProjectAndArchiveErrorsReleaseBusyState()
    {
        await using var vm = new WorkbenchViewModel(new ArchiveWorkspace(new Gateway()), new ProjectStore([]));
        await vm.OpenProjectAsync(Path.Combine(AppContext.BaseDirectory, "missing.cpmodproj")); Assert.NotEmpty(vm.Error); Assert.False(vm.IsBusy);
        await vm.AddArchiveAsync(Path.Combine(AppContext.BaseDirectory, "missing.archive")); Assert.Contains("fixture", vm.Error); Assert.False(vm.IsBusy); Assert.Empty(vm.Archives);
    }
    [Fact]
    public async Task ProjectPanelUsesProjectServiceAndCanSaveExplicitMetadata()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "phase2-inputs", Guid.NewGuid().ToString(), "Example.cpmodproj");
        await using var vm = new WorkbenchViewModel(new ArchiveWorkspace(new Gateway()), new ProjectStore([]));
        await ProjectFixture.CreateAsync(new ProjectStore([]), path, new("Example", "Example"));
        await vm.OpenProjectAsync(path); Assert.Empty(vm.Error); Assert.Equal("Example", vm.ProjectName); Assert.Single(vm.ProjectFolders);
        var draft = vm.BeginProjectSettings()!;
        draft.Author = "Updated"; draft.Version = "2";
        Assert.True(await vm.SaveProjectSettingsAsync(draft));
        Assert.Empty(vm.Error);
        Assert.Equal("Updated", (await new ProjectStore([]).OpenAsync(path)).Metadata.Author);
        vm.CloseProject(); Assert.Equal("No project open", vm.ProjectName);
    }
    [Fact]
    public async Task SettingsDraftPreservesInertHistoryAndOnlyChangesTheCapturedProjectOnSave()
    {
        using var directory = new Checkpoint4Fixture("wk-settings-");
        var path = Path.Combine(directory.Path, "Example.cpmodproj");
        const string xml = """
            <CP77Mod future="keep">
              <Name>Example</Name><FutureField>data</FutureField>
              <OpenProjectFiles>C:\Outside\x.ent</OpenProjectFiles>
              <OpenProjectFiles>../../external.ent</OpenProjectFiles>
              <OpenProjectFiles>archive/local.ent</OpenProjectFiles>
              <OpenProjectFiles>archive/local.ent</OpenProjectFiles>
            </CP77Mod>
            """;
        await File.WriteAllTextAsync(path, xml);
        var store = new ProjectStore([]);
        await using var vm = new WorkbenchViewModel(new ArchiveWorkspace(new Gateway()), store);
        await vm.OpenProjectAsync(path);
        Assert.Empty(vm.Error);
        var draft = vm.BeginProjectSettings()!;
        draft.ModName = "Uncommitted";
        draft.ModIoId = "2147483648";
        Assert.False(await vm.SaveProjectSettingsAsync(draft));
        Assert.Equal("Example", store.Current!.Metadata.ModName);
        Assert.Equal(xml, File.ReadAllText(path));

        draft.ModIoId = "-2";
        draft.Email = "legacy-email";
        draft.Version = "Nightly";
        draft.ModIoLogo = "logo.png";
        Assert.True(await vm.SaveProjectSettingsAsync(draft));
        var saved = System.Xml.Linq.XDocument.Load(path).Root!;
        Assert.Equal("keep", (string?)saved.Attribute("future"));
        Assert.Equal("data", (string?)saved.Element("FutureField"));
        Assert.Equal(new[] { @"C:\Outside\x.ent", "../../external.ent", "archive/local.ent", "archive/local.ent" },
            saved.Elements("OpenProjectFiles").Select(element => element.Value));
        Assert.Equal(-2, store.Current!.Metadata.ModIoId);
        Assert.Equal("legacy-email", store.Current.Metadata.Email);
        var stale = vm.BeginProjectSettings()!;
        await File.AppendAllTextAsync(path, "\n");
        stale.ModName = "Retry me";
        Assert.False(await vm.SaveProjectSettingsAsync(stale));
        Assert.Equal("Retry me", stale.ModName);
    }

    [Fact]
    public async Task RecentRecordsOnlyOpenedProjectsAndHistoryFailureLeavesProjectOpen()
    {
        using var fixture = new Checkpoint4Fixture("wk-workbench-recents-");
        var history = Path.Combine(fixture.Path, "history.json");
        var store = new ProjectStore([]);
        var recent = new RecentProjectsStore(history);
        await using var vm = new WorkbenchViewModel(new ArchiveWorkspace(new Gateway()), store, recent);
        var path = Path.Combine(fixture.Path, "Example.cpmodproj");
        await File.WriteAllTextAsync(path, "<CP77Mod><Name>Example</Name></CP77Mod>");
        Assert.False(await vm.OpenRecentProjectAsync(path + ".missing", null));
        Assert.Empty(recent.Load().Entries);
        Assert.True(await vm.OpenRecentProjectAsync(path, null));
        Assert.Equal(path, Assert.Single(recent.Load().Entries).Path);
        await File.WriteAllTextAsync(history, "invalid");
        Assert.True(await vm.OpenRecentProjectAsync(path, null));
        Assert.True(vm.HasProject);
        Assert.Contains("preserved", vm.Status);
        Assert.Equal("invalid", File.ReadAllText(history));
    }

    [Fact]
    public async Task CancellationIsVisibleAndStopsPendingCatalogOperation()
    {
        var gateway = new Gateway { Wait = true }; await using var vm = new WorkbenchViewModel(new ArchiveWorkspace(gateway), new ProjectStore([]));
        var open = vm.AddArchiveAsync("fixture.archive"); await gateway.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        vm.CancelCommand.Execute(null); await open.WaitAsync(TimeSpan.FromSeconds(2)); Assert.False(vm.IsBusy); Assert.Contains("canceled", vm.Status);
    }
    private sealed class Gateway : IArchiveQueryService
    {
        public bool Wait; public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<ArchivePage> QueryAsync(string path, ArchiveQuery query, CancellationToken token) { Started.TrySetResult(); if (Wait) await Task.Delay(Timeout.Infinite, token); throw new InvalidDataException("fixture error"); }
        public Task<ArchiveListing> OpenAsync(string path, CancellationToken token) => throw new NotSupportedException();
        public Task<ResourceDocument> ReadAsync(string path, ulong hash, CancellationToken token) => throw new NotSupportedException();
        public Task ReleaseAsync(CancellationToken token = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
