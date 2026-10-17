using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SocialPrepTool.Models;

public partial class EditRecord : ObservableObject
{
    [ObservableProperty]
    public partial string SourceFilePath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int ManualRotationDegrees { get; set; } = 0;

    [ObservableProperty]
    public partial double CropAnchorX { get; set; } = 0.5;

    [ObservableProperty]
    public partial double CropAnchorY { get; set; } = 0.5;

    [ObservableProperty]
    public partial string TargetRatio { get; set; } = "4:5";

    [ObservableProperty]
    public partial string BackgroundMode { get; set; } = "Blur";

    [ObservableProperty]
    public partial string BackgroundColor { get; set; } = "#1A1A2E";

    [ObservableProperty]
    public partial int BlurStrength { get; set; } = 40;

    [ObservableProperty]
    public partial int PaddingPercent { get; set; } = 0;

    [ObservableProperty]
    public partial bool DropShadow { get; set; } = false;

    [ObservableProperty]
    public partial bool SafeZoneOverlay { get; set; } = false;

    [ObservableProperty]
    public partial bool IsCarousel { get; set; } = false;

    [ObservableProperty]
    public partial int CarouselSlideCount { get; set; } = 3;

    // The crop anchor is only adjustable (by dragging) in carousel mode. The single-image layout
    // always centres, so a carousel pan doesn't shove the photo off-centre when carousel is turned off.
    public double EffectiveAnchorX => IsCarousel ? CropAnchorX : 0.5;
    public double EffectiveAnchorY => IsCarousel ? CropAnchorY : 0.5;

    partial void OnCarouselSlideCountChanged(int value)
    {
        // The slide-count NumberBox can push out-of-range values (e.g. when its text is cleared).
        int clamped = Math.Clamp(value, 2, 10);
        if (clamped != value)
        {
            CarouselSlideCount = clamped;
        }
    }

    public EditRecord Clone()
    {
        return new EditRecord
        {
            SourceFilePath = SourceFilePath,
            ManualRotationDegrees = ManualRotationDegrees,
            CropAnchorX = CropAnchorX,
            CropAnchorY = CropAnchorY,
            TargetRatio = TargetRatio,
            BackgroundMode = BackgroundMode,
            BackgroundColor = BackgroundColor,
            BlurStrength = BlurStrength,
            PaddingPercent = PaddingPercent,
            DropShadow = DropShadow,
            SafeZoneOverlay = SafeZoneOverlay,
            IsCarousel = IsCarousel,
            CarouselSlideCount = CarouselSlideCount
        };
    }
}

