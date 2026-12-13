using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.Services;
using WolvenKit.Common;
using WolvenKit.Desktop;
using WolvenKit.Projects;
using Xunit;

namespace WolvenKit.Tests;

[Collection(ReaderTestProfile.CollectionName)]
public sealed class ReaderProjectLifecycleTests
{
    [Fact]
    public async Task OpeningASecondProjectSavesTheFirstAndPublishesTheNewProjectArchive()
    {
        using var profile = new ReaderTestProfile();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var projects = host.Services.GetRequiredService<IProjectManager>();
        var archives = host.Services.GetRequiredService<IArchiveManager>();
        var directory = Directory.CreateTempSubdirectory("wk-project-switch-");
        try
        {
            var firstPath = await WriteProjectAsync(directory.FullName, "First");
            var secondPath = await WriteProjectAsync(directory.FullName, "Second");
            var first = await projects.LoadAsync(firstPath);
            Assert.NotNull(first);
            first.Author = "Saved by upstream project switch";
            var second = await projects.LoadAsync(secondPath);
            Assert.NotNull(second);
            Assert.Same(second, projects.ActiveProject);
            var projectArchive = Assert.IsType<WolvenKit.App.Models.FileSystemArchive>(archives.ProjectArchive);
            Assert.Same(second, projectArchive.Project);
            Assert.Contains("<Author>Saved by upstream project switch</Author>", await File.ReadAllTextAsync(firstPath));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DesktopOpenUsesOriginalManagerAndAutomaticallyMovesLegacyScripts()
    {
        using var profile = new ReaderTestProfile();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var projects = host.Services.GetRequiredService<IProjectManager>();
        var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"wk-project-legacy-{Guid.NewGuid():N}"));
        try
        {
            var projectPath = await WriteProjectAsync(directory.FullName, "Legacy");
            var source = Path.Combine(directory.FullName, "Legacy", "source");
            var legacy = Directory.CreateDirectory(Path.Combine(source, "scripts"));
            var script = Path.Combine(legacy.FullName, "example.reds");
            await File.WriteAllTextAsync(script, "// legacy script");

            var store = host.Services.GetRequiredService<ProjectStore>();
            var opened = await store.OpenAsync(projectPath);

            Assert.Same(opened, store.Current);
            Assert.Equal(projectPath, projects.ActiveProject?.Location);
            Assert.False(File.Exists(script));
            Assert.False(Directory.Exists(legacy.FullName));
            Assert.Equal("// legacy script", await File.ReadAllTextAsync(Path.Combine(source, "resources", "example.reds")));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DesktopProjectSettingsSaveThroughTheActiveUpstreamProject()
    {
        using var profile = new ReaderTestProfile();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var projects = host.Services.GetRequiredService<IProjectManager>();
        var store = host.Services.GetRequiredService<ProjectStore>();
        var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,
            $"wk-project-settings-{Guid.NewGuid():N}"));
        try
        {
            var path = await WriteProjectAsync(directory.FullName, "Settings");
            var opened = await store.OpenAsync(path);
            var active = projects.ActiveProject;
            Assert.NotNull(active);

            var saved = await store.SaveAsync(opened, opened.Metadata with { Author = "Desktop Author" });

            Assert.Same(active, projects.ActiveProject);
            Assert.Equal("Desktop Author", active.Author);
            Assert.Equal("Desktop Author", saved.Metadata.Author);
            Assert.Contains("<Author>Desktop Author</Author>", await File.ReadAllTextAsync(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static async Task<string> WriteProjectAsync(string root, string name)
    {
        var parent = Directory.CreateDirectory(Path.Combine(root, name));
        var path = Path.Combine(parent.FullName, name + ".cpmodproj");
        await File.WriteAllTextAsync(path, $"<CP77Mod><Name>{name}</Name><ModName>{name}</ModName></CP77Mod>");
        return path;
    }
}
