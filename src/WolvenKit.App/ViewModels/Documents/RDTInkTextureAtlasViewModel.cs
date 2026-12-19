using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using SkiaSharp;
using WolvenKit.App.Helpers;
using WolvenKit.Core.Extensions;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;

namespace WolvenKit.App.ViewModels.Documents;

public delegate void ChangeEventHandler(object sender, EventArgs e);

public partial class RDTInkTextureAtlasViewModel : RedDocumentTabViewModel
{
    private readonly inkTextureAtlas _atlas;
    private int _currentSlot = -1;

    [ObservableProperty] public bool _isLoaded;
    [ObservableProperty] private Bitmap? _image;
    [ObservableProperty] private ObservableCollection<InkTextureAtlasMapperViewModel> _overlayItems = new();
    [ObservableProperty] private object? _selectedItem;

    public RDTInkTextureAtlasViewModel(inkTextureAtlas atlas, RedDocumentViewModel file)
        : base(file, "Part Mapping")
    {
        _atlas = atlas;
        RenderAtlas(0);
    }

    public event ChangeEventHandler? ChangeEvent;

    public int CurrentSlot => _currentSlot;

    public List<string> GetUsedSlotNames()
    {
        var result = new List<string>();
        for (var i = 0; i < _atlas.Slots.Count; i++)
        {
            if (_atlas.Slots[i].Texture.DepotPath != ResourcePath.Empty)
            {
                result.Add($"Slot {i}");
            }
        }
        return result;
    }

    public void RenderAtlas(int index)
    {
        IsLoaded = false;
        if (index < 0 || index >= _atlas.Slots.Count)
        {
            IsLoaded = true;
            return;
        }

        foreach (var overlayItem in OverlayItems)
        {
            overlayItem.PropertyChanged -= OnSlotPropertyChanged;
        }
        OverlayItems.Clear();

        _currentSlot = index;

        if (_atlas.Slots[index] is not { } slot || slot.Texture.DepotPath == ResourcePath.Empty)
        {
            Image = null;
            IsLoaded = true;
            return;
        }

        var texture = Parent.GetFileFromDepotPath(slot.Texture.DepotPath);
        if (texture is not { RootChunk: CBitmapTexture xbm })
        {
            Image = null;
            IsLoaded = true;
            return;
        }

        using var redImage = RedImage.FromXBM(xbm);
        var atlasWidth = (int)redImage.Metadata.Width;
        var atlasHeight = (int)redImage.Metadata.Height;
        var atlasRgba = redImage.GetRgbaPixels(true);
        try
        {
            Image = ImageDecoder.CreateBitmapFromRgba(atlasRgba, atlasWidth, atlasHeight);
        }
        catch
        {
            // Headless unit test without Avalonia render interface
        }

        var depotPathText = slot.Texture.DepotPath.GetResolvedText() ?? slot.Texture.DepotPath.ToString() ?? "";

        foreach (var part in slot.Parts)
        {
            var slotViewModel = new InkTextureAtlasMapperViewModel(
                part,
                xbm,
                depotPathText,
                Parent.RelativePath,
                atlasRgba,
                atlasWidth,
                atlasHeight);
            slotViewModel.PropertyChanged += OnSlotPropertyChanged;
            OverlayItems.Add(slotViewModel);
        }

        IsLoaded = true;
    }

