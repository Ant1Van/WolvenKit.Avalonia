using Microsoft.Extensions.DependencyInjection;
using WolvenKit.App.Services;
using WolvenKit.Common;
using WolvenKit.Common.Services;
using WolvenKit.Desktop;
using WolvenKit.RED4.CR2W;
using Xunit;

namespace WolvenKit.Tests;

[Collection(ReaderTestProfile.CollectionName)]
public sealed class ReaderHostTests
{
    [Fact]
    public void DesktopHostUsesOriginalReaderServiceLifetimes()
    {
        using var profile = new ReaderTestProfile();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var services = host.Services;
        var hashService = Assert.IsType<HashServiceExt>(services.GetRequiredService<IHashService>());
        Assert.Same(hashService, services.GetRequiredService<IHashService>());

        var archives = Assert.IsType<AppArchiveManager>(services.GetRequiredService<IAppArchiveManager>());
        Assert.Same(archives, services.GetRequiredService<IArchiveManager>());

        var projects = Assert.IsType<ProjectManager>(services.GetRequiredService<IProjectManager>());
        Assert.Same(projects, services.GetRequiredService<IProjectManager>());
        Assert.NotSame(services.GetRequiredService<Red4ParserService>(), services.GetRequiredService<Red4ParserService>());
        Assert.NotSame(services.GetRequiredService<IArchiveManagerLoader>(), services.GetRequiredService<IArchiveManagerLoader>());
    }
}
