using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using SkiaSharp;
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
        var pngBytes = redImage.GetPreview(true);
        try
        {
            using var ms = new MemoryStream(pngBytes);
            Image = new Bitmap(ms);
        }
        catch
        {
            // Headless unit test without Avalonia render interface
        }

        using var sourceSkBitmap = SKBitmap.Decode(pngBytes);
        var depotPathText = slot.Texture.DepotPath.GetResolvedText() ?? slot.Texture.DepotPath.ToString() ?? "";

        foreach (var part in slot.Parts)
        {
            var slotViewModel = new InkTextureAtlasMapperViewModel(
                part,
                xbm,
                depotPathText,
                Parent.RelativePath,
                sourceSkBitmap);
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

        private readonly byte[]? _pngBytes;

        [Browsable(false)]
        public string RedscriptExample => $@"let image = new inkImage();
image.SetAtlasResource(r""{AtlasPath.Replace("\\", @"\\")}"");
image.SetTexturePart(n""{PartName}"");";

        public InkTextureAtlasMapperViewModel(
            inkTextureAtlasMapper itam,
            CBitmapTexture xbm,
            string path,
            string atlasPath,
            SKBitmap? atlasBitmap)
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

            if (atlasBitmap is not null && Width > 0 && Height > 0)
            {
                try
                {
                    var x = Math.Clamp((int)Left, 0, Math.Max(0, atlasBitmap.Width - 1));
                    var y = Math.Clamp((int)Top, 0, Math.Max(0, atlasBitmap.Height - 1));
                    var w = Math.Clamp((int)Width, 1, Math.Max(1, atlasBitmap.Width - x));
                    var h = Math.Clamp((int)Height, 1, Math.Max(1, atlasBitmap.Height - y));
                    using var subset = new SKBitmap(w, h, atlasBitmap.ColorType, atlasBitmap.AlphaType);
                    if (atlasBitmap.ExtractSubset(subset, new SKRectI(x, y, x + w, y + h)))
                    {
                        using var skImg = SKImage.FromBitmap(subset);
                        using var data = skImg.Encode(SKEncodedImageFormat.Png, 100);
                        _pngBytes = data.ToArray();
                        using var ms = new MemoryStream(_pngBytes);
                        Image = new Bitmap(ms);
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
            if (_pngBytes is null || _pngBytes.Length == 0)
            {
                return false;
            }

            File.WriteAllBytes(filePath, _pngBytes);
            return true;
        }
    }

    public override ERedDocumentItemType DocumentItemType => ERedDocumentItemType.W2rcBuffer;
}
