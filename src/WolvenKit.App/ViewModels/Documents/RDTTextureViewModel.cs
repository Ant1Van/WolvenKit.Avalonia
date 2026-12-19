using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WolvenKit.App.Helpers;
using WolvenKit.App.Interaction;
using WolvenKit.Common.Model.Arguments;
using WolvenKit.Core.Interfaces;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;
using static WolvenKit.RED4.Types.Enums;

namespace WolvenKit.App.ViewModels.Documents;

public partial class RDTTextureViewModel : RedDocumentTabViewModel
{
    private readonly ILoggerService _loggerService;
    private readonly Red4ParserService _parserService;

    protected readonly RedBaseClass? _data;
    protected readonly RedImage? _redImage;

    public delegate void RenderDelegate();
    public RenderDelegate Render;

    public RDTTextureViewModel(
        RedBaseClass data,
        RedDocumentViewModel file,
        ILoggerService loggerService,
        Red4ParserService parserService) : base(file, "Texture Preview")
    {
        _loggerService = loggerService;
        _parserService = parserService;
        _data = data;

        switch (_data)
        {
            case CBitmapTexture:
            case CCubeTexture:
            case CTextureArray:
            case CReflectionProbeDataResource:
            {
                try
                {
                    _redImage = RedImage.FromRedClass(data);
                }
                catch (NotImplementedException)
                {
                    IsRendered = true;
                    _loggerService.Error("Format of the image is invalid or unsupported.");
                }
                catch (Exception e)
                {
                    _loggerService.Error($"Error while loading an image: {e.Message}");
                }
                break;
            }
            default:
                throw new NotSupportedException();
        }

        Render = SetupImage;
    }

    [ObservableProperty] private Bitmap? _image;
    [ObservableProperty] private bool _isDragging;
    [ObservableProperty] public bool _isRendered;

    public int Width => _redImage?.Metadata.Width ?? 0;
    public int Height => _redImage?.Metadata.Height ?? 0;
    public int MipLevels => _redImage?.Metadata.MipLevels ?? 0;
    public int ArraySize => _redImage?.Metadata.ArraySize ?? 1;
    public string FormatName => _redImage?.Metadata.Format.ToString() ?? "Unknown";
    public bool CanReplaceTexture => !Parent.IsReadOnly && _data is CBitmapTexture;
    public bool IsLut =>
        _data is CBitmapTexture bitmapTexture &&
        bitmapTexture.Setup.Group == GpuWrapApieTextureGroup.TEXG_Generic_LUT;
    public bool CanExportLut => IsLut && _redImage is not null;
    public bool CanImportLut => IsLut && CanReplaceTexture;

    public override void OnSelected() => Render.Invoke();

    protected void SetupImage()
    {
        if (IsRendered || _redImage == null)
        {
            return;
        }

        try
        {
            if (IsLut)
            {
                var pngBytes = _redImage.GetHaldPreview();
                if (pngBytes.Length > 0)
                {
                    using var ms = new MemoryStream(pngBytes);
                    Image = new Bitmap(ms);
                }
            }
            else
            {
                Image = ImageDecoder.CreateBitmapImage(_redImage, true);
            }
        }
        catch (Exception e)
        {
            _loggerService.Error($"Failed to render texture preview: {e.Message}");
        }

        IsRendered = true;
    }

    public byte[]? GetPngBytes() => IsLut ? _redImage?.GetHaldPreview() : _redImage?.GetPreview(true);

