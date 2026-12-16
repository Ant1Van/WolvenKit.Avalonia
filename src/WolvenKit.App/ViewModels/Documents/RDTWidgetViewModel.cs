using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Serialization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using SkiaSharp;
using WolvenKit.App.Helpers;
using WolvenKit.App.Interaction;
using WolvenKit.Common.Conversion;
using WolvenKit.Core.Extensions;
using WolvenKit.Modkit.RED4;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;

namespace WolvenKit.App.ViewModels.Documents;

public partial class RDTWidgetViewModel : RedDocumentTabViewModel
{
    public inkWidgetLibraryResource library;

    public RDTWidgetViewModel(inkWidgetLibraryResource data, RedDocumentViewModel file) : base(file, "Widget Preview") => library = data;

    [ObservableProperty] public bool _isLoaded;
    [ObservableProperty] private Dictionary<object, inkTextWidget> _textWidgets = new();
    [ObservableProperty] private List<string> _styleStates = new();
    [ObservableProperty] private string? _currentStyleState;
    [ObservableProperty] private List<string> _themes = new();
    [ObservableProperty] private string? _currentTheme;
    [ObservableProperty] private Color _widgetBackground;
    [ObservableProperty] private List<string> _bindings = new();
    [ObservableProperty] private List<inkanimSequence> _inkAnimations = new();
    [ObservableProperty] private List<inkIEffect> _inkEffects = new();
    [ObservableProperty] private Bitmap? _image;
    [ObservableProperty] private object? _selectedItem;
    [ObservableProperty] private bool _isDragging;
    [ObservableProperty] private bool _isPixelGridSnappingEnabled;
    [ObservableProperty] private double _gridZoom = 1.0;
    [ObservableProperty] private Avalonia.Point _gridOffset = new(0.0, 0.0);

    public async Task LoadResources()
    {
        IsLoaded = false;
        await Task.Run(async () =>
        {
            var tasks = new List<Task> { LoadAnimations() };

            foreach (var f in library.ExternalDependenciesForInternalItems)
            {
                var itemPath = f.DepotPath.GetResolvedText().NotNull();
                if (Path.GetExtension(itemPath) == ".inkatlas")
                {
                    tasks.Add(LoadInkAtlasAsync(itemPath));
                }
                else if (Path.GetExtension(itemPath) == ".inkfontfamily")
                {
                    tasks.Add(LoadFont(itemPath));
                }
                else if (Path.GetExtension(itemPath) == ".inkstyle")
                {
                    tasks.Add(LoadStyle(itemPath));
                }
            }

            await Task.WhenAll(tasks);
        });

        IsLoaded = true;
    }

    public Task LoadAnimations() => Task.Run(() =>
    {
        InkAnimations = new();
        var animFile = Parent.GetFileFromDepotPath(library.AnimationLibraryResRef.DepotPath);
        if (animFile != null && animFile.RootChunk is inkanimAnimationLibraryResource alr)
        {
            foreach (var seq in alr.Sequences)
            {
                if (seq.NotNull().GetValue() is inkanimSequence inkanimSequence)
                {
                    InkAnimations.Add(inkanimSequence);
                }
            }
        }
    });

    public Task LoadFont(string path) => Task.Run(() =>
    {
        if (InkCache.Resources.ContainsKey(path))
        {
            return;
        }

        InkCache.Resources.Add(path, false);

        var ffFile = Parent.GetFileFromDepotPath(path);
        if (ffFile == null || ffFile.RootChunk is not inkFontFamilyResource ffr)
        {
            return;
        }

        foreach (var fs in ffr.FontStyles)
        {
            var key = "FontCollection/" + path + "#" + fs.StyleName;
            if (!InkCache.Resources.ContainsKey(key))
            {
                var fontFile = Parent.GetFileFromDepotPath(fs.Font.DepotPath);
                if (fontFile == null || fontFile.RootChunk is not rendFont rf)
                {
                    continue;
                }

                var fontBytes = rf.FontBuffer.Buffer.GetBytes();
                if (fontBytes.Length > 0)
                {
                    using var data = SKData.CreateCopy(fontBytes);
                    var typeface = SKTypeface.FromData(data);
                    if (typeface is not null)
                    {
                        InkCache.Resources.Add(key, typeface);
                    }
                }
            }
        }

        InkCache.Resources[path] = true;
    });

