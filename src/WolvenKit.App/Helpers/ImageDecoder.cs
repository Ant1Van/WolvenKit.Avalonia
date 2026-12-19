using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using WolvenKit.Core.Extensions;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;

namespace WolvenKit.App.Helpers;

public static class ImageDecoder
{
    public static Bitmap? LoadBitmapFromResource(string resourcePath)
    {
        var fullPath = Path.Combine(AppContext.BaseDirectory, resourcePath.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(fullPath) ? new Bitmap(fullPath) : null;
    }

    /// <summary>
    /// Creates an Avalonia <see cref="WriteableBitmap"/> directly from raw RGBA8888 pixels without
    /// any intermediate PNG encode/decode overhead.
    /// </summary>
    public static Bitmap? CreateBitmapFromRgba(byte[] rgba, int width, int height)
    {
        if (width <= 0 || height <= 0 || rgba.Length < width * height * 4)
        {
            return null;
        }

        var bitmap = new WriteableBitmap(
            new PixelSize(width, height),
            new Vector(96, 96),
            PixelFormats.Rgba8888,
            AlphaFormat.Unpremul);

        using var fb = bitmap.Lock();
        var srcStride = width * 4;
        if (fb.RowBytes == srcStride)
        {
            Marshal.Copy(rgba, 0, fb.Address, srcStride * height);
        }
        else
        {
            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(rgba, y * srcStride, IntPtr.Add(fb.Address, y * fb.RowBytes), srcStride);
            }
        }

        return bitmap;
    }

    public static Bitmap? CreateBitmapImage(RedImage img, bool flip)
    {
        var width = (int)img.Metadata.Width;
        var height = (int)img.Metadata.Height;
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var rgba = img.GetRgbaPixels(flip);
        return CreateBitmapFromRgba(rgba, width, height);
    }

    public static Task<Bitmap?> RenderToBitmapImageDds(Stream stream, Common.DDS.DXGI_FORMAT format) =>
        Task.Run(() =>
        {
            var image = RedImage.LoadFromDDSMemory(stream.ToByteArray(), format);
            return image is null ? null : CreateBitmapImage(image, false);
        });

    public static Task<Bitmap?> RenderToBitmapImageDds(Stream stream, Enums.ETextureRawFormat format) =>
        Task.Run(() =>
        {
            var image = RedImage.LoadFromDDSMemory(stream.ToByteArray(), format);
            return image is null ? null : CreateBitmapImage(image, false);
        });

    public static Task<Bitmap?> RenderToBitmapImage(string file) =>
        Task.Run(() =>
        {
            var image = RedImage.LoadFromFile(file);
            return image is null ? null : CreateBitmapImage(image, false);
        });
}
