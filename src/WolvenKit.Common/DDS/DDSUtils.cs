using System;
using System.IO;
using System.Runtime.InteropServices;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;
using static WolvenKit.RED4.Types.Enums;

namespace WolvenKit.Common.DDS;

/// <summary>
/// Cross-platform DDS header generation and metadata utilities matching upstream DDSUtils.
/// </summary>
public static class DDSUtils
{
    public const uint DDS_MAGIC = 0x20534444; // "DDS "
    private const uint DDPF_FOURCC = 0x4;
    private const uint DDSD_CAPS = 0x1;
    private const uint DDSD_HEIGHT = 0x2;
    private const uint DDSD_WIDTH = 0x4;
    private const uint DDSD_PIXELFORMAT = 0x1000;
    private const uint DDSD_MIPMAPCOUNT = 0x20000;
    private const uint DDSD_DEPTH = 0x800000;
    private const uint DDSCAPS_COMPLEX = 0x8;
    private const uint DDSCAPS_TEXTURE = 0x1000;
    private const uint DDSCAPS_MIPMAP = 0x400000;
    private const uint DDSCAPS2_CUBEMAP = 0x200;
    private const uint DDSCAPS2_CUBEMAP_ALLFACES = 0xFC00;
    private const uint DDSCAPS2_VOLUME = 0x200000;
    private const uint FOURCC_DX10 = 0x30315844; // "DX10"

    public class DDSInfo
    {
        public ETextureCompression Compression { get; set; }
        public ETextureRawFormat RawFormat { get; set; }
        public bool IsGamma { get; set; }
        public uint Width { get; set; }
        public uint Height { get; set; }
        public uint Depth { get; set; } = 1;
        public uint MipCount { get; set; } = 1;
        public uint SliceCount { get; set; } = 1;
        public GpuWrapApieTextureType TextureType { get; set; } = GpuWrapApieTextureType.TEXTYPE_2D;
    }

    public static void GenerateAndWriteHeader(Stream stream, DDSInfo info)
    {
        var format = CommonFunctions.GetDXGIFormat(info.Compression, info.RawFormat, info.IsGamma);
        var isCube = info.TextureType == GpuWrapApieTextureType.TEXTYPE_CUBE;
        var is3D = info.TextureType == GpuWrapApieTextureType.TEXTYPE_3D;
        var sliceCount = info.SliceCount == 0 ? 1u : info.SliceCount;
        var arraySize = isCube ? Math.Max(1u, sliceCount / 6u) : sliceCount;
        var mipCount = info.MipCount == 0 ? 1u : info.MipCount;
        var depth = info.Depth == 0 ? 1u : info.Depth;

        WriteDx10Header(stream, info.Width, info.Height, depth, mipCount, arraySize, format, isCube, is3D);
    }

    public static void GenerateAndWriteHeader(Stream stream, DDSMetadata metadata)
    {
        var isCube = (metadata.MiscFlags & (uint)TEX_MISC_FLAG.TEX_MISC_TEXTURECUBE) != 0;
        var is3D = metadata.Depth > 1;
        var sliceCount = metadata.Slicecount == 0 ? 1u : metadata.Slicecount;
        var arraySize = isCube ? Math.Max(1u, sliceCount / 6u) : sliceCount;
        var mipCount = metadata.Mipscount == 0 ? 1u : metadata.Mipscount;
        var depth = metadata.Depth == 0 ? 1u : metadata.Depth;

        WriteDx10Header(stream, metadata.Width, metadata.Height, depth, mipCount, arraySize, metadata.Format, isCube, is3D);
    }

    public static void WriteDx10Header(
        Stream stream,
        uint width,
        uint height,
        uint depth,
        uint mipCount,
        uint arraySize,
        DXGI_FORMAT format,
        bool isCube = false,
        bool is3D = false)
    {
        using var bw = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);

        // 4 bytes magic
        bw.Write(DDS_MAGIC);

        // 124 bytes DDS_HEADER
        var flags = DDSD_CAPS | DDSD_HEIGHT | DDSD_WIDTH | DDSD_PIXELFORMAT;
        if (mipCount > 1) flags |= DDSD_MIPMAPCOUNT;
        if (is3D && depth > 1) flags |= DDSD_DEPTH;

        var (rowPitch, _) = ComputePitch(format, (int)width, (int)height);

        bw.Write(124u); // dwSize
        bw.Write(flags); // dwFlags
        bw.Write(height); // dwHeight
        bw.Write(width); // dwWidth
        bw.Write((uint)rowPitch); // dwPitchOrLinearSize
        bw.Write(is3D ? depth : 0u); // dwDepth
        bw.Write(mipCount); // dwMipMapCount
        for (var i = 0; i < 11; i++) bw.Write(0u); // dwReserved1[11]

