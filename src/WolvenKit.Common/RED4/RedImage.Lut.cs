using System;
using System.Globalization;
using System.IO;
using System.Text;
using SkiaSharp;
using WolvenKit.Common.DDS;

namespace WolvenKit.RED4.CR2W;

public partial class RedImage
{
    public void SaveToCube(string szFile) => File.WriteAllText(szFile, GetLutCube());

    public void SaveToHald(string szFile) => File.WriteAllBytes(szFile, GetHaldPreview());

    public string GetLutCube()
    {
        if (_dimension != TEX_DIMENSION.TEX_DIMENSION_TEXTURE3D ||
            _depth != _width ||
            _depth != _height ||
            _volumeRgbaFloat is null)
        {
            throw new InvalidOperationException("Image is not a cubic 3D LUT texture.");
        }

        var sb = new StringBuilder();
        sb.AppendLine($"LUT_3D_SIZE {_depth}");

        var totalPixel = _depth * _width * _height * 4;
        for (var i = 0; i < totalPixel; i += 4)
        {
            var r = _volumeRgbaFloat[i];
            var g = _volumeRgbaFloat[i + 1];
            var b = _volumeRgbaFloat[i + 2];

            sb.AppendLine($"{r.ToString("F6", CultureInfo.InvariantCulture)} {g.ToString("F6", CultureInfo.InvariantCulture)} {b.ToString("F6", CultureInfo.InvariantCulture)}");
        }

        return sb.ToString();
    }

    public static RedImage? CreateFromLutCube(string[] lines)
    {
        float[]? outData = null;
        var index = 0;
        var dimension = 0;

        foreach (var line in lines)
        {
            var strippedLine = line.Trim();

            if (string.IsNullOrEmpty(strippedLine) || strippedLine.StartsWith("TITLE ") || strippedLine.StartsWith("#"))
            {
                continue;
            }

            if (strippedLine.StartsWith("LUT_1D_SIZE"))
            {
                throw new NotSupportedException("1D cube files are not supported");
            }

            if (strippedLine.StartsWith("LUT_3D_SIZE"))
            {
                var buf = strippedLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                dimension = int.Parse(buf[1], CultureInfo.InvariantCulture);
                outData = new float[dimension * dimension * dimension * 4];
                continue;
            }

            if (outData is null)
            {
                throw new InvalidDataException("Invalid .cube file format: missing LUT_3D_SIZE header.");
            }

            var buf2 = strippedLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            outData[index++] = float.Parse(buf2[0], CultureInfo.InvariantCulture);
            outData[index++] = float.Parse(buf2[1], CultureInfo.InvariantCulture);
            outData[index++] = float.Parse(buf2[2], CultureInfo.InvariantCulture);
            outData[index++] = 1F;
        }

        if (outData is null || dimension <= 0)
        {
            return null;
        }

        var previewRgba = BuildSlice0Rgba(outData, dimension, dimension);
        var tmp = new RedImage(previewRgba, dimension, dimension, DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT)
        {
            _volumeRgbaFloat = outData,
            _depth = dimension,
            _dimension = TEX_DIMENSION.TEX_DIMENSION_TEXTURE3D
        };
        tmp.FlipV();
        return tmp;
    }

    // https://legacy.imagemagick.org/discourse-server/viewtopic.php?p=162163#p162163
    private byte[] CreateHaldImage(uint haldSize = 8)
    {
        if (_dimension != TEX_DIMENSION.TEX_DIMENSION_TEXTURE3D ||
            _depth != _width ||
            _depth != _height ||
            _volumeRgbaFloat is null)
        {
            throw new InvalidOperationException("Image is not a cubic 3D LUT texture.");
        }

        var dimension = _depth;
        var data = new float[dimension, dimension, dimension, 3];

        var r = 0;
        var g = 0;
        var b = 0;

        var totalPixel = dimension * dimension * dimension * 4;
        for (var i = 0; i < totalPixel; i += 4)
        {
            data[b, g, r, 0] = _volumeRgbaFloat[i];
            data[b, g, r, 1] = _volumeRgbaFloat[i + 1];
            data[b, g, r, 2] = _volumeRgbaFloat[i + 2];

            r++;
            if (r >= dimension)
            {
                r = 0;
                g++;
                if (g >= dimension)
                {
                    g = 0;
                    b++;
                }
            }
        }

        var range = (int)(haldSize * haldSize);
        var outData = new float[range, range, range, 3];

        var length = _depth - 1;
        var factor = 1.0 / (range - 1);

        for (b = 0; b < range; b++)
        {
            for (g = 0; g < range; g++)
            {
                for (r = 0; r < range; r++)
                {
                    var rPosition = (r * factor) * length;
                    var rIndex = (int)rPosition;
                    var rFactor = rPosition % 1D;
                    var rNext = rIndex != length ? rIndex + 1 : rIndex;

                    var gPosition = (g * factor) * length;
                    var gIndex = (int)gPosition;
                    var gFactor = gPosition % 1D;
                    var gNext = gIndex != length ? gIndex + 1 : gIndex;

                    var bPosition = (b * factor) * length;
                    var bIndex = (int)bPosition;
                    var bFactor = bPosition % 1D;
                    var bNext = bIndex != length ? bIndex + 1 : bIndex;

                    outData[b, g, r, 0] = (float)(data[bIndex, gIndex, rIndex, 0] + (data[bIndex, gIndex, rNext, 0] - data[bIndex, gIndex, rIndex, 0]) * rFactor);
                    outData[b, g, r, 1] = (float)(data[bIndex, gIndex, rIndex, 1] + (data[bIndex, gNext, rIndex, 1] - data[bIndex, gIndex, rIndex, 1]) * gFactor);
                    outData[b, g, r, 2] = (float)(data[bIndex, gIndex, rIndex, 2] + (data[bNext, gIndex, rIndex, 2] - data[bIndex, gIndex, rIndex, 2]) * bFactor);
                }
            }
        }

        var haldDimension = (int)(haldSize * haldSize * haldSize);
        var rgba = new byte[haldDimension * haldDimension * 4];
        var index = 0;

        for (b = 0; b < range; b++)
        {
            for (g = 0; g < range; g++)
            {
                for (r = 0; r < range; r++)
                {
                    rgba[index++] = (byte)Math.Clamp((int)MathF.Round(outData[b, g, r, 0] * 255f), 0, 255);
                    rgba[index++] = (byte)Math.Clamp((int)MathF.Round(outData[b, g, r, 1] * 255f), 0, 255);
                    rgba[index++] = (byte)Math.Clamp((int)MathF.Round(outData[b, g, r, 2] * 255f), 0, 255);
                    rgba[index++] = 255;
                }
            }
        }

        return EncodeSkia(rgba, haldDimension, haldDimension, SKEncodedImageFormat.Png, 100);
    }

    public byte[] GetHaldPreview(uint haldSize = 8) => CreateHaldImage(haldSize);
}
