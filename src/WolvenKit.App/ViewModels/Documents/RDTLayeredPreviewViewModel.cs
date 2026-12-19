using System;
using System.Collections.ObjectModel;
using System.IO;
using Avalonia.Media.Imaging;
using WolvenKit.App.Helpers;
using WolvenKit.Modkit.RED4;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;

namespace WolvenKit.App.ViewModels.Documents;

public class RDTLayeredPreviewViewModel : RedDocumentTabViewModel
{
    public ObservableCollection<ImageEntry> Images { get; } = new();

    public RDTLayeredPreviewViewModel(Multilayer_Mask multilayerMask, RedDocumentViewModel parent) : base(parent, "Texture Preview")
    {
        if (multilayerMask.RenderResourceBlob?.RenderResourceBlobPC?.GetValue() is not rendRenderMultilayerMaskBlobPC)
        {
            return;
        }

        ModTools.ConvertMultilayerMaskToDdsStreams(multilayerMask, out var streams);

        for (var i = 0; i < streams.Count; i++)
        {
            var buffer = new byte[streams[i].Length];
            streams[i].ReadExactly(buffer, 0, buffer.Length);

            using var redImage = RedImage.LoadFromDDSMemory(buffer)
                ?? throw new InvalidDataException($"Failed to decode multilayer mask layer {i}.");

            var bmp = ImageDecoder.CreateBitmapImage(redImage, true);
            if (bmp is not null)
            {
                Images.Add(new ImageEntry($"Layer {i:D3}", bmp));
            }
        }
    }

    public RDTLayeredPreviewViewModel(CTextureArray textureArray, RedDocumentViewModel parent) : base(parent, "Texture Preview")
    {
        if (textureArray.RenderTextureResource.RenderResourceBlobPC.Chunk is null)
        {
            return;
        }

        using var redImage = RedImage.FromTexArray(textureArray);
        if (redImage is null)
        {
            return;
        }

        var bmp = ImageDecoder.CreateBitmapImage(redImage, true);
        if (bmp is not null)
        {
            for (var i = 0; i < redImage.Metadata.ArraySize; i++)
            {
                Images.Add(new ImageEntry($"Index {i:D3}", bmp));
            }
        }
    }

    public RDTLayeredPreviewViewModel(CReflectionProbeDataResource reflectionProbe, RedDocumentViewModel parent) : base(parent, "Texture Preview")
    {
        using var redImage = RedImage.FromEnvProbe(reflectionProbe);
        if (redImage is null)
        {
            return;
        }

        var bmp = ImageDecoder.CreateBitmapImage(redImage, true);
        if (bmp is not null)
        {
            for (var i = 0; i < redImage.Metadata.ArraySize; i++)
            {
                Images.Add(new ImageEntry($"Index {i:D3}", bmp));
            }
        }
    }

    public override ERedDocumentItemType DocumentItemType => ERedDocumentItemType.W2rcBuffer;

    public class ImageEntry
    {
        public ImageEntry(string name, Bitmap source)
        {
            Name = name;
            Source = source;
        }

        public string Name { get; }
        public Bitmap Source { get; }
    }
}
