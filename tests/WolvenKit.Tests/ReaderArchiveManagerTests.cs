using System.Security.Cryptography;
using DynamicData;
using WolvenKit.App.Services;
using Microsoft.Extensions.DependencyInjection;
using WolvenKit.Common;
using WolvenKit.Desktop;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;
using Xunit;

namespace WolvenKit.Tests;

[Collection(ReaderTestProfile.CollectionName)]
public sealed class ReaderArchiveManagerTests
{
    private const ulong DepotHash = 7339834297750940952UL;
    private const string ResourceSha256 = "5160A78611B832BA5EC03B6FDDFAAF14023778F180CBB8D38B081B29D6942EBE";

    [Fact]
    public void ReadsAndParsesAnArchiveResourceThroughTheDesktopHost()
    {
        using var profile = new ReaderTestProfile();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var manager = host.Services.GetRequiredService<IArchiveManager>();
        var path = Fixture();

        manager.LoadArchive(path, EArchiveSource.Base);

        using var archive = Assert.IsType<Archive>(Assert.Single(manager.Archives.Items));
        var file = manager.Lookup(DepotHash, ArchiveManagerScope.Basegame).Value;
        Assert.Same(archive, file.GetArchive());
        using var output = new MemoryStream();
        file.Extract(output);
        Assert.Equal(ResourceSha256, Convert.ToHexString(SHA256.HashData(output.ToArray())));
        var parser = host.Services.GetRequiredService<Red4ParserService>();
        Assert.True(parser.TryReadRed4File(output, out var document));
        using (document)
            Assert.IsType<gameAreaResource>(document.RootChunk);
    }

    [Fact]
    public void LoadsBaseAndEp1FromTheMacInstallationBundle()
    {
        using var profile = new ReaderTestProfile();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var manager = host.Services.GetRequiredService<IArchiveManager>();
        var root = Directory.CreateTempSubdirectory("wk-archive-mac-");
        try
        {
            var executables = Directory.CreateDirectory(Path.Combine(root.FullName, "Cyberpunk2077.app", "Contents", "MacOS"));
            var baseDirectory = Directory.CreateDirectory(Path.Combine(root.FullName, "archive", "Mac", "content"));
            var ep1Directory = Directory.CreateDirectory(Path.Combine(root.FullName, "archive", "Mac", "ep1"));
            var baseArchive = Path.Combine(baseDirectory.FullName, "basegame_1_sample.archive");
            var ep1Archive = Path.Combine(ep1Directory.FullName, "ep1_1_sample.archive");
            File.Copy(Fixture(), baseArchive);
            File.Copy(Fixture(), ep1Archive);

            manager.LoadGameArchives(new FileInfo(Path.Combine(executables.FullName, "Cyberpunk2077")));

            Assert.Equal(2, manager.Archives.Count);
            Assert.Equal(ep1Archive, manager.Lookup(DepotHash, ArchiveManagerScope.Basegame).Value.GetArchive().ArchiveAbsolutePath);
        }
        finally
        {
            foreach (var archive in manager.Archives.Items.OfType<Archive>())
                archive.Dispose();
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void ReloadModsUsesTheOriginalCacheOrderForLookupAndPublishedRelationships()
    {
        using var profile = new ReaderTestProfile();
        using var host = GenericHost.CreateHostBuilder([]).Build();
        var manager = host.Services.GetRequiredService<IArchiveManager>();
        var root = Directory.CreateTempSubdirectory("wk-archive-mods-");
        try
        {
            var executable = Path.Combine(Directory.CreateDirectory(Path.Combine(root.FullName, "bin", "arm64")).FullName,
                "Cyberpunk2077");
            host.Services.GetRequiredService<ISettingsManager>().CP77ExecutablePath = executable;
            CopyArchive("archive/Mac/content/memoryresident_1_test.archive");
            CopyArchive("archive/Mac/content/basegame_9_test.archive");
            CopyArchive("archive/Mac/ep1/ep1_1_test.archive");
            var redmod = CopyArchive("mods/Z/archives/z.archive");
            CopyArchive("mods/Z/archives/a.archive");
            CopyArchive("archive/Mac/mod/a.archive");
            var legacy = CopyArchive("archive/Mac/mod/z.archive");

            manager.LoadGameArchives(new FileInfo(executable));
            manager.LoadModArchives(new FileInfo(executable), analyzeFiles: false);
            Assert.Equal(redmod, manager.Lookup(DepotHash).Value.GetArchive().ArchiveAbsolutePath);
            Assert.Equal(legacy, PublishedOrigin());

            manager.LoadModArchives(new FileInfo(executable), analyzeFiles: false);
            Assert.Equal(legacy, manager.Lookup(DepotHash).Value.GetArchive().ArchiveAbsolutePath);
            Assert.Equal(redmod, PublishedOrigin());

            string PublishedOrigin()
            {
                manager.Archives.Connect()
                    .TransformMany(archive => archive.Files.Values, file => file.Key)
                    .Filter(file => file.Key == DepotHash)
                    .Bind(out var matches)
                    .Subscribe()
                    .Dispose();
                return Assert.Single(matches).GetArchive().ArchiveAbsolutePath;
            }

            string CopyArchive(string relative)
            {
                var path = Path.GetFullPath(Path.Combine(root.FullName, relative));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Copy(Fixture(), path);
                return path;
            }
        }
        finally
        {
            foreach (var archive in manager.Archives.Items.OfType<Archive>())
                archive.Dispose();
            root.Delete(recursive: true);
        }
    }

    private static string Fixture() => Path.Combine(AppContext.BaseDirectory, "Fixtures", "windows-smoke.archive");
}