    public Task LoadStyle(string path) => Task.Run(() =>
    {
        var styleFile = Parent.GetFileFromDepotPath(path);
        if (styleFile == null || styleFile.RootChunk is not inkStyleResource sr)
        {
            return;
        }

        if (!Themes.Contains("Default"))
        {
            Themes.Add("Default");
        }
        CurrentTheme = "Default";

        foreach (var style in sr.Styles)
        {
            if (!StyleStates.Contains(style.State.ToString().NotNull()))
            {
                StyleStates.Add(style.State.ToString().NotNull());
            }

            foreach (var prop in style.Properties)
            {
                var key = "CVariant/Default/" + prop.PropertyPath + "#" + style.State;
                if (!InkCache.Resources.ContainsKey(key))
                {
                    InkCache.Resources.Add(key, prop.Value);
                }
            }
        }

        if (StyleStates.Count > 0)
        {
            CurrentStyleState = StyleStates[0];
        }

        foreach (var theme in sr.Themes)
        {
            var themeFile = Parent.GetFileFromDepotPath(theme.StyleResource.DepotPath);
            if (themeFile == null || themeFile.RootChunk is not inkStyleResource isr)
            {
                continue;
            }

            foreach (var style in isr.Styles)
            {
                if (!StyleStates.Contains(style.State.ToString().NotNull()))
                {
                    StyleStates.Add(style.State.ToString().NotNull());
                }

                foreach (var prop in style.Properties)
                {
                    var key = "CVariant/" + theme.ThemeID + "/" + prop.PropertyPath + "#" + style.State;
                    if (!InkCache.Resources.ContainsKey(key))
                    {
                        InkCache.Resources.Add(key, prop.Value);
                    }
                }
            }

            if (!Themes.Contains(theme.ThemeID.ToString().NotNull()))
            {
                Themes.Add(theme.ThemeID.ToString().NotNull());
            }
        }
    });

    public async Task LoadInkAtlasAsync(string path)
    {
        if (InkCache.Resources.ContainsKey(path))
        {
            return;
        }

        InkCache.Resources.Add(path, false);

        var atlasFile = Parent.GetFileFromDepotPath(path);
        if (atlasFile == null || atlasFile.RootChunk is not inkTextureAtlas atlas || atlas.Slots.Count == 0)
        {
            return;
        }

        var slot = atlas.Slots[0];
        if (slot == null)
        {
            return;
        }

        var xbmFile = Parent.GetFileFromDepotPath(slot.Texture.DepotPath);
        if (xbmFile == null || xbmFile.RootChunk is not CBitmapTexture xbm)
        {
            return;
        }

        using var ddsstream = new MemoryStream();
        if (!ModTools.ConvertRedClassToDdsStream(xbm, ddsstream, out _, out var decompressedFormat, true))
        {
            return;
        }

        var image = RedImage.LoadFromDDSMemory(ddsstream.ToByteArray(), decompressedFormat);
        if (image == null)
        {
            return;
        }

        foreach (var part in slot.Parts)
        {
            var key = "ImageSource/" + path + "#" + part.PartName;
            if (!InkCache.Resources.ContainsKey(key))
            {
                var x = Math.Round(part.ClippingRectInUVCoords.Left * image.Metadata.Width);
                var y = Math.Round(part.ClippingRectInUVCoords.Top * image.Metadata.Height);
                var width = Math.Round(part.ClippingRectInUVCoords.Right * image.Metadata.Width) - x;
                var height = Math.Round(part.ClippingRectInUVCoords.Bottom * image.Metadata.Height) - y;

                if (width <= 0 || height <= 0)
                {
                    continue;
                }

                var partImage = await Task.Run(() => ImageDecoder.CreateBitmapImage(image.Crop((int)x, (int)y, (int)width, (int)height), false));
                if (partImage is not null)
                {
                    InkCache.Resources.Add(key, partImage);
                }
            }
        }

        foreach (var slice in slot.Slices)
        {
            var key = "RectF/" + path + "#" + slice.PartName;
            if (!InkCache.Resources.ContainsKey(key))
            {
                InkCache.Resources.Add(key, slice.NineSliceScaleRect);
            }
        }

        InkCache.Resources[path] = true;
    }

    public override ERedDocumentItemType DocumentItemType => ERedDocumentItemType.W2rcBuffer;

    public void ExportWidgetToFile(inkWidget widget, string filePath)
    {
        var dto = new inkWidgetSerializer(widget);
        var x = new XmlSerializer(typeof(inkWidgetSerializer));

        using var stream = File.Create(filePath);
        using var xmlWriter = XmlWriter.Create(stream, new XmlWriterSettings { Indent = true });
        x.Serialize(xmlWriter, dto);
    }

    public void ExportWidget(inkWidget widget)
    {
        var savePath = Interactions.ShowSaveFileDialog(("Export widget XML", "XML files (*.xml)|*.xml|All files (*.*)|*.*", widget.Name + ".xml", null));
        if (!string.IsNullOrWhiteSpace(savePath))
        {
            ExportWidgetToFile(widget, savePath);
        }
    }
}
