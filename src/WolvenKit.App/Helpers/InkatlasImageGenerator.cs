using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiaSharp;
using WolvenKit.App.Models.ProjectManagement.Project;
using WolvenKit.Core.Exceptions;
using WolvenKit.Interfaces.Extensions;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.Types;

namespace WolvenKit.App.Helpers;

/// <summary>
/// Cross-platform SkiaSharp port of upstream InkatlasImageGenerator (replaces System.Drawing.Bitmap/Graphics).
/// </summary>
public static class InkatlasImageGenerator
{
    public static bool GenerateAtlas(
        string pngFolder,
        string relativeSourcePath,
        string atlasFileName,
        int tileWidth,
        int tileHeight,
        Cr2WTools cr2WTools,
        Cp77Project activeProject)
    {
        var parts = CreateAtlasImages(pngFolder, relativeSourcePath, atlasFileName, activeProject, tileWidth, tileHeight);

        var inkatlas = CreateInkatlas(relativeSourcePath, atlasFileName, parts);

        var absoluteSourcePath = Path.Combine(activeProject.ModDirectory, relativeSourcePath.Replace('\\', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(absoluteSourcePath);

        var destFileName = Path.Combine(absoluteSourcePath, $"{atlasFileName.Replace(".inkatlas", "")}.inkatlas");
        var writtenToOriginalPath = true;

        if (File.Exists(destFileName))
        {
            try
            {
                File.Delete(destFileName);
            }
            catch
            {
                destFileName = destFileName.Replace(".inkatlas", "_new.inkatlas");
                writtenToOriginalPath = false;
            }
        }

        var cr2WFile = new CR2WFile { RootChunk = inkatlas };
        cr2WTools.WriteCr2W(cr2WFile, destFileName);
        return writtenToOriginalPath;
    }

    public static void GenerateDummyIcons(string folderPath, string prefix, string[] variants)
    {
        Directory.CreateDirectory(folderPath);
        try
        {
            foreach (var file in Directory.GetFiles(folderPath))
            {
                File.Delete(file);
            }
        }
        catch
        {
            // ignore locked files
        }

        foreach (var variant in variants)
        {
            var fileName = Path.Combine(folderPath, $"{prefix}{variant}.png");

            using var bmp = new SKBitmap(160, 160, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(bmp);
            canvas.Clear(SKColors.White);

            using var typeface = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold) ?? SKTypeface.Default;
            using var font = new SKFont(typeface, 18f);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };

            var textY = (bmp.Height - font.Metrics.Ascent - font.Metrics.Descent) / 2f;
            canvas.DrawText(variant, bmp.Width / 2f, textY, SKTextAlign.Center, font, paint);
            canvas.Flush();

            SaveBitmapPng(bmp, fileName);
        }
    }

    private static List<AtlasPart> CreateAtlasImages(
        string pngFolder,
        string relativeSourcePath,
        string atlasFileName,
        Cp77Project activeProject,
        int tileWidth,
        int tileHeight)
    {
        var pngFiles = Directory.GetFiles(pngFolder, "*.png");
        if (pngFiles.Length == 0)
        {
            throw new InvalidOperationException("The source folder does not contain any PNG files.");
        }

        var images = new List<ImageData>();
        try
        {
            foreach (var file in pngFiles.OrderByDescending(x => x))
            {
                try
                {
                    using var originalImage = SKBitmap.Decode(file)
                        ?? throw new InvalidDataException($"Could not decode PNG: {file}");

                    var originalWidth = originalImage.Width;
                    var originalHeight = originalImage.Height;
                    SKBitmap? scaledOwner = null;
                    var sourceToCopy = originalImage;

                    if (tileWidth > 0 || tileHeight > 0)
                    {
                        var (scaledWidth, scaledHeight) = CalculateScaledDimensions(
                            originalWidth,
                            originalHeight,
                            tileWidth,
                            tileHeight);

                        scaledOwner = originalImage.Resize(
                            new SKImageInfo(scaledWidth, scaledHeight, SKColorType.Rgba8888, SKAlphaType.Premul),
                            new SKSamplingOptions(SKCubicResampler.CatmullRom));
                        sourceToCopy = scaledOwner ?? originalImage;
                        originalWidth = scaledWidth;
                        originalHeight = scaledHeight;
                    }

                    try
                    {
                        var paddedWidth = originalWidth + (originalWidth % 2);
                        var paddedHeight = originalHeight + (originalHeight % 2);

                        var paddedImage = new SKBitmap(paddedWidth, paddedHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
                        using (var canvas = new SKCanvas(paddedImage))
                        {
                            canvas.Clear(SKColors.Transparent);
                            canvas.DrawBitmap(sourceToCopy, new SKRect(0, 0, originalWidth, originalHeight));
                        }

                        images.Add(new ImageData(
                            file,
                            paddedImage,
                            Path.GetFileNameWithoutExtension(file).ToArchiveFileName(),
                            originalWidth,
                            originalHeight));
                    }
                    finally
                    {
                        scaledOwner?.Dispose();
                    }
                }
                catch (Exception ex) when (ex is not WolvenKitException)
                {
                    throw new WolvenKitException(0, $"Error loading image {file}: {ex.Message}");
                }
            }

            if (images.Count == 0)
            {
                throw new WolvenKitException(0, $"Failed to load PNG data from a file in {pngFolder}");
            }

            const int maxWidth = 2048;
            var grid = CreateImageGrid(images, maxWidth);
            var (totalWidth, totalHeight) = CalculateAtlasDimensions(grid);

            totalWidth += totalWidth % 2;
            totalHeight += totalHeight % 2;

            var parts = new List<AtlasPart>();

            using var combinedImage = new SKBitmap(totalWidth, totalHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
            using (var canvas = new SKCanvas(combinedImage))
            {
                canvas.Clear(SKColors.Transparent);

                var currentY = 0;
                foreach (var row in grid)
                {
                    var maxHeightInRow = row.Max(img => img.Image.Height);
                    var currentX = 0;

                    foreach (var imageData in row)
                    {
                        var img = imageData.Image;
                        var width = img.Width;
                        var height = img.Height;

                        var topPixel = currentY + ((maxHeightInRow - height) / 2);
                        var leftPixel = currentX;

                        canvas.DrawBitmap(img, leftPixel, topPixel);

                        parts.Add(new AtlasPart(imageData.Name)
                        {
                            PixelRect = SKRectI.Create(
                                leftPixel,
                                topPixel,
                                imageData.OriginalWidth,
                                imageData.OriginalHeight),
                            UvRect = SKRect.Create(
                                (float)leftPixel / totalWidth,
                                (float)topPixel / totalHeight,
                                (float)imageData.OriginalWidth / totalWidth,
                                (float)imageData.OriginalHeight / totalHeight)
                        });

                        currentX += width;
                    }

                    currentY += maxHeightInRow;
                }
            }

            var absoluteRawPath = Path.Combine(activeProject.RawDirectory, relativeSourcePath.Replace('\\', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(absoluteRawPath);

            var outputImagePath = Path.Combine(absoluteRawPath, $"{atlasFileName}.png");
            SaveBitmapPng(combinedImage, outputImagePath);

            var outputImagePath1080 = Path.Combine(absoluteRawPath, $"{atlasFileName}_1080.png");
            var paddedHalfWidth = Math.Max(2, (totalWidth / 2) + ((totalWidth / 2) % 2));
            var paddedHalfHeight = Math.Max(2, (totalHeight / 2) + ((totalHeight / 2) % 2));

            using var resizedImage = combinedImage.Resize(
                new SKImageInfo(paddedHalfWidth, paddedHalfHeight, SKColorType.Rgba8888, SKAlphaType.Premul),
                new SKSamplingOptions(SKCubicResampler.CatmullRom));
            if (resizedImage is not null)
            {
                SaveBitmapPng(resizedImage, outputImagePath1080);
            }

            return parts;
        }
        finally
        {
            foreach (var imgData in images)
            {
                imgData.Image.Dispose();
            }
        }
    }

    private static void SaveBitmapPng(SKBitmap bitmap, string filePath)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Open(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        data.SaveTo(fs);
    }

    private static (int width, int height) CalculateScaledDimensions(
        int originalWidth,
        int originalHeight,
        int maxTileWidth,
        int maxTileHeight)
    {
        if (maxTileWidth > 0 && maxTileHeight > 0)
        {
            var widthRatio = (double)maxTileWidth / originalWidth;
            var heightRatio = (double)maxTileHeight / originalHeight;
            var scaleRatio = Math.Min(widthRatio, heightRatio);

            return (
                Math.Max(1, (int)Math.Round(originalWidth * scaleRatio)),
                Math.Max(1, (int)Math.Round(originalHeight * scaleRatio)));
        }

        if (maxTileWidth > 0)
        {
            var scale = (double)maxTileWidth / originalWidth;
            return (maxTileWidth, Math.Max(1, (int)Math.Round(originalHeight * scale)));
        }

        if (maxTileHeight > 0)
        {
            var scale = (double)maxTileHeight / originalHeight;
            return (Math.Max(1, (int)Math.Round(originalWidth * scale)), maxTileHeight);
        }

        return (originalWidth, originalHeight);
    }

    private static List<List<ImageData>> CreateImageGrid(List<ImageData> images, int maxWidth)
    {
        var grid = new List<List<ImageData>>();
        var currentRow = new List<ImageData>();
        var currentWidth = 0;

        foreach (var imageData in images.OrderByDescending(img => img.Image.Height))
        {
            var width = imageData.Image.Width;

            if (currentWidth + width <= maxWidth)
            {
                currentRow.Add(imageData);
                currentWidth += width;
            }
            else
            {
                if (currentRow.Count > 0)
                {
                    grid.Add(currentRow);
                }
                currentRow = [imageData];
                currentWidth = width;
            }
        }

        if (currentRow.Count > 0)
        {
            grid.Add(currentRow);
        }

        return grid;
    }

    private static (int width, int height) CalculateAtlasDimensions(List<List<ImageData>> grid)
    {
        var totalWidth = grid.Max(row => row.Sum(img => img.Image.Width));
        var totalHeight = grid.Sum(row => row.Max(img => img.Image.Height));

        return (totalWidth, totalHeight);
    }

    private static inkTextureAtlas CreateInkatlas(string relativePath, string atlasFileName, List<AtlasPart> parts)
    {
        var redDir = relativePath.Replace('/', '\\').TrimEnd('\\');
        var atlasXbm = string.IsNullOrEmpty(redDir) ? $"{atlasFileName}.xbm" : $@"{redDir}\{atlasFileName}.xbm";
        var atlasXbm1080 = string.IsNullOrEmpty(redDir) ? $"{atlasFileName}_1080.xbm" : $@"{redDir}\{atlasFileName}_1080.xbm";

        var atlasParts = new CArray<inkTextureAtlasMapper>();
        foreach (var part in parts)
        {
            atlasParts.Add(new inkTextureAtlasMapper
            {
                ClippingRectInPixels = new Rect
                {
                    Bottom = part.PixelRect.Bottom,
                    Left = part.PixelRect.Left,
                    Right = part.PixelRect.Right,
                    Top = part.PixelRect.Top
                },
                ClippingRectInUVCoords = new RectF
                {
                    Bottom = part.UvRect.Bottom,
                    Left = part.UvRect.Left,
                    Right = part.UvRect.Right,
                    Top = part.UvRect.Top
                },
                PartName = part.Name
            });
        }

        var inkatlas = new inkTextureAtlas
        {
            ActiveTexture = Enums.inkTextureType.StaticTexture,
            IsSingleTextureMode = true,
            TextureResolution = Enums.inkETextureResolution.UltraHD_3840_2160
        };

        inkatlas.Slots[0].Texture =
            new CResourceAsyncReference<CBitmapTexture>(atlasXbm, InternalEnums.EImportFlags.Soft);
        inkatlas.Slots[0].Parts = atlasParts;

        inkatlas.Slots[1].Texture =
            new CResourceAsyncReference<CBitmapTexture>(atlasXbm1080, InternalEnums.EImportFlags.Soft);
        inkatlas.Slots[1].Parts = atlasParts;

        return inkatlas;
    }

    private sealed class ImageData
    {
        public ImageData(string path, SKBitmap image, string name, int originalWidth, int originalHeight)
        {
            Path = path;
            Image = image;
            Name = name;
            OriginalWidth = originalWidth;
            OriginalHeight = originalHeight;
        }

        public string Path { get; set; }
        public SKBitmap Image { get; init; }
        public string Name { get; init; }
        public int OriginalWidth { get; init; }
        public int OriginalHeight { get; init; }
    }

    private sealed class AtlasPart
    {
        public AtlasPart(string name) => Name = name;

        public string Name { get; set; }
        public SKRectI PixelRect { get; init; }
        public SKRect UvRect { get; init; }
    }
}
