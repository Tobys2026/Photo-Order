using System;
using SkiaSharp;
using SocialPrepTool.Models;

namespace SocialPrepTool.Services;

/// <summary>
/// Draws a photo's composition: background plus foreground. The preview, the swipe preview and export all use
/// this, so what's on screen is what gets exported. Coordinates are layout units, where every slide is 1080 wide;
/// callers scale the canvas to their output resolution.
/// </summary>
public static class CompositionRenderer
{
    public const int SlideLayoutWidth = 1080;

    private const float ShadowOffset = 4;
    private const float ShadowSigma = 12;
    private static readonly SKColor ShadowColor = new(0, 0, 0, 153);

    private static readonly SKSamplingOptions BackgroundSampling = new(SKFilterMode.Linear);
    private static readonly SKSamplingOptions MipmapSampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    public static (int Width, int Height) GetSlideSize(string ratio) =>
        (SlideLayoutWidth, Math.Max(1, (int)Math.Round(SlideLayoutWidth / AspectRatio.ParseOrDefault(ratio).Value)));

    public static int GetCanvasWidth(EditRecord record) =>
        record.IsCarousel ? SlideLayoutWidth * record.CarouselSlideCount : SlideLayoutWidth;

    public static bool IsSolidBackground(EditRecord record) =>
        string.Equals(record.BackgroundMode, "solid", StringComparison.OrdinalIgnoreCase);

    public static SKColor GetBackgroundColor(EditRecord record) =>
        SKColor.TryParse(record.BackgroundColor, out var color) ? color : SKColors.Black;

    // Mitchell cubic stays sharp when shrinking by up to half; beyond that it aliases, so use mipmaps.
    public static SKSamplingOptions GetHighQualitySampling(float scale) =>
        scale >= 0.5f ? new SKSamplingOptions(SKCubicResampler.Mitchell) : MipmapSampling;

    // Rotation by 90/270 swaps the photo's on-canvas footprint.
    public static (int Width, int Height) GetRotatedSize(EditRecord record, int width, int height) =>
        record.ManualRotationDegrees is 90 or 270 ? (height, width) : (width, height);

    /// <summary>Foreground placement in layout units. <see cref="ForegroundLayout.Scale"/> is layout units per image pixel.</summary>
    public readonly record struct ForegroundLayout(float Scale, float Width, float Height, float OffsetX, float OffsetY);

    public static ForegroundLayout GetForegroundLayout(EditRecord record, int imageWidth, int imageHeight, int canvasWidth, int canvasHeight)
    {
        var (bmpW, bmpH) = GetRotatedSize(record, imageWidth, imageHeight);

        float paddingFactor = 1.0f - (Math.Clamp(record.PaddingPercent, 0, 30) / 100.0f);
        float fgScale = record.IsCarousel
            ? Math.Max((float)canvasWidth / bmpW, (float)canvasHeight / bmpH) * paddingFactor
            : Math.Min((float)SlideLayoutWidth / bmpW, (float)canvasHeight / bmpH) * paddingFactor;
        float fgW = bmpW * fgScale;
        float fgH = bmpH * fgScale;

        return new ForegroundLayout(
            fgScale,
            fgW,
            fgH,
            (canvasWidth - fgW) * (float)record.EffectiveAnchorX,
            (canvasHeight - fgH) * (float)record.EffectiveAnchorY);
    }

    /// <summary>
    /// Renders the blurred background for the whole canvas. It has no fine detail, so it's rendered at reduced
    /// resolution and stretched when drawn. Callers cache it: it depends only on the canvas size, blur, rotation
    /// and output resolution, not on padding, crop or shadow. Returns null for solid backgrounds.
    /// </summary>
    public static SKImage? CreateBlurredBackground(EditRecord record, SKImage image, int canvasWidth, int canvasHeight, float pixelsPerUnit)
    {
        if (IsSolidBackground(record)) return null;

        float sigma = record.BlurStrength * 0.35f;
        float sigmaPixels = sigma * pixelsPerUnit;
        // Downsample only as far as the blur hides it.
        float downsample = sigmaPixels >= 8 ? 4 : sigmaPixels >= 4 ? 2 : 1;
        float backgroundScale = pixelsPerUnit / downsample;
        int width = Math.Max(1, (int)Math.Ceiling(canvasWidth * backgroundScale));
        int height = Math.Max(1, (int)Math.Ceiling(canvasHeight * backgroundScale));

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
        if (surface == null) return null;

        var canvas = surface.Canvas;
        canvas.Scale((float)width / canvasWidth, (float)height / canvasHeight);

        var (bmpW, bmpH) = GetRotatedSize(record, image.Width, image.Height);
        float coverScale = Math.Max((float)canvasWidth / bmpW, (float)canvasHeight / bmpH);
        float centerX = canvasWidth / 2f;
        float centerY = canvasHeight / 2f;
        float unrotatedW = image.Width * coverScale;
        float unrotatedH = image.Height * coverScale;
        var bgRect = new SKRect(centerX - unrotatedW / 2, centerY - unrotatedH / 2, centerX + unrotatedW / 2, centerY + unrotatedH / 2);

        using var blurPaint = new SKPaint { IsAntialias = true };
        using var blurFilter = sigma > 0 ? SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp) : null;
        blurPaint.ImageFilter = blurFilter;
        if (sigma > 0)
        {
            bgRect.Inflate(sigma * 2, sigma * 2);
        }

