using System;
using System.Collections.Generic;
using System.Globalization;

namespace SocialPrepTool.Models;

/// <summary>
/// An output aspect ratio, stored on records and presets as "W:H" text (e.g. "4:5", "1.91:1") so saved
/// presets stay readable and any ratio round-trips without a lookup table.
/// </summary>
public readonly record struct AspectRatio(double Width, double Height)
{
    // Keeps layouts sane: a 5:1 banner is about the widest anyone posts, 1:5 the tallest.
    public const double MinValue = 0.2;
    public const double MaxValue = 5.0;

    public static AspectRatio Default { get; } = new(4, 5);

    /// <summary>Width divided by height.</summary>
    public double Value => Width / Height;

    public static bool TryParse(string? text, out AspectRatio ratio)
    {
        ratio = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Split(':');
        if (parts.Length != 2
            || !double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double w)
            || !double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double h)
            || !(w > 0) || !(h > 0))
        {
            return false;
        }

        double value = w / h;
        if (value < MinValue || value > MaxValue) return false;

        ratio = new AspectRatio(w, h);
        return true;
    }

    public static AspectRatio ParseOrDefault(string? text) => TryParse(text, out var ratio) ? ratio : Default;

    /// <summary>Formats as "W:H", reducing whole-number ratios to lowest terms (1920:1080 → 16:9).</summary>
    public override string ToString()
    {
        double w = Width, h = Height;
        if (w == Math.Floor(w) && h == Math.Floor(h) && w <= int.MaxValue && h <= int.MaxValue)
        {
            long divisor = Gcd((long)w, (long)h);
            w /= divisor;
            h /= divisor;
        }
        return $"{w.ToString("0.###", CultureInfo.InvariantCulture)}:{h.ToString("0.###", CultureInfo.InvariantCulture)}";
    }

    private static long Gcd(long a, long b)
    {
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }
        return Math.Max(a, 1);
    }
}

/// <summary>A ratio offered in the ratio menu.</summary>
public sealed record RatioOption(string Ratio, string Name);

public static class RatioOptions
{
    // Ordered tall to wide within each group; the menu draws a separator between groups.
    public static IReadOnlyList<IReadOnlyList<RatioOption>> Groups { get; } =
    [
        [
            new("1:1", "Square"),
        ],
        [
            new("9:16", "Story / Reel / TikTok"),
            new("2:3", "Portrait · Pinterest"),
            new("3:4", "Portrait"),
            new("4:5", "Portrait · Instagram feed"),
        ],
        [
            new("5:4", "Landscape"),
            new("4:3", "Landscape · Classic"),
            new("3:2", "Landscape · 35mm photo"),
            new("16:9", "Widescreen · YouTube"),
            new("1.91:1", "Link preview · Facebook / LinkedIn"),
            new("2:1", "Wide · X / Twitter"),
            new("21:9", "Cinematic"),
            new("3:1", "Banner · X header"),
        ],
    ];

    /// <summary>The listed option with the same shape, matched by value so "7:3" finds "21:9".</summary>
    public static RatioOption? Find(AspectRatio ratio)
    {
        foreach (var group in Groups)
        {
            foreach (var option in group)
            {
                if (Math.Abs(AspectRatio.ParseOrDefault(option.Ratio).Value - ratio.Value) < 1e-6)
                {
                    return option;
                }
            }
        }
        return null;
    }
}
