using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models;
using WolvenKit.App.Models.Docking;
using WolvenKit.App.Services;
using WolvenKit.Common;
using WolvenKit.Common.Interfaces;
using WolvenKit.Core.Extensions;
using WolvenKit.Core.Interfaces;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;
using Path = System.IO.Path;

namespace WolvenKit.App.ViewModels.Tools;

public partial class PropertiesViewModel : ToolViewModel
{
    private readonly ILoggerService _loggerService;
    private readonly ISettingsManager _settingsManager;
    private readonly IArchiveManager _archiveManager;
    private readonly Red4ParserService _parser;
    private int _selectionGeneration;

    public const string ToolContentId = "Properties_Tool";
    public const string ToolTitle = "File Information";

    public enum TexturePreviewExtensions { xbm, envprobe, mesh, cubemap, xcube, texarray, inkatlas };
    public enum MeshPreviewExtensions { mesh, ent, w2mesh, physicalscene, morphtarget };
    public enum AudioPreviewExtensions { wem };

    /// <summary>
    /// Phase 4 (3D rendering) integration marker: false until platform 3D backends are wired.
    /// </summary>
    public bool Is3DPreviewAvailable => false;

    public PropertiesViewModel(
        IArchiveManager archiveManager,
        ILoggerService loggerService,
        ISettingsManager settingsManager,
        Red4ParserService parserService) : base(ToolTitle)
    {
        _settingsManager = settingsManager;
        _loggerService = loggerService;
        _archiveManager = archiveManager;
        _parser = parserService;

        SetupToolDefaults();
        SideInDockedMode = DockSide.Left;
        SetToNullAndResetVisibility();
    }

    [ObservableProperty] private AudioObject? _audioObject;
    [ObservableProperty] private int _selectedIndex;
    [ObservableProperty] private FileSystemModel? _pE_SelectedItem;
    [ObservableProperty] private IFileSystemViewModel? _aB_SelectedItem;
    [ObservableProperty] private bool _aB_FileInfoVisible;
    [ObservableProperty] private bool _pE_FileInfoVisible;
    [ObservableProperty] private bool _isMeshPreviewVisible;
    [ObservableProperty] private bool _isAudioPreviewVisible;
    [ObservableProperty] private bool _isImagePreviewVisible;
    [ObservableProperty] private bool _isVideoPreviewVisible;
    [ObservableProperty] private string? _exeCommand;
    [ObservableProperty] private string? _loadedModelPath;
    [ObservableProperty] private Bitmap? _loadedBitmapFrame;

    [RelayCommand]
    private void PreviewAudio(AudioObject obj) => AudioObject = obj;

