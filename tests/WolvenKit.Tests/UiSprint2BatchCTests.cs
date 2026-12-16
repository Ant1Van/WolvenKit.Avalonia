using WolvenKit.Common.FNV1A;
using WolvenKit.Core.CRC;
using WolvenKit.Core.Murmur3;
using WolvenKit.Desktop.Views.Templates;
using WolvenKit.Desktop.Views.Tools;
using WolvenKit.RED4.Types;
using Xunit;

namespace WolvenKit.Tests;

public class UiSprint2BatchCTests
{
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
    public void IconBox_ResolvesBatch2CImportExportIcons()
    {
        Assert.NotNull(IconBox.ResolveMaterialKind(IconPackType.Codicons, "RunAll"));
        Assert.NotNull(IconBox.ResolveMaterialKind(IconPackType.ForkAwesome, "Upload"));
        Assert.NotNull(IconBox.ResolveMaterialKind(IconPackType.ForkAwesome, "Recycle"));
    }
}