        if (record.ManualRotationDegrees != 0)
        {
            canvas.RotateDegrees(record.ManualRotationDegrees, centerX, centerY);
        }
        canvas.DrawImage(image, bgRect, MipmapSampling, blurPaint);
        return surface.Snapshot();
    }

    /// <summary>
    /// Draws background and foreground over (0,0)-(canvasWidth,canvasHeight) in layout units.
    /// <paramref name="foreground"/> may be a downscaled copy of the photo: only its aspect ratio affects layout.
    /// </summary>
    public static void DrawComposition(SKCanvas canvas, EditRecord record, SKImage foreground, SKImage? background,
        int canvasWidth, int canvasHeight, SKSamplingOptions foregroundSampling)
    {
        var target = new SKRect(0, 0, canvasWidth, canvasHeight);

        if (IsSolidBackground(record))
        {
            using var bgPaint = new SKPaint { Color = GetBackgroundColor(record) };
            canvas.DrawRect(target, bgPaint);
        }
        else if (background != null)
        {
            canvas.DrawImage(background, target, BackgroundSampling);
        }

        var fg = GetForegroundLayout(record, foreground.Width, foreground.Height, canvasWidth, canvasHeight);
        float fgCenterX = fg.OffsetX + fg.Width / 2f;
        float fgCenterY = fg.OffsetY + fg.Height / 2f;
        float unrotatedFgW = foreground.Width * fg.Scale;
        float unrotatedFgH = foreground.Height * fg.Scale;
        var fgRect = new SKRect(fgCenterX - unrotatedFgW / 2, fgCenterY - unrotatedFgH / 2, fgCenterX + unrotatedFgW / 2, fgCenterY + unrotatedFgH / 2);

        canvas.Save();
        if (record.ManualRotationDegrees != 0)
        {
            canvas.RotateDegrees(record.ManualRotationDegrees, fgCenterX, fgCenterY);
        }

        if (record.DropShadow && foreground.AlphaType == SKAlphaType.Opaque)
        {
            // An opaque photo's shadow is a blurred rectangle, which Skia draws analytically. Far cheaper
            // than an image filter, which blurs every pixel of the photo on every draw.
            using var shadowBlur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, ShadowSigma);
            using var shadowPaint = new SKPaint { Color = ShadowColor, IsAntialias = true, MaskFilter = shadowBlur };
            var shadowRect = fgRect;
            shadowRect.Offset(ShadowOffset, ShadowOffset);
            canvas.DrawRect(shadowRect, shadowPaint);
            canvas.DrawImage(foreground, fgRect, foregroundSampling);
        }
        else if (record.DropShadow)
        {
            // Transparent images need a shadow that follows their shape.
            using var shadowFilter = SKImageFilter.CreateDropShadow(ShadowOffset, ShadowOffset, ShadowSigma, ShadowSigma, ShadowColor);
            using var shadowPaint = new SKPaint { ImageFilter = shadowFilter };
            canvas.DrawImage(foreground, fgRect, foregroundSampling, shadowPaint);
        }
        else
        {
            canvas.DrawImage(foreground, fgRect, foregroundSampling);
        }
        canvas.Restore();
    }

    /// <summary>Returns a copy of <paramref name="image"/> scaled to <paramref name="width"/> pixels wide, with mipmapped filtering.</summary>
    public static SKImage CreateScaledCopy(SKImage image, int width)
    {
        width = Math.Clamp(width, 1, image.Width);
        int height = Math.Max(1, (int)Math.Round((double)image.Height * width / image.Width));
        var info = new SKImageInfo(width, height, SKImageInfo.PlatformColorType, image.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        surface.Canvas.DrawImage(image, new SKRect(0, 0, width, height), MipmapSampling);
        return surface.Snapshot();
    }
}