        // 32 bytes DDS_PIXELFORMAT
        bw.Write(32u); // dwSize
        bw.Write(DDPF_FOURCC); // dwFlags
        bw.Write(FOURCC_DX10); // dwFourCC
        bw.Write(0u); // dwRGBBitCount
        bw.Write(0u); // dwRBitMask
        bw.Write(0u); // dwGBitMask
        bw.Write(0u); // dwBBitMask
        bw.Write(0u); // dwABitMask

        var caps = DDSCAPS_TEXTURE;
        if (mipCount > 1 || arraySize > 1 || isCube || is3D) caps |= DDSCAPS_COMPLEX;
        if (mipCount > 1) caps |= DDSCAPS_MIPMAP;

        var caps2 = 0u;
        if (isCube) caps2 |= DDSCAPS2_CUBEMAP | DDSCAPS2_CUBEMAP_ALLFACES;
        if (is3D) caps2 |= DDSCAPS2_VOLUME;

        bw.Write(caps); // dwCaps
        bw.Write(caps2); // dwCaps2
        bw.Write(0u); // dwCaps3
        bw.Write(0u); // dwCaps4
        bw.Write(0u); // dwReserved2

        // 20 bytes DDS_HEADER_DXT10
        bw.Write((uint)format); // dxgiFormat
        bw.Write(is3D ? (uint)TEX_DIMENSION.TEX_DIMENSION_TEXTURE3D : (uint)TEX_DIMENSION.TEX_DIMENSION_TEXTURE2D);
        bw.Write(isCube ? (uint)TEX_MISC_FLAG.TEX_MISC_TEXTURECUBE : 0u);
        bw.Write(Math.Max(1u, arraySize));
        bw.Write(0u); // TEX_ALPHA_MODE_UNKNOWN
    }

    public static (int RowPitch, int SlicePitch) ComputePitch(DXGI_FORMAT format, int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);

        if (IsCompressed(format))
        {
            var blockSize = format is DXGI_FORMAT.DXGI_FORMAT_BC1_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC1_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC1_UNORM_SRGB
                or DXGI_FORMAT.DXGI_FORMAT_BC4_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC4_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC4_SNORM
                ? 8
                : 16;
            var nbw = Math.Max(1, (width + 3) / 4);
            var nbh = Math.Max(1, (height + 3) / 4);
            var rowPitch = nbw * blockSize;
            return (rowPitch, rowPitch * nbh);
        }

        var bpp = BitsPerPixel(format);
        var row = (width * bpp + 7) / 8;
        return (row, row * height);
    }

    public static bool IsCompressed(DXGI_FORMAT format) => format is
        DXGI_FORMAT.DXGI_FORMAT_BC1_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC1_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC1_UNORM_SRGB or
        DXGI_FORMAT.DXGI_FORMAT_BC2_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC2_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC2_UNORM_SRGB or
        DXGI_FORMAT.DXGI_FORMAT_BC3_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC3_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC3_UNORM_SRGB or
        DXGI_FORMAT.DXGI_FORMAT_BC4_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC4_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC4_SNORM or
        DXGI_FORMAT.DXGI_FORMAT_BC5_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC5_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC5_SNORM or
        DXGI_FORMAT.DXGI_FORMAT_BC6H_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC6H_UF16 or DXGI_FORMAT.DXGI_FORMAT_BC6H_SF16 or
        DXGI_FORMAT.DXGI_FORMAT_BC7_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_BC7_UNORM or DXGI_FORMAT.DXGI_FORMAT_BC7_UNORM_SRGB;

    public static bool IsSRGB(DXGI_FORMAT format) => format is
        DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM_SRGB or
        DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM_SRGB or
        DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_UNORM_SRGB or
        DXGI_FORMAT.DXGI_FORMAT_BC1_UNORM_SRGB or
        DXGI_FORMAT.DXGI_FORMAT_BC2_UNORM_SRGB or
        DXGI_FORMAT.DXGI_FORMAT_BC3_UNORM_SRGB or
        DXGI_FORMAT.DXGI_FORMAT_BC7_UNORM_SRGB;

    public static int BitsPerPixel(DXGI_FORMAT format) => format switch
    {
        DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT or
        DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_UINT or DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_SINT => 128,
        DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_TYPELESS or DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT or
        DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_UNORM or DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_UINT or
        DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_SNORM or DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_SINT or
        DXGI_FORMAT.DXGI_FORMAT_R32G32_FLOAT => 64,
        DXGI_FORMAT.DXGI_FORMAT_R8_UNORM or DXGI_FORMAT.DXGI_FORMAT_R8_SNORM or
        DXGI_FORMAT.DXGI_FORMAT_R8_UINT or DXGI_FORMAT.DXGI_FORMAT_R8_SINT or
        DXGI_FORMAT.DXGI_FORMAT_A8_UNORM => 8,
        DXGI_FORMAT.DXGI_FORMAT_R8G8_UNORM or DXGI_FORMAT.DXGI_FORMAT_R16_UNORM or
        DXGI_FORMAT.DXGI_FORMAT_R16_FLOAT => 16,
        _ => 32
    };
}
