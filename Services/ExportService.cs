using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using SkiaSharp;
using SocialPrepTool.Models;

namespace SocialPrepTool.Services;

public class ExportService
{
    private const int MaxOutputLongEdge = 4096;
    private const int JpegQuality = 92;

    /// <summary>Photos exported at once. Each holds a decoded photo plus slide buffers, so this bounds memory.</summary>
    public static int MaxParallelJobs { get; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    private static int MaxParallelSlides { get; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    /// <summary>
    /// Renders and saves one photo. Runs on a worker thread, so <paramref name="record"/> must be a snapshot
    /// that the UI won't change mid-export.
    /// </summary>
    public void ExportJob(EditRecord record, string destFolder, string originalFileName)
    {
        var (slideLayoutWidth, slideLayoutHeight) = CompositionRenderer.GetSlideSize(record.TargetRatio);
        int layoutCanvasWidth = CompositionRenderer.GetCanvasWidth(record);
        int targetWidth = 0, targetHeight = 0;
        float pixelsPerUnit = 0;

        using var image = ImageLoader.DecodeOriented(record.SourceFilePath, uprightSize =>
        {
            // The slide's long edge matches the photo's, capped at 4096.
            int targetLongEdge = Math.Min(Math.Max(uprightSize.Width, uprightSize.Height), MaxOutputLongEdge);
            double ratio = AspectRatio.ParseOrDefault(record.TargetRatio).Value;
            (targetWidth, targetHeight) = ratio >= 1
                ? (targetLongEdge, Math.Max(1, (int)Math.Round(targetLongEdge / ratio)))
                : (Math.Max(1, (int)Math.Round(targetLongEdge * ratio)), targetLongEdge);
            pixelsPerUnit = (float)targetWidth / slideLayoutWidth;

            // Decode only as much resolution as the foreground is drawn at.
            var fg = CompositionRenderer.GetForegroundLayout(record, uprightSize.Width, uprightSize.Height, layoutCanvasWidth, slideLayoutHeight);
            return fg.Scale * pixelsPerUnit;
        }) ?? throw new InvalidDataException($"Couldn't read {Path.GetFileName(record.SourceFilePath)}. The format may not be supported.");

        using var background = CompositionRenderer.CreateBlurredBackground(record, image, layoutCanvasWidth, slideLayoutHeight, pixelsPerUnit);
        var fgLayout = CompositionRenderer.GetForegroundLayout(record, image.Width, image.Height, layoutCanvasWidth, slideLayoutHeight);
        var sampling = CompositionRenderer.GetHighQualitySampling(fgLayout.Scale * pixelsPerUnit);

        string baseName = Path.GetFileNameWithoutExtension(originalFileName) + "_" + record.TargetRatio.Replace(":", "x");
        int slideCount = record.IsCarousel ? record.CarouselSlideCount : 1;
        var savedFiles = new string[slideCount];
        var encoderOptions = new SKJpegEncoderOptions(JpegQuality, SKJpegEncoderDownsample.Downsample420, SKJpegEncoderAlphaOption.Ignore);
        var info = new SKImageInfo(targetWidth, targetHeight, SKImageInfo.PlatformColorType, SKAlphaType.Premul);

        // Each slide is rendered on its own, so peak memory is a few slides rather than the whole carousel
        // strip. Slides render in parallel (decoded images are safe to draw from several threads), bounded so
        // a big carousel doesn't swamp the jobs running alongside it.
        var slideOptions = new ParallelOptions { MaxDegreeOfParallelism = MaxParallelSlides };
        Parallel.For(0, slideCount, slideOptions, i =>
        {
            using var surface = SKSurface.Create(info) ?? throw new InvalidOperationException($"Couldn't allocate a {targetWidth}×{targetHeight} image.");
            var canvas = surface.Canvas;
            // JPEG has no transparency, so see-through background colours are flattened onto white.
            canvas.Clear(SKColors.White);
            canvas.Scale(pixelsPerUnit);
            canvas.Translate(-i * slideLayoutWidth, 0);
            CompositionRenderer.DrawComposition(canvas, record, image, background, layoutCanvasWidth, slideLayoutHeight, sampling);

            using var pixels = surface.PeekPixels();
            using var data = pixels.Encode(encoderOptions) ?? throw new InvalidOperationException("JPEG encoding failed.");
            string name = record.IsCarousel ? $"{baseName}_slide{i + 1}" : baseName;
            using var fs = CreateUniqueFileStream(destFolder, name, ".jpg", out string outPath);
            data.SaveTo(fs);
            savedFiles[i] = Path.GetFileName(outPath);
        });

        // Generate job log
        var log = new
        {
            exportedAt = DateTime.UtcNow,
            jobs = new[]
            {
                new
                {
                    source = originalFileName,
                    output = savedFiles,
                    ratio = record.TargetRatio,
                    backgroundMode = record.BackgroundMode,
                    isCarousel = record.IsCarousel,
                    slideCount = record.CarouselSlideCount,
                    outputResolution = $"{targetWidth}x{targetHeight} per slide",
                    warnings = new List<string>()
                }
            }
        };

        string primaryFileName = savedFiles.Length > 0 ? savedFiles[0] : baseName;
        string uniqueLogName = $"export_log_{Path.GetFileNameWithoutExtension(primaryFileName)}.json";
        string logPath = Path.Combine(destFolder, uniqueLogName);
        using var logFs = new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(logFs);
        writer.Write(JsonSerializer.Serialize(log, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static FileStream CreateUniqueFileStream(string folder, string fileNameWithoutExt, string ext, out string resolvedFilePath)
    {
        string targetPath = Path.Combine(folder, fileNameWithoutExt + ext);
        int counter = 1;
        while (true)
        {
            try
            {
                var fs = new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                resolvedFilePath = targetPath;
                return fs;
            }
            catch (IOException)
            {
                targetPath = Path.Combine(folder, $"{fileNameWithoutExt}_{counter}{ext}");
                counter++;
                if (counter > 1000)
                {
                    throw new IOException("Could not generate a unique filename for export after 1000 attempts.");
                }
            }
        }
    }
}
