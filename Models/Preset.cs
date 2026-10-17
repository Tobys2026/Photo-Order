using System;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SocialPrepTool.Models;

public partial class Preset : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    // Observable so a rename updates the preset list in place.
    [ObservableProperty]
    public partial string Name { get; set; } = "New Preset";

    public string TargetRatio { get; set; } = "4:5";
    public string BackgroundMode { get; set; } = "Blur";
    public string BackgroundColor { get; set; } = "#1A1A2E";
    public int BlurStrength { get; set; } = 40;
    public int PaddingPercent { get; set; } = 0;
    public bool DropShadow { get; set; } = false;
}

public class PresetContainer
{
    public ObservableCollection<Preset> Presets { get; set; } = [];
}

