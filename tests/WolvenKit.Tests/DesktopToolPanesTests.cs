using System.Collections.Generic;
using System.IO;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Common;
using WolvenKit.Common.FNV1A;
using WolvenKit.Core.CRC;
using WolvenKit.Core.Interfaces;
using WolvenKit.Core.Murmur3;
using WolvenKit.Desktop.Views.Templates;
using WolvenKit.Desktop.Views.Tools;
using WolvenKit.RED4.Types;
using Xunit;

namespace WolvenKit.Tests;

public class DesktopToolPanesTests
{
    private sealed class FakeGameArchive : IGameArchive
    {
        public string ArchiveAbsolutePath { get; set; } = "/fake/basegame_1.archive";
        public string ArchiveRelativePath { get; set; } = "basegame_1.archive";
        public string Name { get; set; } = "basegame_1.archive";
        public EArchiveSource Source { get; set; } = EArchiveSource.Base;
        public EArchiveType TypeName => EArchiveType.Archive;
        public Dictionary<ulong, IGameFile> Files { get; } = [];
        public bool CanUncook(ulong hash) => false;
        public void CopyFileToStream(Stream stream, ulong hash, bool decompressBuffers) { }
        public System.Threading.Tasks.Task CopyFileToStreamAsync(Stream stream, ulong hash, bool decompressBuffers) =>
            System.Threading.Tasks.Task.CompletedTask;
    }

    private sealed class FakeGameFile : IGameFile
    {
        private readonly IGameArchive _archive;

        public FakeGameFile(IGameArchive archive, string depotPath, uint size)
        {
            _archive = archive;
            Name = depotPath;
            Size = size;
        }

        public ulong Key => 12345UL;
        public string Name { get; }
        public string FileName => Name;
        public uint Size { get; set; }
        public uint ZSize { get; set; }
        public string Extension => Path.GetExtension(Name);
        public string? GuessedExtension => null;
        public ArchiveManagerScope Scope { get; set; } = ArchiveManagerScope.Basegame;
        public IGameArchive GetArchive() => _archive;
        public T GetArchive<T>() where T : IGameArchive => (T)_archive;
        public void Extract(Stream output) { }
        public System.Threading.Tasks.Task ExtractAsync(Stream output) => System.Threading.Tasks.Task.CompletedTask;
    }

    [Fact]
    public void RedFileViewModel_ExtractsFileNameAndParentPath_FromWindowsDepotPathsOnAllPlatforms()
    {
        var archive = new FakeGameArchive();
        var file = new FakeGameFile(archive, @"base\characters\head\player\v_head.mesh", 4096);
        var vm = new RedFileViewModel(file);

        Assert.Equal("v_head.mesh", vm.Name);
        Assert.Equal("mesh", vm.Extension);
        Assert.Equal("mesh", vm.DisplayExtension);
        Assert.Equal(@"base\characters\head\player", vm.GetParentPath());
    }

    [Fact]
    public void IconBox_ResolvesExplorerAndAssetBrowserIcons()
    {
        string[] requiredKinds =
        [
            "CodeJson",
            "CopyOutline",
            "ArrowCircleRight",
            "ArrowCircleDown",
            "ArrowCircleLeft",
            "RootFolderOpened",
            "FoldUp",
            "CrosshairsQuestion",
            "FileEye",
            "FileTree",
            "ViewList",
            "FileSearch",
            "DatabaseSearch",
            "TabPlus",
            "Recycle",
            "FolderPlus",
            "FolderOpen",
            "Pencil",
            "ContentCopy",
            "ContentPaste",
            "ArrowExpandVertical",
            "ArrowCollapseVertical",
        ];

        foreach (var kind in requiredKinds)
        {
            Assert.NotNull(IconBox.ResolveMaterialKind(IconPackType.Material, kind));
        }
    }

    [Fact]
    public void LogCodeHelper_ResolvesKnownWikiUrls()
    {
        var generic = LogCodeHelper.GetUrl(0);
        var resources = LogCodeHelper.GetUrl(0x3002);
        var missing = LogCodeHelper.GetUrl(0x9999);

        Assert.NotNull(generic);
        Assert.Contains("wiki.redmodding.org", generic!.Host);
        Assert.NotNull(resources);
        Assert.Null(missing);
    }