    public void ExecuteSelectFile(IFileSystemViewModel model)
    {
        if (State is DockState.AutoHidden or DockState.Hidden || !_settingsManager.ShowFilePreview ||
            model is not RedFileViewModel selectedItem)
        {
            return;
        }

        var generation = Interlocked.Increment(ref _selectionGeneration);

        AB_SelectedItem = model;
        AB_FileInfoVisible = true;
        PE_FileInfoVisible = false;

        SelectedIndex = 0;
        IsMeshPreviewVisible = false;
        IsAudioPreviewVisible = false;
        IsImagePreviewVisible = false;
        IsVideoPreviewVisible = false;

        var extension = model.DisplayExtension;
        if (!Enum.TryParse<TexturePreviewExtensions>(extension, true, out _) &&
            !Enum.TryParse<MeshPreviewExtensions>(extension, true, out _) &&
            !Enum.TryParse<AudioPreviewExtensions>(extension, true, out _))
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                if (Volatile.Read(ref _selectionGeneration) != generation)
                {
                    return;
                }

                CR2WFile? cr2W;
                byte[]? audioBytes = null;
                using (var stream = new MemoryStream())
                {
                    var selectedGameFile = selectedItem.GetGameFile();
                    selectedGameFile.Extract(stream);
                    if (!_parser.TryReadRed4File(stream, out cr2W))
                    {
                        if (Enum.TryParse<AudioPreviewExtensions>(extension, true, out _))
                        {
                            stream.Seek(0, SeekOrigin.Begin);
                            audioBytes = stream.ToByteArray();
                        }
                    }
                    else if (extension.Equals("inkatlas", StringComparison.OrdinalIgnoreCase) &&
                             cr2W.RootChunk is inkTextureAtlas atlas &&
                             atlas.Slots.FirstOrDefault() is inkTextureSlot slot &&
                             slot.Texture.DepotPath != ResourcePath.Empty &&
                             _archiveManager.GetGameFile(slot.Texture.DepotPath) is { } gameFile)
                    {
                        using var stream2 = new MemoryStream();
                        gameFile.Extract(stream2);
                        _parser.TryReadRed4File(stream2, out cr2W);
                    }
                }

                if (Volatile.Read(ref _selectionGeneration) != generation)
                {
                    return;
                }

                if (audioBytes is not null)
                {
                    var audioObj = new AudioObject(Path.GetFileNameWithoutExtension(model.FullName), audioBytes);
                    ApplyOnMainThread(generation, () =>
                    {
                        AudioObject = audioObj;
                        IsAudioPreviewVisible = true;
                        SelectedIndex = 2;
                    });
                    return;
                }

                if (cr2W is not null)
                {
                    PreviewCr2wFileAsync(cr2W, generation);
                }
            }
            catch (Exception ex)
            {
                _loggerService.Error($"Failed to generate file preview: {ex.Message}");
            }
        });
    }

    public void ExecuteSelectFile(FileSystemModel model)
    {
        if (State is DockState.AutoHidden or DockState.Hidden || !_settingsManager.ShowFilePreview || model.IsDirectory)
        {
            return;
        }

        var generation = Interlocked.Increment(ref _selectionGeneration);

        PE_SelectedItem = model;
        PE_FileInfoVisible = true;
        AB_FileInfoVisible = false;

        SelectedIndex = 0;
        IsMeshPreviewVisible = false;
        IsAudioPreviewVisible = false;
        IsImagePreviewVisible = false;
        IsVideoPreviewVisible = false;

        var fullName = model.FullName;
        var extension = Path.GetExtension(fullName).TrimStart('.');
        if (!Enum.TryParse<TexturePreviewExtensions>(extension, true, out _) &&
            !Enum.TryParse<MeshPreviewExtensions>(extension, true, out _) &&
            !Enum.TryParse<AudioPreviewExtensions>(extension, true, out _) &&
            !Enum.TryParse<EUncookExtension>(extension, true, out _))
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                if (Volatile.Read(ref _selectionGeneration) != generation || !File.Exists(fullName))
                {
                    return;
                }

                CR2WFile? cr2WFile;
                using (var stream = new FileStream(fullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096,
                           FileOptions.SequentialScan))
                {
                    if (!_parser.TryReadRed4File(stream, out cr2WFile))
                    {
                        PreviewPhysicalFileAsync(fullName, extension, generation);
                        return;
                    }

                    if (extension.Equals("inkatlas", StringComparison.OrdinalIgnoreCase) &&
                        cr2WFile.RootChunk is inkTextureAtlas atlas &&
                        atlas.Slots.FirstOrDefault() is inkTextureSlot slot &&
                        slot.Texture.DepotPath != ResourcePath.Empty &&
                        _archiveManager.GetGameFile(slot.Texture.DepotPath) is { } gameFile)
                    {
                        using var stream2 = new MemoryStream();
                        gameFile.Extract(stream2);
                        _parser.TryReadRed4File(stream2, out cr2WFile);
                    }
                }

                if (Volatile.Read(ref _selectionGeneration) != generation || cr2WFile is null)
                {
                    return;
                }

                PreviewCr2wFileAsync(cr2WFile, generation);
            }
            catch (Exception ex)
            {
                _loggerService.Error($"Failed to generate file preview: {ex.Message}");
            }
        });
    }

    private void PreviewPhysicalFileAsync(string filename, string extension, int generation)
    {
        if (Enum.TryParse<AudioPreviewExtensions>(extension, true, out _))
        {
            var audioObj = new AudioObject(Path.GetFileNameWithoutExtension(filename), File.ReadAllBytes(filename));
            ApplyOnMainThread(generation, () =>
            {
                AudioObject = audioObj;
                IsAudioPreviewVisible = true;
                SelectedIndex = 2;
            });
        }
        else if (Enum.TryParse<EUncookExtension>(extension, true, out var ext))
        {
            var bmp = DecodeRawImage(filename, ext);
            if (bmp is not null)
            {
                ApplyOnMainThread(generation, () =>
                {
                    LoadedBitmapFrame = bmp;
                    IsImagePreviewVisible = true;
                    SelectedIndex = 3;
                });
            }
        }
    }

    private void PreviewCr2wFileAsync(CR2WFile cr2w, int generation)
    {
        RedBaseClass? texClass = cr2w.RootChunk switch
        {
            CBitmapTexture cbt when cbt.RenderTextureResource.RenderResourceBlobPC?.GetValue() is rendRenderTextureBlobPC => cbt,
            CCubeTexture cct when cct.RenderTextureResource.RenderResourceBlobPC?.GetValue() is rendRenderTextureBlobPC => cct,
            CTextureArray cta when cta.RenderTextureResource.RenderResourceBlobPC?.GetValue() is rendRenderTextureBlobPC => cta,
            CReflectionProbeDataResource crpdr when crpdr.TextureData.RenderResourceBlobPC.GetValue() is rendRenderTextureBlobPC => crpdr,
            _ => null,
        };

        if (texClass is null)
        {
            return;
        }

        Bitmap? bmp = null;
        try
        {
            using var image = RedImage.FromRedClass(texClass);
            bmp = ImageDecoder.CreateBitmapImage(image, true);
        }
        catch (NotImplementedException)
        {
            bmp = ImageDecoder.LoadBitmapFromResource("Resources/Media/Images/Placeholders/Error_ImageFormat.png");
            _loggerService.Error("Format of the image is invalid or unsupported.");
        }

        ApplyOnMainThread(generation, () =>
        {
            LoadedBitmapFrame = bmp;
            IsImagePreviewVisible = true;
            SelectedIndex = 3;
        });
    }

    public void SetupImage(RedBaseClass cls)
    {
        try
        {
            using var image = RedImage.FromRedClass(cls);
            LoadedBitmapFrame = ImageDecoder.CreateBitmapImage(image, true);
            IsImagePreviewVisible = true;
            SelectedIndex = 3;
        }
        catch (NotImplementedException)
        {
            LoadedBitmapFrame = ImageDecoder.LoadBitmapFromResource("Resources/Media/Images/Placeholders/Error_ImageFormat.png");
            IsImagePreviewVisible = true;
            SelectedIndex = 3;
            _loggerService.Error("Format of the image is invalid or unsupported.");
        }
    }

    public void SetupRawImage(string fileName, EUncookExtension ext)
    {
        var bmp = DecodeRawImage(fileName, ext);
        if (bmp is null)
        {
            return;
        }

        LoadedBitmapFrame = bmp;
        IsImagePreviewVisible = true;
        SelectedIndex = 3;
    }

    private Bitmap? DecodeRawImage(string fileName, EUncookExtension ext)
    {
        _ = ext;
        using var image = RedImage.LoadFromFile(fileName);
        if (image == null)
        {
            _loggerService.Error($"\"{fileName}\" could not be loaded!");
            return null;
        }

        return ImageDecoder.CreateBitmapImage(image, false);
    }

    private void ApplyOnMainThread(int generation, Action action)
    {
        DispatcherHelper.PostOnMainThread(() =>
        {
            if (Volatile.Read(ref _selectionGeneration) != generation)
            {
                return;
            }

            action();
        });
    }

    public void SetToNullAndResetVisibility()
    {
        Interlocked.Increment(ref _selectionGeneration);
        AB_SelectedItem = null;
        PE_SelectedItem = null;
        AB_FileInfoVisible = false;
        PE_FileInfoVisible = false;
        IsMeshPreviewVisible = false;
        IsAudioPreviewVisible = false;
        IsImagePreviewVisible = false;
        IsVideoPreviewVisible = false;
        LoadedBitmapFrame = null;
        AudioObject = null;
        SelectedIndex = 0;
    }

    private void SetupToolDefaults() => ContentId = ToolContentId;
}