    private void OnSlotPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not InkTextureAtlasMapperViewModel sVm ||
            e.PropertyName != nameof(InkTextureAtlasMapperViewModel.PartName) ||
            _atlas.Slots.Count == 0 ||
            _currentSlot < 0 ||
            _currentSlot >= _atlas.Slots.Count)
        {
            return;
        }

        var atlasSlotIdx = Array.FindIndex(_atlas.Slots[_currentSlot].Parts.ToArray(), p => p.PartName == sVm.OriginalPartName);
        if (atlasSlotIdx < 0)
        {
            return;
        }

        foreach (var slot in _atlas.Slots)
        {
            if (slot.Parts.Count > atlasSlotIdx && slot.Parts[atlasSlotIdx] is { } m)
            {
                m.PartName = sVm.PartName;
                sVm.OriginalPartName = sVm.PartName;
            }
        }

        ChangeEvent?.Invoke(this, EventArgs.Empty);
    }

    public partial class InkTextureAtlasMapperViewModel : ObservableObject
    {
        [ObservableProperty] private string _partName;
        public string OriginalPartName;

        [ObservableProperty] private string _depotPath;
        [ObservableProperty] private double _width;
        [ObservableProperty] private double _height;
        [ObservableProperty] private string _atlasPath;
        [ObservableProperty] private Bitmap? _image;

        [Browsable(false)]
        public inkTextureAtlasMapper Itam;

        [Browsable(false)]
        [ObservableProperty] private double _left;

        [Browsable(false)]
        [ObservableProperty] private double _top;

        [Browsable(false)]
        [ObservableProperty] private string _name;

        private readonly byte[]? _partRgba;
        private readonly int _partPixelWidth;
        private readonly int _partPixelHeight;

        [Browsable(false)]
        public string RedscriptExample => $@"let image = new inkImage();
image.SetAtlasResource(r""{AtlasPath.Replace("\\", @"\\")}"");
image.SetTexturePart(n""{PartName}"");";

        public InkTextureAtlasMapperViewModel(
            inkTextureAtlasMapper itam,
            CBitmapTexture xbm,
            string path,
            string atlasPath,
            byte[]? atlasRgba,
            int atlasWidth,
            int atlasHeight)
        {
            Itam = itam;
            _partName = itam.PartName.ToString().NotNull();
            OriginalPartName = _partName;
            _depotPath = path;
            _atlasPath = atlasPath;
            Left = Math.Round(itam.ClippingRectInUVCoords.Left * xbm.Width);
            Top = Math.Round(itam.ClippingRectInUVCoords.Top * xbm.Height);
            Width = Math.Round(itam.ClippingRectInUVCoords.Right * xbm.Width) - Left;
            Height = Math.Round(itam.ClippingRectInUVCoords.Bottom * xbm.Height) - Top;
            _name = $"{itam.PartName} ({(uint)Math.Max(0, Width)}x{(uint)Math.Max(0, Height)})";

            if (atlasRgba is not null && atlasWidth > 0 && atlasHeight > 0 && Width > 0 && Height > 0)
            {
                try
                {
                    var x = Math.Clamp((int)Left, 0, Math.Max(0, atlasWidth - 1));
                    var y = Math.Clamp((int)Top, 0, Math.Max(0, atlasHeight - 1));
                    var w = Math.Clamp((int)Width, 1, Math.Max(1, atlasWidth - x));
                    var h = Math.Clamp((int)Height, 1, Math.Max(1, atlasHeight - y));

                    var partRgba = new byte[w * h * 4];
                    var srcStride = atlasWidth * 4;
                    var dstStride = w * 4;
                    for (var row = 0; row < h; row++)
                    {
                        Buffer.BlockCopy(atlasRgba, (y + row) * srcStride + x * 4, partRgba, row * dstStride, dstStride);
                    }

                    _partRgba = partRgba;
                    _partPixelWidth = w;
                    _partPixelHeight = h;

                    try
                    {
                        Image = ImageDecoder.CreateBitmapFromRgba(partRgba, w, h);
                    }
                    catch
                    {
                        // Headless unit test without Avalonia render interface
                    }
                }
                catch
                {
                    // Ignore malformed UV rects
                }
            }
        }

        public bool SaveImageToFile(string filePath)
        {
            if (_partRgba is null || _partPixelWidth <= 0 || _partPixelHeight <= 0)
            {
                return false;
            }

            var info = new SKImageInfo(_partPixelWidth, _partPixelHeight, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using var bitmap = new SKBitmap(info);
            Marshal.Copy(_partRgba, 0, bitmap.GetPixels(), _partRgba.Length);
            using var skImg = SKImage.FromBitmap(bitmap);
            using var data = skImg.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(filePath, data.ToArray());
            return true;
        }
    }

    public override ERedDocumentItemType DocumentItemType => ERedDocumentItemType.W2rcBuffer;
}
