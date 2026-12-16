using System;
using System.Collections.ObjectModel;
using System.IO;
using Avalonia.Media.Imaging;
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

            if (RedImage.LoadFromDDSMemory(buffer) is not { } redImage)
            {
                throw new InvalidDataException($"Failed to decode multilayer mask layer {i}.");
            }

            var previewBytes = redImage.GetPreview(true);
            if (previewBytes.Length == 0)
            {
                continue;
            }

            using var ms = new MemoryStream(previewBytes);
            Images.Add(new ImageEntry($"Layer {i:D3}", new Bitmap(ms)));
        }
    }

    public RDTLayeredPreviewViewModel(CTextureArray textureArray, RedDocumentViewModel parent) : base(parent, "Texture Preview")
    {
        if (textureArray.RenderTextureResource.RenderResourceBlobPC.Chunk is null)
        {
            return;
        }

        if (RedImage.FromTexArray(textureArray) is not { } redImage)
        {
            return;
        }

        for (var i = 0; i < redImage.Metadata.ArraySize; i++)
        {
            var previewBytes = redImage.GetPreview(true, i);
            if (previewBytes.Length == 0)
            {
                continue;
            }

            using var ms = new MemoryStream(previewBytes);
            Images.Add(new ImageEntry($"Index {i:D3}", new Bitmap(ms)));
        }
    }

    public RDTLayeredPreviewViewModel(CReflectionProbeDataResource reflectionProbe, RedDocumentViewModel parent) : base(parent, "Texture Preview")
    {
        if (RedImage.FromEnvProbe(reflectionProbe) is not { } redImage)
        {
            return;
        }

        for (var i = 0; i < redImage.Metadata.ArraySize; i++)
        {
            var previewBytes = redImage.GetPreview(true, i);
            if (previewBytes.Length == 0)
            {
                continue;
            }

            using var ms = new MemoryStream(previewBytes);
            Images.Add(new ImageEntry($"Index {i:D3}", new Bitmap(ms)));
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
