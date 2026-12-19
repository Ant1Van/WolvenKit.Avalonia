using System;
using System.IO;
using System.Runtime.InteropServices;
using BCnEncoder.Decoder;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;
using BCnEncoder.Shared.ImageFiles;
using SkiaSharp;
using WolvenKit.Common.DDS;
using WolvenKit.Common.Model.Arguments;
using WolvenKit.Core.Interfaces;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Types;
using static WolvenKit.RED4.Types.Enums;

namespace WolvenKit.RED4.CR2W;

public class TexMetadataWrapper
{
    public TexMetadataWrapper(
        int width,
        int height,
        int depth = 1,
        int arraySize = 1,
        int mipLevels = 1,
        DXGI_FORMAT format = DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM,
        TEX_DIMENSION dimension = TEX_DIMENSION.TEX_DIMENSION_TEXTURE2D,
        TEX_MISC_FLAG miscFlags = 0,
        TEX_MISC_FLAG2 miscFlags2 = 0)
    {
        Width = width;
        Height = height;
        Depth = depth;
        ArraySize = arraySize;
        MipLevels = mipLevels;
        Format = format;
        Dimension = dimension;
        MiscFlags = miscFlags;
        MiscFlags2 = miscFlags2;
    }

    public int Width { get; }
    public int Height { get; }
    public int Depth { get; }
    public int ArraySize { get; }
    public int MipLevels { get; }
    public TEX_MISC_FLAG MiscFlags { get; }
    public TEX_MISC_FLAG2 MiscFlags2 { get; }
    public DXGI_FORMAT Format { get; }
    public TEX_DIMENSION Dimension { get; }

    public bool IsCubemap() => (MiscFlags & TEX_MISC_FLAG.TEX_MISC_TEXTURECUBE) != 0;
    public bool IsPMAlpha() => (uint)GetAlphaMode() == 2u;
    public TEX_ALPHA_MODE GetAlphaMode() => (TEX_ALPHA_MODE)((uint)MiscFlags2 & 0x7);
    public bool IsVolumemap() => Dimension == TEX_DIMENSION.TEX_DIMENSION_TEXTURE3D;
}

/// <summary>
/// Cross-platform replacement for DirectXTexNet RedImage using BCnEncoder.Net (MIT) and SkiaSharp (MIT, already bundled by Avalonia).
/// Works identically on macOS ARM64, Linux ARM64/x64, and Windows x64 without DirectXTexNetImpl.dll.
/// </summary>
public partial class RedImage : IDisposable
{
    public static ILoggerService? LoggerService { private get; set; }

    private byte[] _rgbaPixels;
    private float[]? _volumeRgbaFloat;
    private int _width;
    private int _height;
    private byte[]? _rawDdsBytes;
    private DXGI_FORMAT _format;
    private int _depth = 1;
    private int _arraySize = 1;
    private int _mipLevels = 1;
    private TEX_DIMENSION _dimension = TEX_DIMENSION.TEX_DIMENSION_TEXTURE2D;
    private TEX_MISC_FLAG _miscFlags;

    private RedImage(byte[] rgbaPixels, int width, int height, DXGI_FORMAT format = DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM, byte[]? rawDdsBytes = null)
    {
        _rgbaPixels = rgbaPixels;
        _width = width;
        _height = height;
        _format = format;
        _rawDdsBytes = rawDdsBytes;
    }

    public TexMetadataWrapper Metadata => new(
        _width, _height, _depth, _arraySize, _mipLevels, _format, _dimension, _miscFlags);

    public GpuWrapApieTextureGroup Group { get; set; }
    public bool IsStreamable { get; set; }
    public bool GenerateMipMaps { get; set; }
    public byte PlatformMipBiasPC { get; set; }
    public bool AllowTextureDowngrade { get; set; }
    public uint Flags { get; set; } = 1;
    public uint Version { get; set; } = 2;
    public DXGI_FORMAT? UncompressedFormat { get; set; }
    public bool IsGamma => DDSUtils.IsSRGB(_format);

    public record RedImageTransformSettings(
        GpuWrapApieTextureGroup TextureGroup,
        bool IsGamma,
        bool VFlip,
        ETextureRawFormat RawFormat,
        ETextureCompression Compression,
        bool GenerateMipMaps,
        bool PremultiplyAlpha,
        bool IsStreamable)
    {
        public bool AllowTextureDowngrade { get; } = false;
        public byte AlphaToCoverageThreshold { get; } = 0;
    }

