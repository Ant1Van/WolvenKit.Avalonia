using System.Collections.Generic;
using System.IO;
using WolvenKit.App.ViewModels.Tools;
using WolvenKit.Common;
using WolvenKit.Core.Interfaces;
using WolvenKit.Desktop.Views.Templates;
using Xunit;

namespace WolvenKit.Tests;

public class UiSprint2BatchATests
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
    public void IconBox_ResolvesAllBatch2AToolPanelIcons()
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
}