    public bool SaveAsCubeToFile(string filePath)
    {
        if (!CanExportLut || string.IsNullOrWhiteSpace(filePath) || _redImage is null)
        {
            return false;
        }

        var lines = _redImage.GetLutCube();
        File.WriteAllText(filePath, lines);
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanExportLut))]
    private void SaveAsCube()
    {
        var defaultName = Path.GetFileNameWithoutExtension(FilePath) + ".cube";
        var savePath = Interactions.ShowSaveFileDialog(("Save cube file", "cube Image|*.cube", defaultName, null));
        if (!string.IsNullOrWhiteSpace(savePath))
        {
            SaveAsCubeToFile(savePath);
        }
    }

    public async Task<bool> LoadFromCubeFileAsync(string filePath)
    {
        if (!CanImportLut || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        var image = RedImage.CreateFromLutCube(await File.ReadAllLinesAsync(filePath));
        if (image == null)
        {
            _loggerService.Error($"\"{filePath}\" could not be loaded!");
            return false;
        }

        return await ReplaceXbmAsync(image);
    }

    [RelayCommand(CanExecute = nameof(CanImportLut))]
    private async Task LoadFromCube()
    {
        var files = Interactions.ShowOpenFileDialog(("Load cube file", "cube files (*.cube)|*.cube|All files (*.*)|*.*", false, null));
        if (files.Length > 0 && !string.IsNullOrWhiteSpace(files[0]))
        {
            await LoadFromCubeFileAsync(files[0]);
        }
    }

    [RelayCommand(CanExecute = nameof(CanReplaceTexture))]
    private async Task ReplaceTexture()
    {
        var files = Interactions.ShowOpenFileDialog((
            "Replace texture",
            "PNG files (*.png)|*.png|TGA files (*.tga)|*.tga|DDS files (*.dds)|*.dds|BMP files (*.bmp)|*.bmp|JPG files (*.jpg)|*.jpg|All files (*.*)|*.*",
            false,
            null));
        if (files.Length > 0 && !string.IsNullOrWhiteSpace(files[0]))
        {
            await ReplaceFromFileAsync(files[0]);
        }
    }

    public async Task<bool> ReplaceFromFileAsync(string filePath)
    {
        if (!CanReplaceTexture || _data is not CBitmapTexture)
        {
            return false;
        }

        var image = RedImage.LoadFromFile(filePath);
        if (image == null)
        {
            _loggerService.Error($"\"{filePath}\" could not be loaded!");
            return false;
        }

        return await ReplaceXbmAsync(image);
    }

    private async Task<bool> ReplaceXbmAsync(RedImage newImage)
    {
        if (_data is not CBitmapTexture bitmap)
        {
            return false;
        }

        if (newImage.Metadata.Width % 2 != 0 || newImage.Metadata.Height % 2 != 0)
        {
            if (bitmap.Setup.Compression != ETextureCompression.TCM_None)
            {
                _loggerService.Error("Image dimension (width and/or height) is an odd number. To import regardless, set Compression to TCM_None at own risk.");
                return false;
            }

            if (bitmap.Setup.Group != GpuWrapApieTextureGroup.TEXG_Generic_Data)
            {
                _loggerService.Warning("Image dimension (width and/or height) is an odd number. Texture might not work as expected.");
            }
        }

        var xbmImportArgs = new XbmImportArgs(bitmap.Setup);
        var newxbm = newImage.SaveToXBM(xbmImportArgs, true);

        var replaced = false;
        if (ReferenceEquals(Parent.Cr2wFile.RootChunk, _data))
        {
            Parent.Cr2wFile.RootChunk = newxbm;
            replaced = true;
        }
        else
        {
            foreach (var embeddedFile in Parent.Cr2wFile.EmbeddedFiles)
            {
                if (ReferenceEquals(embeddedFile.Content, _data))
                {
                    embeddedFile.Content = newxbm;
                    replaced = true;
                    break;
                }
            }
        }

        if (!replaced)
        {
            return false;
        }

        await Parent.Save(null);

        Parent.TabItemViewModels.Clear();
        var path = Parent.FilePath;
        if (OpenFile(path, out var file))
        {
            Parent.Cr2wFile = file;
        }
        Parent.PopulateItems();
        Parent.SelectedIndex = Math.Min(1, Parent.TabItemViewModels.Count - 1);
        return true;
    }

    private bool OpenStream(Stream stream, string path, [NotNullWhen(true)] out CR2WFile? file)
    {
        using var reader = new BinaryReader(stream);

        if (!_parserService.TryReadRed4File(reader, out file))
        {
            _loggerService.Error($"Failed to read cr2w file {path}");
            return false;
        }

        return true;
    }

    private bool OpenFile(string path, [NotNullWhen(true)] out CR2WFile? file)
    {
        file = null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (OpenStream(stream, path, out file))
            {
                return true;
            }
        }
        catch (Exception e)
        {
            _loggerService.Error(e);
        }

        return false;
    }

    public override ERedDocumentItemType DocumentItemType => ERedDocumentItemType.W2rcBuffer;
}