    public static RedImage? LoadFromFile(string filePath)
    {
        if (!File.Exists(filePath))
            return null;

        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".dds" => LoadFromDDSFile(filePath),
            ".tga" => LoadFromTGAFile(filePath),
            ".bmp" => LoadFromBMPFile(filePath),
            ".jpg" or ".jpeg" => LoadFromJPGFile(filePath),
            ".png" => LoadFromPNGFile(filePath),
            ".tif" or ".tiff" => LoadFromTIFFFile(filePath),
            ".cube" => CreateFromLutCube(File.ReadAllLines(filePath)),
            _ => FromWICBuffer(File.ReadAllBytes(filePath))
        };
    }

    public static RedImage LoadFromTGAFile(string szFile) => FromTGABuffer(File.ReadAllBytes(szFile));
    public static RedImage LoadFromBMPFile(string szFile) => FromWICBuffer(File.ReadAllBytes(szFile));
    public static RedImage LoadFromJPGFile(string szFile) => FromWICBuffer(File.ReadAllBytes(szFile));
    public static RedImage LoadFromPNGFile(string szFile) => FromWICBuffer(File.ReadAllBytes(szFile));
    public static RedImage LoadFromTIFFFile(string szFile) => FromWICBuffer(File.ReadAllBytes(szFile));

    public static RedImage FromWICBuffer(byte[] buffer)
    {
        using var decoded = SKBitmap.Decode(buffer)
            ?? throw new InvalidDataException("Could not decode image buffer with SkiaSharp.");
        var info = new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var rgbaBitmap = new SKBitmap(info);
        if (!decoded.CopyTo(rgbaBitmap, SKColorType.Rgba8888))
        {
            using var canvas = new SKCanvas(rgbaBitmap);
            canvas.DrawBitmap(decoded, 0, 0);
        }
        var bytes = new byte[info.BytesSize];
        Marshal.Copy(rgbaBitmap.GetPixels(), bytes, 0, bytes.Length);
        return new RedImage(bytes, info.Width, info.Height, DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM);
    }

    public static RedImage FromTGABuffer(byte[] buffer)
    {
        if (buffer.Length < 18)
            throw new InvalidDataException("Invalid TGA buffer.");

        var idLength = buffer[0];
        var imageType = buffer[2];
        var width = BitConverter.ToUInt16(buffer, 12);
        var height = BitConverter.ToUInt16(buffer, 14);
        var bpp = buffer[16];
        var descriptor = buffer[17];
        var topOrigin = (descriptor & 0x20) != 0;

        if ((imageType != 2 && imageType != 3) || (bpp != 24 && bpp != 32 && bpp != 8))
            throw new NotSupportedException($"Unsupported TGA format (type={imageType}, bpp={bpp}).");

        var bytesPerPixel = bpp / 8;
        var offset = 18 + idLength;
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var dstY = topOrigin ? y : (height - 1 - y);
            for (var x = 0; x < width; x++)
            {
                var srcIdx = offset + (y * width + x) * bytesPerPixel;
                var dstIdx = (dstY * width + x) * 4;
                if (bytesPerPixel == 1)
                {
                    var v = buffer[srcIdx];
                    rgba[dstIdx] = v;
                    rgba[dstIdx + 1] = v;
                    rgba[dstIdx + 2] = v;
                    rgba[dstIdx + 3] = 255;
                }
                else
                {
                    rgba[dstIdx] = buffer[srcIdx + 2];
                    rgba[dstIdx + 1] = buffer[srcIdx + 1];
                    rgba[dstIdx + 2] = buffer[srcIdx];
                    rgba[dstIdx + 3] = bytesPerPixel == 4 ? buffer[srcIdx + 3] : (byte)255;
                }
            }
        }
        return new RedImage(rgba, width, height, DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM);
    }

    public static RedImage LoadFromDDSFile(string szFile, DXGI_FORMAT format = DXGI_FORMAT.DXGI_FORMAT_UNKNOWN) =>
        LoadFromDDSMemory(File.ReadAllBytes(szFile), format)
        ?? throw new InvalidDataException($"Could not decode DDS file: {szFile}");

    public static RedImage? LoadFromDDSMemory(byte[] buffer) => LoadFromDDSMemory(buffer, DXGI_FORMAT.DXGI_FORMAT_UNKNOWN);

    public static RedImage? LoadFromDDSMemory(byte[] buffer, ETextureRawFormat format) =>
        LoadFromDDSMemory(buffer, CommonFunctions.GetDXGIFormat(ETextureCompression.TCM_None, format, false));

    public static RedImage? LoadFromDDSMemory(byte[] buffer, DXGI_FORMAT format)
    {
        if (buffer.Length < 128)
            return null;

        // Fast-path DX10 3D volume textures (e.g. Cyberpunk 2077 3D LUTs in R32F / R16F / R8G8B8A8 / R10G10B10A2)
        if (TryLoadDx10VolumeDds(buffer, format, out var volumeImage))
            return volumeImage;

        using var ms = new MemoryStream(buffer);
        var dds = DdsFile.Load(ms);
        var decoder = new BcDecoder();
        decoder.Options.IsParallel = true;
        var pixels = decoder.Decode(dds);
        var width = (int)dds.header.dwWidth;
        var height = (int)dds.header.dwHeight;

        var rgba = new byte[width * height * 4];
        MemoryMarshal.AsBytes(pixels.AsSpan()).CopyTo(rgba);

        var detectedFormat = format != DXGI_FORMAT.DXGI_FORMAT_UNKNOWN
            ? format
            : (dds.dx10Header.dxgiFormat != DxgiFormat.DxgiFormatUnknown
                ? (DXGI_FORMAT)(uint)dds.dx10Header.dxgiFormat
                : DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM);

        var red = new RedImage(rgba, width, height, detectedFormat, buffer)
        {
            _mipLevels = Math.Max(1, (int)dds.header.dwMipMapCount),
            _depth = Math.Max(1, (int)dds.header.dwDepth),
            _arraySize = Math.Max(1, (int)dds.dx10Header.arraySize),
            _dimension = dds.dx10Header.resourceDimension == D3D10ResourceDimension.D3D10ResourceDimensionTexture3D
                ? TEX_DIMENSION.TEX_DIMENSION_TEXTURE3D
                : TEX_DIMENSION.TEX_DIMENSION_TEXTURE2D
        };
        if (dds.dx10Header.miscFlag == 4)
            red._miscFlags = TEX_MISC_FLAG.TEX_MISC_TEXTURECUBE;
        return red;
    }

    private static bool TryLoadDx10VolumeDds(byte[] buffer, DXGI_FORMAT overrideFormat, out RedImage? result)
    {
        result = null;
        if (buffer.Length < 148)
            return false;

        // "DDS " magic + "DX10" fourCC at offset 84
        if (BitConverter.ToUInt32(buffer, 0) != 0x20534444u || BitConverter.ToUInt32(buffer, 84) != 0x30315844u)
            return false;

        var height = (int)BitConverter.ToUInt32(buffer, 12);
        var width = (int)BitConverter.ToUInt32(buffer, 16);
        var depth = Math.Max(1, (int)BitConverter.ToUInt32(buffer, 24));
        var mipLevels = Math.Max(1, (int)BitConverter.ToUInt32(buffer, 28));
        var dx10Format = (DXGI_FORMAT)BitConverter.ToUInt32(buffer, 128);
        var resourceDim = BitConverter.ToUInt32(buffer, 132); // 4 == TEXTURE3D
        var arraySize = Math.Max(1, (int)BitConverter.ToUInt32(buffer, 140));
        var fmt = overrideFormat != DXGI_FORMAT.DXGI_FORMAT_UNKNOWN ? overrideFormat : dx10Format;

        if (resourceDim != 4 && depth <= 1)
            return false;

        var voxelCount = width * height * depth;
        if (voxelCount <= 0)
            return false;

        var payloadOffset = 148;
        var floatData = new float[voxelCount * 4];

        switch (fmt)
        {
            case DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT:
            {
                var needed = voxelCount * 16;
                if (buffer.Length < payloadOffset + needed) return false;
                Buffer.BlockCopy(buffer, payloadOffset, floatData, 0, needed);
                break;
            }
            case DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT:
            {
                var needed = voxelCount * 8;
                if (buffer.Length < payloadOffset + needed) return false;
                for (var i = 0; i < voxelCount * 4; i++)
                {
                    var bits = BitConverter.ToUInt16(buffer, payloadOffset + i * 2);
                    floatData[i] = (float)BitConverter.UInt16BitsToHalf(bits);
                }
                break;
            }
            case DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_UNORM:
            {
                var needed = voxelCount * 8;
                if (buffer.Length < payloadOffset + needed) return false;
                for (var i = 0; i < voxelCount * 4; i++)
                {
                    floatData[i] = BitConverter.ToUInt16(buffer, payloadOffset + i * 2) / 65535f;
                }
                break;
            }
            case DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM:
            case DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM_SRGB:
            {
                var needed = voxelCount * 4;
                if (buffer.Length < payloadOffset + needed) return false;
                for (var i = 0; i < voxelCount * 4; i++)
                {
                    floatData[i] = buffer[payloadOffset + i] / 255f;
                }
                break;
            }
            case DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM:
            case DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM_SRGB:
            {
                var needed = voxelCount * 4;
                if (buffer.Length < payloadOffset + needed) return false;
                for (var v = 0; v < voxelCount; v++)
                {
                    var s = payloadOffset + v * 4;
                    var d = v * 4;
                    floatData[d] = buffer[s + 2] / 255f;
                    floatData[d + 1] = buffer[s + 1] / 255f;
                    floatData[d + 2] = buffer[s] / 255f;
                    floatData[d + 3] = buffer[s + 3] / 255f;
                }
                break;
            }
            case DXGI_FORMAT.DXGI_FORMAT_R10G10B10A2_UNORM:
            {
                var needed = voxelCount * 4;
                if (buffer.Length < payloadOffset + needed) return false;
                for (var v = 0; v < voxelCount; v++)
                {
                    var packed = BitConverter.ToUInt32(buffer, payloadOffset + v * 4);
                    var d = v * 4;
                    floatData[d] = (packed & 0x3FFu) / 1023f;
                    floatData[d + 1] = ((packed >> 10) & 0x3FFu) / 1023f;
                    floatData[d + 2] = ((packed >> 20) & 0x3FFu) / 1023f;
                    floatData[d + 3] = ((packed >> 30) & 0x3u) / 3f;
                }
                break;
            }
            default:
                return false;
        }

        var previewRgba = BuildSlice0Rgba(floatData, width, height);
        result = new RedImage(previewRgba, width, height, fmt, buffer)
        {
            _volumeRgbaFloat = floatData,
            _mipLevels = mipLevels,
            _depth = depth,
            _arraySize = arraySize,
            _dimension = TEX_DIMENSION.TEX_DIMENSION_TEXTURE3D
        };
        return true;
    }

    private static byte[] BuildSlice0Rgba(float[] volumeFloat, int width, int height)
    {
        var pixelCount = width * height;
        var rgba = new byte[pixelCount * 4];
        for (var i = 0; i < pixelCount * 4; i++)
        {
            rgba[i] = (byte)Math.Clamp((int)MathF.Round(volumeFloat[i] * 255f), 0, 255);
        }
        return rgba;
    }

    public static RedImage FromRedFile(CR2WFile cr2wFile)
    {
        ArgumentNullException.ThrowIfNull(cr2wFile);
        return FromRedClass(cr2wFile.RootChunk);
    }

    public static RedImage FromRedClass(RedBaseClass cls) => cls switch
    {
        CBitmapTexture cBitmap => FromXBM(cBitmap),
        CTextureArray cTextureArray => FromTexArray(cTextureArray),
        CCubeTexture cCubeTexture => FromCubeMap(cCubeTexture),
        CReflectionProbeDataResource probe => FromEnvProbe(probe),
        _ => throw new NotSupportedException($"Unsupported texture class: {cls?.GetType().Name}")
    };

    public static RedImage FromXBM(CBitmapTexture bitmapTexture)
    {
        if (bitmapTexture.Setup is not { } setup ||
            bitmapTexture.RenderTextureResource.RenderResourceBlobPC.Chunk is not rendRenderTextureBlobPC blob)
            throw new ArgumentException(nameof(bitmapTexture));
        return Create(setup, blob);
    }

    public static RedImage FromTexArray(CTextureArray textureArray)
    {
        if (textureArray.Setup is not { } setup ||
            textureArray.RenderTextureResource.RenderResourceBlobPC.Chunk is not rendRenderTextureBlobPC blob)
            throw new ArgumentException(nameof(textureArray));
        return Create(setup, blob);
    }

    public static RedImage FromCubeMap(CCubeTexture cubeTexture)
    {
        if (cubeTexture.Setup is not { } setup ||
            cubeTexture.RenderTextureResource.RenderResourceBlobPC.Chunk is not rendRenderTextureBlobPC blob)
            throw new ArgumentException(nameof(cubeTexture));
        return Create(setup, blob);
    }

    public static RedImage FromEnvProbe(CReflectionProbeDataResource probe)
    {
        if (probe.TextureData.RenderResourceBlobPC.Chunk is not rendRenderTextureBlobPC blob)
            throw new ArgumentException(nameof(probe));
        return Create(new STextureGroupSetup(), blob);
    }

    private static RedImage Create(STextureGroupSetup setup, rendRenderTextureBlobPC blob)
    {
        var info = new DDSUtils.DDSInfo
        {
            Compression = setup.Compression,
            RawFormat = setup.RawFormat,
            IsGamma = setup.IsGamma,
            Width = blob.Header.SizeInfo.Width,
            Height = blob.Header.SizeInfo.Height,
            Depth = blob.Header.SizeInfo.Depth,
            MipCount = blob.Header.TextureInfo.MipCount,
            SliceCount = blob.Header.TextureInfo.SliceCount,
            TextureType = blob.Header.TextureInfo.Type
        };

        var result = Create(info, blob.TextureData.Buffer.GetBytes());
        result.Group = setup.Group;
        result.IsStreamable = setup.IsStreamable;
        result.PlatformMipBiasPC = setup.PlatformMipBiasPC;
        result.AllowTextureDowngrade = setup.AllowTextureDowngrade;
        result.Flags = blob.Header.Flags;
        result.Version = blob.Header.Version;
        return result;
    }

    public static RedImage Create(DDSUtils.DDSInfo info, byte[] imgData)
    {
        using var ms = new MemoryStream(148 + imgData.Length);
        DDSUtils.GenerateAndWriteHeader(ms, info);
        ms.Write(imgData, 0, imgData.Length);
        var ddsBytes = ms.ToArray();

        var format = CommonFunctions.GetDXGIFormat(info.Compression, info.RawFormat, info.IsGamma);
        var result = LoadFromDDSMemory(ddsBytes, format)
            ?? throw new InvalidDataException("Failed to decode RED4 texture buffer as DDS.");
        if (DDSUtils.IsCompressed(format))
            result.UncompressedFormat = CommonFunctions.GetDXGIFormat(ETextureCompression.TCM_None, info.RawFormat, info.IsGamma);
        return result;
    }

    public void FlipV()
    {
        var stride = _width * 4;
        var temp = new byte[stride];
        for (var y = 0; y < _height / 2; y++)
        {
            var top = y * stride;
            var bottom = (_height - 1 - y) * stride;
            Buffer.BlockCopy(_rgbaPixels, top, temp, 0, stride);
            Buffer.BlockCopy(_rgbaPixels, bottom, _rgbaPixels, top, stride);
            Buffer.BlockCopy(temp, 0, _rgbaPixels, bottom, stride);
        }

        if (_volumeRgbaFloat is not null && _depth > 0)
        {
            var rowFloats = _width * 4;
            var sliceFloats = rowFloats * _height;
            var rowTemp = new float[rowFloats];
            for (var z = 0; z < _depth; z++)
            {
                var sliceBase = z * sliceFloats;
                for (var y = 0; y < _height / 2; y++)
                {
                    var top = sliceBase + y * rowFloats;
                    var bottom = sliceBase + (_height - 1 - y) * rowFloats;
                    Array.Copy(_volumeRgbaFloat, top, rowTemp, 0, rowFloats);
                    Array.Copy(_volumeRgbaFloat, bottom, _volumeRgbaFloat, top, rowFloats);
                    Array.Copy(rowTemp, 0, _volumeRgbaFloat, bottom, rowFloats);
                }
            }
        }

        _rawDdsBytes = null;
    }

    public RedImage Crop(int x, int y, int width, int height)
    {
        var cx = Math.Clamp(x, 0, Math.Max(0, _width - 1));
        var cy = Math.Clamp(y, 0, Math.Max(0, _height - 1));
        var cw = Math.Clamp(width, 1, _width - cx);
        var ch = Math.Clamp(height, 1, _height - cy);
        var cropped = new byte[cw * ch * 4];
        for (var row = 0; row < ch; row++)
        {
            Buffer.BlockCopy(_rgbaPixels, ((cy + row) * _width + cx) * 4, cropped, row * cw * 4, cw * 4);
        }
        return new RedImage(cropped, cw, ch, _format);
    }

    public void Convert(DXGI_FORMAT format)
    {
        _format = format;
        _rawDdsBytes = null;
    }

    public byte[] GetRgbaPixels(bool flip)
    {
        if (!flip)
        {
            return (byte[])_rgbaPixels.Clone();
        }

        var flipped = new byte[_rgbaPixels.Length];
        var stride = _width * 4;
        for (var y = 0; y < _height; y++)
        {
            Buffer.BlockCopy(_rgbaPixels, (_height - 1 - y) * stride, flipped, y * stride, stride);
        }

        return flipped;
    }

    public byte[] GetPreview(bool flip, int imageIndex = 0)
    {
        var pixels = (byte[])_rgbaPixels.Clone();
        if (flip)
        {
            var tmp = new RedImage(pixels, _width, _height, _format);
            tmp.FlipV();
            return tmp.SaveToPNGMemory();
        }
        return EncodeSkia(_rgbaPixels, _width, _height, SKEncodedImageFormat.Png, 100);
    }

    public void SaveToDDS(string szFile) => File.WriteAllBytes(szFile, SaveToDDSMemory());

    public byte[] SaveToDDSMemory() =>
        _rawDdsBytes ?? EncodeToDds(_rgbaPixels, _width, _height, _format, generateMipMaps: false, out _);

    public void SaveToPNG(string szFile) => File.WriteAllBytes(szFile, SaveToPNGMemory());
    public byte[] SaveToPNGMemory() => EncodeSkia(_rgbaPixels, _width, _height, SKEncodedImageFormat.Png, 100);

    public void SaveToTGA(string szFile) => File.WriteAllBytes(szFile, SaveToTGAMemory());
    public byte[] SaveToTGAMemory()
    {
        var header = new byte[18];
        header[2] = 2; // uncompressed true-color
        BitConverter.GetBytes((ushort)_width).CopyTo(header, 12);
        BitConverter.GetBytes((ushort)_height).CopyTo(header, 14);
        header[16] = 32; // 32-bit BGRA
        header[17] = 0x28; // top-left origin + 8 alpha bits

        var output = new byte[18 + _width * _height * 4];
        Buffer.BlockCopy(header, 0, output, 0, 18);
        for (var i = 0; i < _width * _height; i++)
        {
            var src = i * 4;
            var dst = 18 + src;
            output[dst] = _rgbaPixels[src + 2];
            output[dst + 1] = _rgbaPixels[src + 1];
            output[dst + 2] = _rgbaPixels[src];
            output[dst + 3] = _rgbaPixels[src + 3];
        }
        return output;
    }

    public void SaveToBMP(string szFile) => File.WriteAllBytes(szFile, SaveToBMPMemory());
    public byte[] SaveToBMPMemory() => EncodeSkia(_rgbaPixels, _width, _height, SKEncodedImageFormat.Bmp, 100);

    public void SaveToJPEG(string szFile) => File.WriteAllBytes(szFile, SaveToJPEGMemory());
    public byte[] SaveToJPEGMemory() => EncodeSkia(_rgbaPixels, _width, _height, SKEncodedImageFormat.Jpeg, 95);

    public void SaveToTIFF(string szFile) => File.WriteAllBytes(szFile, SaveToTIFFMemory());
    public byte[] SaveToTIFFMemory() => SaveToPNGMemory();

    public CBitmapTexture SaveToXBM(XbmImportArgs args, bool vFlip)
    {
        if (args.Compression == ETextureCompression.TCM_DXTAlpha)
            args.PremultiplyAlpha = true;

        var settings = new RedImageTransformSettings(
            args.TextureGroup, args.IsGamma, vFlip, args.RawFormat,
            args.Compression, args.GenerateMipMaps, args.PremultiplyAlpha, args.IsStreamable);
        var (setup, blob) = GetSetupAndBlob(settings);

        return new CBitmapTexture
        {
            CookingPlatform = ECookingPlatform.PLATFORM_PC,
            Width = (uint)blob.Header.SizeInfo.Width,
            Height = (uint)blob.Header.SizeInfo.Height,
            Depth = (uint)blob.Header.SizeInfo.Depth,
            RenderTextureResource = { RenderResourceBlobPC = new CHandle<IRenderResourceBlob>(blob) },
            Setup = setup
        };
    }

    public CTextureArray SaveToTexArray()
    {
        var (setup, blob) = GetSetupAndBlob(new RedImageTransformSettings(default, default, default, default, default, false, default, default));
        return new CTextureArray
        {
            CookingPlatform = ECookingPlatform.PLATFORM_PC,
            RenderTextureResource = { RenderResourceBlobPC = new CHandle<IRenderResourceBlob>(blob) },
            Setup = setup
        };
    }

    public CCubeTexture SaveToCubeMap()
    {
        var (setup, blob) = GetSetupAndBlob(new RedImageTransformSettings(default, default, default, default, default, false, default, default));
        return new CCubeTexture
        {
            CookingPlatform = ECookingPlatform.PLATFORM_PC,
            RenderTextureResource = { RenderResourceBlobPC = new CHandle<IRenderResourceBlob>(blob) },
            Setup = setup
        };
    }

    private (STextureGroupSetup, rendRenderTextureBlobPC) GetSetupAndBlob(RedImageTransformSettings settings)
    {
        var outFormat = CommonFunctions.GetDXGIFormat(settings.Compression, settings.RawFormat, settings.IsGamma);

        if (_dimension == TEX_DIMENSION.TEX_DIMENSION_TEXTURE3D && _volumeRgbaFloat is not null && _depth > 1)
        {
            return GetSetupAndBlob3D(settings, outFormat);
        }

        var workPixels = (byte[])_rgbaPixels.Clone();
        var work = new RedImage(workPixels, _width, _height, _format);
        if (settings.VFlip)
            work.FlipV();

        if (settings.PremultiplyAlpha)
        {
            for (var i = 0; i < workPixels.Length; i += 4)
            {
                var a = workPixels[i + 3] / 255f;
                workPixels[i] = (byte)(workPixels[i] * a);
                workPixels[i + 1] = (byte)(workPixels[i + 1] * a);
                workPixels[i + 2] = (byte)(workPixels[i + 2] * a);
            }
        }

        var ddsBytes = EncodeToDds(workPixels, _width, _height, outFormat, settings.GenerateMipMaps, out var mipCount);
        var pixelPayload = ddsBytes.Length > 148 ? ddsBytes[148..] : ddsBytes;

        var setup = new STextureGroupSetup
        {
            HasMipchain = mipCount > 1,
            Compression = settings.Compression,
            RawFormat = settings.RawFormat,
            IsGamma = DDSUtils.IsSRGB(outFormat),
            AllowTextureDowngrade = settings.AllowTextureDowngrade,
            AlphaToCoverageThreshold = settings.AlphaToCoverageThreshold,
            Group = settings.TextureGroup,
            IsStreamable = settings.IsStreamable
        };
        var mipBiasMax = (byte)Math.Max(0, mipCount - 3);
        setup.PlatformMipBiasPC = Math.Clamp(PlatformMipBiasPC, (byte)0, mipBiasMax);
        setup.PlatformMipBiasConsole = Math.Clamp(PlatformMipBiasPC, (byte)0, mipBiasMax);

        var blob = new rendRenderTextureBlobPC();
        blob.Header.Flags = Flags;
        blob.Header.Version = Version;
        blob.Header.SizeInfo.Width = (CUInt16)_width;
        blob.Header.SizeInfo.Height = (CUInt16)_height;
        blob.Header.SizeInfo.Depth = (CUInt16)1;
        blob.Header.TextureInfo.DataAlignment = 8;
        blob.Header.TextureInfo.MipCount = (CUInt8)mipCount;
        blob.Header.TextureInfo.Type = GpuWrapApieTextureType.TEXTYPE_2D;
        blob.Header.TextureInfo.TextureDataSize = (uint)pixelPayload.Length;
        blob.Header.TextureInfo.SliceCount = 1;

        uint offset = 0;
        var w = _width;
        var h = _height;
        for (var m = 0; m < mipCount; m++)
        {
            var (rowPitch, slicePitch) = DDSUtils.ComputePitch(outFormat, w, h);
            blob.Header.MipMapInfo.Add(new rendRenderTextureBlobMipMapInfo
            {
                Layout = { RowPitch = (uint)rowPitch, SlicePitch = (uint)slicePitch },
                Placement = { Offset = offset, Size = (uint)slicePitch }
            });
            offset += (uint)slicePitch;
            w = Math.Max(1, w / 2);
            h = Math.Max(1, h / 2);
        }
        blob.Header.TextureInfo.SliceSize = offset;
        blob.TextureData = new SerializationDeferredDataBuffer(pixelPayload)
        {
            Buffer = { Flags = 131072 }
        };

        return (setup, blob);
    }

    private (STextureGroupSetup, rendRenderTextureBlobPC) GetSetupAndBlob3D(RedImageTransformSettings settings, DXGI_FORMAT outFormat)
    {
        var voxels = (float[])_volumeRgbaFloat!.Clone();
        if (settings.VFlip)
        {
            var sliceFloats = _width * _height * 4;
            var rowFloats = _width * 4;
            var tmpRow = new float[rowFloats];
            for (var z = 0; z < _depth; z++)
            {
                var sliceBase = z * sliceFloats;
                for (var y = 0; y < _height / 2; y++)
                {
                    var top = sliceBase + y * rowFloats;
                    var bot = sliceBase + (_height - 1 - y) * rowFloats;
                    Array.Copy(voxels, top, tmpRow, 0, rowFloats);
                    Array.Copy(voxels, bot, voxels, top, rowFloats);
                    Array.Copy(tmpRow, 0, voxels, bot, rowFloats);
                }
            }
        }

        var voxelCount = _width * _height * _depth;
        byte[] pixelPayload;
        switch (outFormat)
        {
            case DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT:
                pixelPayload = new byte[voxelCount * 16];
                Buffer.BlockCopy(voxels, 0, pixelPayload, 0, pixelPayload.Length);
                break;
            case DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT:
                pixelPayload = new byte[voxelCount * 8];
                for (var i = 0; i < voxelCount * 4; i++)
                {
                    var bits = BitConverter.HalfToUInt16Bits((System.Half)voxels[i]);
                    pixelPayload[i * 2] = (byte)(bits & 0xFF);
                    pixelPayload[i * 2 + 1] = (byte)(bits >> 8);
                }
                break;
            case DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_UNORM:
                pixelPayload = new byte[voxelCount * 8];
                for (var i = 0; i < voxelCount * 4; i++)
                {
                    var v = (ushort)Math.Clamp(MathF.Round(voxels[i] * 65535f), 0f, 65535f);
                    pixelPayload[i * 2] = (byte)(v & 0xFF);
                    pixelPayload[i * 2 + 1] = (byte)(v >> 8);
                }
                break;
            case DXGI_FORMAT.DXGI_FORMAT_R10G10B10A2_UNORM:
                pixelPayload = new byte[voxelCount * 4];
                for (var v = 0; v < voxelCount; v++)
                {
                    var s = v * 4;
                    var r = (uint)Math.Clamp(MathF.Round(voxels[s] * 1023f), 0f, 1023f);
                    var g = (uint)Math.Clamp(MathF.Round(voxels[s + 1] * 1023f), 0f, 1023f);
                    var b = (uint)Math.Clamp(MathF.Round(voxels[s + 2] * 1023f), 0f, 1023f);
                    var a = (uint)Math.Clamp(MathF.Round(voxels[s + 3] * 3f), 0f, 3f);
                    var packed = r | (g << 10) | (b << 20) | (a << 30);
                    BitConverter.TryWriteBytes(pixelPayload.AsSpan(v * 4, 4), packed);
                }
                break;
            case DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM:
            case DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM_SRGB:
                pixelPayload = new byte[voxelCount * 4];
                for (var v = 0; v < voxelCount; v++)
                {
                    var s = v * 4;
                    pixelPayload[s] = (byte)Math.Clamp(MathF.Round(voxels[s + 2] * 255f), 0f, 255f);
                    pixelPayload[s + 1] = (byte)Math.Clamp(MathF.Round(voxels[s + 1] * 255f), 0f, 255f);
                    pixelPayload[s + 2] = (byte)Math.Clamp(MathF.Round(voxels[s] * 255f), 0f, 255f);
                    pixelPayload[s + 3] = (byte)Math.Clamp(MathF.Round(voxels[s + 3] * 255f), 0f, 255f);
                }
                break;
            default:
                outFormat = DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM;
                pixelPayload = new byte[voxelCount * 4];
                for (var i = 0; i < voxelCount * 4; i++)
                {
                    pixelPayload[i] = (byte)Math.Clamp(MathF.Round(voxels[i] * 255f), 0f, 255f);
                }
                break;
        }

        var setup = new STextureGroupSetup
        {
            HasMipchain = false,
            Compression = settings.Compression,
            RawFormat = settings.RawFormat,
            IsGamma = DDSUtils.IsSRGB(outFormat),
            AllowTextureDowngrade = settings.AllowTextureDowngrade,
            AlphaToCoverageThreshold = settings.AlphaToCoverageThreshold,
            Group = settings.TextureGroup,
            IsStreamable = settings.IsStreamable,
            PlatformMipBiasPC = 0,
            PlatformMipBiasConsole = 0,
        };

        var (rowPitch, slicePitch) = DDSUtils.ComputePitch(outFormat, _width, _height);
        var blob = new rendRenderTextureBlobPC();
        blob.Header.Flags = Flags;
        blob.Header.Version = Version;
        blob.Header.SizeInfo.Width = (CUInt16)_width;
        blob.Header.SizeInfo.Height = (CUInt16)_height;
        blob.Header.SizeInfo.Depth = (CUInt16)_depth;
        blob.Header.TextureInfo.DataAlignment = 8;
        blob.Header.TextureInfo.MipCount = 1;
        blob.Header.TextureInfo.Type = GpuWrapApieTextureType.TEXTYPE_3D;
        blob.Header.TextureInfo.TextureDataSize = (uint)pixelPayload.Length;
        blob.Header.TextureInfo.SliceCount = 1;
        blob.Header.TextureInfo.SliceSize = (uint)pixelPayload.Length;
        blob.Header.MipMapInfo.Add(new rendRenderTextureBlobMipMapInfo
        {
            Layout = { RowPitch = (uint)rowPitch, SlicePitch = (uint)slicePitch },
            Placement = { Offset = 0, Size = (uint)pixelPayload.Length }
        });
        blob.TextureData = new SerializationDeferredDataBuffer(pixelPayload)
        {
            Buffer = { Flags = 131072 }
        };

        return (setup, blob);
    }

    private static byte[] EncodeSkia(byte[] rgba, int width, int height, SKEncodedImageFormat format, int quality)
    {
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var handle = GCHandle.Alloc(rgba, GCHandleType.Pinned);
        try
        {
            using var image = SKImage.FromPixels(info, handle.AddrOfPinnedObject(), info.RowBytes);
            using var data = image.Encode(format, quality);
            return data.ToArray();
        }
        finally
        {
            handle.Free();
        }
    }

    private static byte[] EncodeToDds(byte[] rgba, int width, int height, DXGI_FORMAT format, bool generateMipMaps, out int mipCount)
    {
        var encoder = new BcEncoder
        {
            OutputOptions =
            {
                GenerateMipMaps = generateMipMaps,
                Quality = CompressionQuality.Balanced,
                Format = MapToCompressionFormat(format),
                FileFormat = OutputFileFormat.Dds
            }
        };

        var dds = encoder.EncodeToDds(rgba, width, height, PixelFormat.Rgba32);
        mipCount = Math.Max(1, (int)dds.header.dwMipMapCount);

        using var rawOut = new MemoryStream();
        dds.Write(rawOut);
        var encoded = rawOut.ToArray();

        if (encoded.Length >= 128 && BitConverter.ToUInt32(encoded, 84) != 0x30315844)
        {
            using var dx10 = new MemoryStream(148 + (encoded.Length - 128));
            DDSUtils.WriteDx10Header(dx10, (uint)width, (uint)height, 1, (uint)mipCount, 1, format);
            dx10.Write(encoded, 128, encoded.Length - 128);
            return dx10.ToArray();
        }
        return encoded;
    }

    private static CompressionFormat MapToCompressionFormat(DXGI_FORMAT format) => format switch
    {
        DXGI_FORMAT.DXGI_FORMAT_BC1_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC1_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC1_UNORM_SRGB => CompressionFormat.Bc1WithAlpha,
        DXGI_FORMAT.DXGI_FORMAT_BC2_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC2_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC2_UNORM_SRGB => CompressionFormat.Bc2,
        DXGI_FORMAT.DXGI_FORMAT_BC3_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC3_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC3_UNORM_SRGB => CompressionFormat.Bc3,
        DXGI_FORMAT.DXGI_FORMAT_BC4_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC4_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC4_SNORM => CompressionFormat.Bc4,
        DXGI_FORMAT.DXGI_FORMAT_BC5_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC5_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC5_SNORM => CompressionFormat.Bc5,
        DXGI_FORMAT.DXGI_FORMAT_BC7_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC7_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC7_UNORM_SRGB => CompressionFormat.Bc7,
        DXGI_FORMAT.DXGI_FORMAT_R8_UNORM => CompressionFormat.R,
        DXGI_FORMAT.DXGI_FORMAT_R8G8_UNORM => CompressionFormat.Rg,
        DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM or DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM_SRGB => CompressionFormat.Bgra,
        _ => CompressionFormat.Rgba
    };

    public void Dispose()
    {
        GC.SuppressFinalize(this);
    }
}
