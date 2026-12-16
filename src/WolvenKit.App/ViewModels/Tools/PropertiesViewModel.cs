using System;
using System.IO;
using System.Linq;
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

        CR2WFile? cr2W;
        using (var stream = new MemoryStream())
        {
            var selectedGameFile = selectedItem.GetGameFile();
            selectedGameFile.Extract(stream);
            if (!_parser.TryReadRed4File(stream, out cr2W))
            {
                PreviewAudioStream(stream, model.FullName);
            }
        }

        if (cr2W != null)
        {
            PreviewCr2wFile(cr2W);
        }
    }

    public void ExecuteSelectFile(FileSystemModel model)
    {
        if (State is DockState.AutoHidden or DockState.Hidden || !_settingsManager.ShowFilePreview || model.IsDirectory)
        {
            return;
        }

        PE_SelectedItem = model;
        PE_FileInfoVisible = true;
        AB_FileInfoVisible = false;

        SelectedIndex = 0;
        IsMeshPreviewVisible = false;
        IsAudioPreviewVisible = false;
        IsImagePreviewVisible = false;
        IsVideoPreviewVisible = false;

        var extension = Path.GetExtension(model.FullName).TrimStart('.');
        if (!Enum.TryParse<TexturePreviewExtensions>(extension, true, out _) &&
            !Enum.TryParse<MeshPreviewExtensions>(extension, true, out _) &&
            !Enum.TryParse<AudioPreviewExtensions>(extension, true, out _) &&
            !Enum.TryParse<EUncookExtension>(extension, true, out _))
        {
            return;
        }

        CR2WFile? cr2WFile;
        using (var stream = new FileStream(model.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096,
                   FileOptions.SequentialScan))
        {
            if (!_parser.TryReadRed4File(stream, out cr2WFile))
            {
                PreviewPhysicalFile(model.FullName);
            }
            else if (extension == "inkatlas" && cr2WFile.RootChunk is inkTextureAtlas atlas &&
                     atlas.Slots.FirstOrDefault() is inkTextureSlot slot && slot.Texture.DepotPath != ResourcePath.Empty &&
                     _archiveManager.GetGameFile(slot.Texture.DepotPath) is { } gameFile)
            {
                using var stream2 = new MemoryStream();
                gameFile.Extract(stream2);
                _parser.TryReadRed4File(stream2, out cr2WFile);
            }
        }

        if (cr2WFile != null)
        {
            PreviewCr2wFile(cr2WFile);
        }
    }

    private void PreviewAudioStream(Stream stream, string filename)
    {
        var extension = Path.GetExtension(filename).TrimStart('.');
        stream.Seek(0, SeekOrigin.Begin);

        if (Enum.TryParse<AudioPreviewExtensions>(extension, true, out _))
        {
            IsAudioPreviewVisible = true;
            SelectedIndex = 2;
            AudioObject = new AudioObject(Path.GetFileNameWithoutExtension(filename), stream.ToByteArray());
        }
    }

    private void PreviewPhysicalFile(string filename)
    {
        var extension = Path.GetExtension(filename).TrimStart('.');
        if (Enum.TryParse<AudioPreviewExtensions>(extension, true, out _))
        {
            IsAudioPreviewVisible = true;
            SelectedIndex = 2;
            AudioObject = new AudioObject(Path.GetFileNameWithoutExtension(filename), File.ReadAllBytes(filename));
        }
        else if (Enum.TryParse<EUncookExtension>(extension, true, out var ext))
        {
            SetupRawImage(filename, ext);
        }
    }

    private void PreviewCr2wFile(CR2WFile cr2w)
    {
        switch (cr2w.RootChunk)
        {
            case CBitmapTexture cbt when cbt.RenderTextureResource.RenderResourceBlobPC?.GetValue() is rendRenderTextureBlobPC:
                SetupImage(cbt);
                break;
            case CCubeTexture cct when cct.RenderTextureResource.RenderResourceBlobPC?.GetValue() is rendRenderTextureBlobPC:
                SetupImage(cct);
                break;
            case CTextureArray cta when cta.RenderTextureResource.RenderResourceBlobPC?.GetValue() is rendRenderTextureBlobPC:
                SetupImage(cta);
                break;
            case CReflectionProbeDataResource crpdr when crpdr.TextureData.RenderResourceBlobPC.GetValue() is rendRenderTextureBlobPC:
                SetupImage(crpdr);
                break;
            case CMesh or MorphTargetMesh:
                // Phase 4: 3D preview deferred until cross-platform rendering backends are implemented.
                IsMeshPreviewVisible = false;
                break;
        }
    }

    public void SetupImage(RedBaseClass cls)
    {
        try
        {
            var image = RedImage.FromRedClass(cls);
            var preview = image.GetPreview(true);
            if (preview.Length > 0)
            {
                using var ms = new MemoryStream(preview);
                LoadedBitmapFrame = new Bitmap(ms);
            }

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
        var image = RedImage.LoadFromFile(fileName);
        if (image == null)
        {
            _loggerService.Error($"\"{fileName}\" could not be loaded!");
            return;
        }

        var preview = image.GetPreview(false);
        if (preview.Length > 0)
        {
            using var ms = new MemoryStream(preview);
            LoadedBitmapFrame = new Bitmap(ms);
        }

        IsImagePreviewVisible = true;
        SelectedIndex = 3;
    }

    public void SetToNullAndResetVisibility()
    {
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
