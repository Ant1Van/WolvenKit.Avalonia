using System;
using System.IO;
using WolvenKit.Common.Model.Arguments;
using WolvenKit.RED4.CR2W;

namespace WolvenKit.Common.DDS;

/// <summary>
/// Cross-platform replacement for DirectXTexNet Texconv helper using managed RedImage.
/// </summary>
public static class Texconv
{
    public static bool ConvertFromDdsAndSave(
        Stream ddsStream,
        string outFilePath,
        XbmExportArgs args,
        bool vflip = false,
        DXGI_FORMAT decompressedFormat = DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM)
    {
        if (ddsStream.CanSeek)
            ddsStream.Position = 0;

        using var ms = new MemoryStream();
        ddsStream.CopyTo(ms);
        using var image = RedImage.LoadFromDDSMemory(ms.ToArray(), decompressedFormat);
        if (image is null)
            return false;

        if (vflip)
            image.FlipV();

        var dir = Path.GetDirectoryName(outFilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var dest = Path.ChangeExtension(outFilePath, args.UncookExtension.ToString().ToLowerInvariant());
        switch (args.UncookExtension)
        {
            case EUncookExtension.dds: image.SaveToDDS(dest); break;
            case EUncookExtension.tga: image.SaveToTGA(dest); break;
            case EUncookExtension.bmp: image.SaveToBMP(dest); break;
            case EUncookExtension.jpg: image.SaveToJPEG(dest); break;
            case EUncookExtension.png: image.SaveToPNG(dest); break;
            case EUncookExtension.tiff: image.SaveToTIFF(dest); break;
            default: image.SaveToPNG(dest); break;
        }
        return true;
    }
}
