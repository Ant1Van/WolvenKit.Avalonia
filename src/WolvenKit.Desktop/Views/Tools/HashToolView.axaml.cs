using System;
using System.Globalization;
using Avalonia.Controls;
using WolvenKit.Common.FNV1A;
using WolvenKit.Core.CRC;
using WolvenKit.Core.Murmur3;
using WolvenKit.RED4.Types;
using WolvenKit.RED4.Types.Pools;

namespace WolvenKit.Desktop.Views.Tools;

public partial class HashToolView : UserControl
{
    public HashToolView()
    {
        InitializeComponent();
    }

    public static (ulong CName, ulong Depot, ulong NodeRef, ulong TweakDbId, uint Murmur3, uint CNameKey) ComputeHashes(string input)
    {
        var text = input ?? string.Empty;
        var cNameHash = FNV1A64HashAlgorithm.HashString(text);
        var depotHash = ResourcePath.CalculateHash(text);
        var nodeRefHash = FNV1A64HashAlgorithm.HashStringWithoutAliases(text);
        var tweakDbId = Crc32Algorithm.Compute(text) + ((ulong)text.Length << 32);
        var murmur3 = Murmur32.Hash(text, 0x5EEDBA5E);
        var cNameKeyHash = (uint)((cNameHash >> 32) ^ (cNameHash & 0xFFFFFFFF));

        return (cNameHash, depotHash, nodeRefHash, tweakDbId, murmur3, cNameKeyHash);
    }

    private void InputTextBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        var (cNameHash, depotHash, nodeRefHash, tweakDbId, murmur3, cNameKeyHash) =
            ComputeHashes(InputTextBox.Text ?? string.Empty);

        CNameHash.Text = cNameHash.ToString(CultureInfo.InvariantCulture);
        CNameHashHex.Text = $"0x{cNameHash:X16}";

        DepotHash.Text = depotHash.ToString(CultureInfo.InvariantCulture);
        DepotHashHex.Text = $"0x{depotHash:X16}";

        NodeRefHash.Text = nodeRefHash.ToString(CultureInfo.InvariantCulture);
        NodeRefHashHex.Text = $"0x{nodeRefHash:X16}";

        TweakDbIdHash.Text = tweakDbId.ToString(CultureInfo.InvariantCulture);
        TweakDbIdHashHex.Text = $"0x{tweakDbId:X16}";

        Murmur3Hash.Text = murmur3.ToString(CultureInfo.InvariantCulture);
        Murmur3HashHex.Text = $"0x{murmur3:X8}";

        CNameKeyHash.Text = cNameKeyHash.ToString(CultureInfo.InvariantCulture);
        CNameKeyHashHex.Text = $"0x{cNameKeyHash:X8}";
    }

    private void NumberTextBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        var text = (NumberTextBox.Text ?? string.Empty).Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            text = text[2..];
        }

        if (!ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hash) &&
            !ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hash))
        {
            CNameTextBox.Text = string.Empty;
            DepotTextBox.Text = string.Empty;
            NodeRefTextBox.Text = string.Empty;
            TweakDbIdTextBox.Text = string.Empty;
            return;
        }

        CNameTextBox.Text = CNamePool.ResolveHash(hash) ?? string.Empty;
        DepotTextBox.Text = ResourcePathPool.ResolveHash(hash) ?? string.Empty;
        NodeRefTextBox.Text = NodeRefPool.ResolveHash(hash) ?? string.Empty;
        TweakDbIdTextBox.Text = TweakDBIDPool.ResolveHash(hash) ?? string.Empty;
    }
}
