using System;
using SkiaSharp;

namespace SocialPrepTool.Services;

public static class ImageLoader
{
    private static readonly SKSamplingOptions ResizeSampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    /// <summary>
    /// Decodes an image with its EXIF orientation applied. <paramref name="chooseScale"/> receives the upright
    /// full-resolution size and returns the scale actually needed (at most 1). JPEGs decode natively at n/8 sizes,
    /// so asking for less than full size is far faster and lighter than decoding everything and shrinking it.
    /// The decode is never smaller than requested, and may be larger unless <paramref name="resizeToExactScale"/> is set.
    /// </summary>
    public static SKImage? DecodeOriented(string path, Func<SKSizeI, float> chooseScale, bool resizeToExactScale = false)
    {
        using var codec = SKCodec.Create(path);
        if (codec == null) return null;

        var origin = codec.EncodedOrigin;
        var fullSize = codec.Info.Size;
        var uprightSize = SwapsAxes(origin) ? new SKSizeI(fullSize.Height, fullSize.Width) : fullSize;

        float scale = Math.Clamp(chooseScale(uprightSize), 0.001f, 1f);
        var decodeSize = GetSmallestDecodeSize(codec, fullSize, scale);

        var alphaType = codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
        var info = new SKImageInfo(decodeSize.Width, decodeSize.Height, SKImageInfo.PlatformColorType, alphaType);
        var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            bitmap.Dispose();
            return null;
        }

        if (resizeToExactScale)
        {
            int width = Math.Max(1, (int)Math.Round(fullSize.Width * scale));
            int height = Math.Max(1, (int)Math.Round(fullSize.Height * scale));
            if (width < bitmap.Width)
            {
                var resized = bitmap.Resize(info.WithSize(width, height), ResizeSampling);
                if (resized != null)
                {
                    bitmap.Dispose();
                    bitmap = resized;
                }
            }
        }

        if (origin != SKEncodedOrigin.TopLeft)
        {
            var upright = ApplyOrigin(bitmap, origin);
            bitmap.Dispose();
            bitmap = upright;
        }

        // Immutable bitmaps are shared by the image rather than copied, here and on every draw.
        bitmap.SetImmutable();
        var image = SKImage.FromBitmap(bitmap);
        bitmap.Dispose();
        return image;
    }

    // GetScaledDimensions rounds to the nearest size the codec supports, which can be smaller than asked for.
    // Step up through the eighths (JPEG's native scales) until one covers the request; formats that can't
    // scale just report full size.
    private static SKSizeI GetSmallestDecodeSize(SKCodec codec, SKSizeI fullSize, float scale)
    {
        int minWidth = (int)Math.Ceiling(fullSize.Width * scale);
        int minHeight = (int)Math.Ceiling(fullSize.Height * scale);
        for (int eighths = 1; eighths < 8; eighths++)
        {
            var candidate = codec.GetScaledDimensions(eighths / 8f);
            if (candidate.Width >= minWidth && candidate.Height >= minHeight)
            {
                return candidate;
            }
        }
        return fullSize;
    }

    private static bool SwapsAxes(SKEncodedOrigin origin) =>
        origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;

    private static SKBitmap ApplyOrigin(SKBitmap source, SKEncodedOrigin origin)
    {
        int w = source.Width;
        int h = source.Height;
        bool swap = SwapsAxes(origin);
        var upright = new SKBitmap(source.Info.WithSize(swap ? h : w, swap ? w : h));

        // Maps each stored pixel to its upright position for EXIF orientations 2-8.
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            _ => SKMatrix.Identity
        };

        using var canvas = new SKCanvas(upright);
        using var sourceImage = SKImage.FromBitmap(source);
        canvas.SetMatrix(matrix);
        canvas.DrawImage(sourceImage, 0, 0);
        return upright;
    }
}
