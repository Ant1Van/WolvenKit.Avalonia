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
    private sealed class PositiveGateway:IArchiveQueryService
    {
        public Task<ArchivePage> QueryAsync(string path,ArchiveQuery query,CancellationToken token)=>Task.FromResult(new ArchivePage("fixture.archive",1,1,0,[new(1,"base/test.ent",1,".ent")],[],0));
        public Task<ResourceDocument> ReadAsync(string path,ulong hash,CancellationToken token)=>Task.FromResult(new ResourceDocument("base/test.ent","Fixture",[],[],0,0));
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
        await vm.CreateProjectAsync(path); Assert.Empty(vm.Error); Assert.Equal("Example", vm.ProjectName); Assert.Single(vm.ProjectFolders);
        vm.Author = "Updated"; vm.Version = "2"; await vm.SaveProjectAsync(); Assert.Empty(vm.Error);
        Assert.Equal("Updated", (await new ProjectStore([]).OpenAsync(path)).Metadata.Author);
        vm.CloseProject(); Assert.Equal("No project open", vm.ProjectName);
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
