using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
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

    public static Bitmap? CreateBitmapImage(RedImage img, bool flip)
    {
        var bytes = img.GetPreview(flip);
        if (bytes.Length == 0)
        {
            return null;
        }

        using var ms = new MemoryStream(bytes);
        return new Bitmap(ms);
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