    [Fact]
    public void PropertiesView_InspectObjectProperties_RespectsBrowsableAndDisplayAttributes()
    {
        var dir = new FileSystemModel(null, "source", "/tmp/fake-project", isDirectory: true);
        var entries = PropertiesView.InspectObjectProperties(dir);

        Assert.Contains(entries, e => e.Name == "Name" && e.Value == "source");
        Assert.Contains(entries, e => e.Name == "System Path");
        Assert.Contains(entries, e => e.Name == "Relative Path");
        Assert.DoesNotContain(entries, e => e.Name is "Parent" or "Children" or "IsDirectory" or "RawRelativePath");
    }

    [Fact]
    public void IconBox_ResolvesLogAndPropertiesIcons()
    {
        string[] requiredKinds =
        [
            "AlphaEBox",
            "AlphaWBox",
            "AlphaSBox",
            "AlphaIBox",
            "AlphaDBox",
            "ClipboardArrowRightOutline",
            "Repeat",
            "VerticalAlignBottom",
            "Pause",
            "MagnifyExpand",
        ];

        foreach (var kind in requiredKinds)
        {
            Assert.NotNull(IconBox.ResolveMaterialKind(IconPackType.Material, kind));
        }
    }

    [Fact]
    public void HashToolView_ComputeHashes_MatchesUpstreamAlgorithms()
    {
        const string input = @"base\characters\head\player\v_head.mesh";
        var (cName, depot, nodeRef, tweakDbId, murmur3, cNameKey) = HashToolView.ComputeHashes(input);

        Assert.Equal(FNV1A64HashAlgorithm.HashString(input), cName);
        Assert.Equal(ResourcePath.CalculateHash(input), depot);
        Assert.Equal(FNV1A64HashAlgorithm.HashStringWithoutAliases(input), nodeRef);
        Assert.Equal(Crc32Algorithm.Compute(input) + ((ulong)input.Length << 32), tweakDbId);
        Assert.Equal(Murmur32.Hash(input, 0x5EEDBA5E), murmur3);
        Assert.Equal((uint)((cName >> 32) ^ (cName & 0xFFFFFFFF)), cNameKey);
    }

    [Fact]
    public void IconBox_ResolvesImportExportIcons()
    {
        Assert.NotNull(IconBox.ResolveMaterialKind(IconPackType.Codicons, "RunAll"));
        Assert.NotNull(IconBox.ResolveMaterialKind(IconPackType.ForkAwesome, "Upload"));
        Assert.NotNull(IconBox.ResolveMaterialKind(IconPackType.ForkAwesome, "Recycle"));
    }

    [Fact]
    public void ProjectExplorerSortOrder_OrdersFoldersOnTopOrAlphabetically_AndRoundTripsInSettingsDto()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"wk_pe_sort_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var aFile = Path.Combine(tempRoot, "a_file.mesh");
            var mFile = Path.Combine(tempRoot, "m_file.xbm");
            var zDir = Path.Combine(tempRoot, "z_folder");
            var bDir = Path.Combine(tempRoot, "b_folder");
            File.WriteAllBytes(aFile, [1, 2, 3]);
            File.WriteAllBytes(mFile, [4, 5, 6]);
            Directory.CreateDirectory(zDir);
            Directory.CreateDirectory(bDir);

            var items = new[]
            {
                new FileSystemModel(null, "a_file.mesh", aFile, isDirectory: false),
                new FileSystemModel(null, "z_folder", zDir, isDirectory: true),
                new FileSystemModel(null, "b_folder", bDir, isDirectory: true),
                new FileSystemModel(null, "m_file.xbm", mFile, isDirectory: false),
            };

            var foldersOnTop = ProjectExplorerView.OrderNodes(items, ProjectExplorerSortOrder.FoldersOnTop)
                .Select(x => x.Name)
                .ToArray();
            Assert.Equal(["b_folder", "z_folder", "a_file.mesh", "m_file.xbm"], foldersOnTop);

            var alphabetical = ProjectExplorerView.OrderNodes(items, ProjectExplorerSortOrder.Alphabetical)
                .Select(x => x.Name)
                .ToArray();
            Assert.Equal(["a_file.mesh", "b_folder", "m_file.xbm", "z_folder"], alphabetical);

            var settings = new WolvenKit.App.Services.SettingsManager
            {
                ProjectExplorerSortOrder = ProjectExplorerSortOrder.Alphabetical,
            };
            var dto = new WolvenKit.App.Services.SettingsDto(settings);
            Assert.Equal(ProjectExplorerSortOrder.Alphabetical, dto.ProjectExplorerSortOrder);
            var restored = dto.ToSettingsManager();
            Assert.Equal(ProjectExplorerSortOrder.Alphabetical, restored.ProjectExplorerSortOrder);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
