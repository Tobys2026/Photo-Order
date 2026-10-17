using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SocialPrepTool.Models;
using SocialPrepTool.Services;

namespace SocialPrepTool.ViewModels;

public partial class MainViewModel : ObservableObject
{
    public MainViewModel()
    {
        QueueItems = [];
        QueueItems.CollectionChanged += QueueItems_CollectionChanged;
    }

    private void QueueItems_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
        {
            foreach (QueueItem item in e.OldItems)
            {
                item.PropertyChanged -= QueueItem_PropertyChanged;
            }
        }
        if (e.NewItems != null)
        {
            foreach (QueueItem item in e.NewItems)
            {
                item.PropertyChanged += QueueItem_PropertyChanged;
            }
        }
        OnPropertyChanged(nameof(HasCheckedItems));
        OnPropertyChanged(nameof(CanExport));
    }

    private void QueueItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QueueItem.IsChecked))
        {
            OnPropertyChanged(nameof(HasCheckedItems));
            OnPropertyChanged(nameof(CanExport));
        }
    }

    public bool HasCheckedItems => QueueItems.Any(x => x.IsChecked);
    public bool CanExport => !IsExporting && (HasCheckedItems || SelectedQueueItem != null);
    public bool HasSelection => SelectedQueueItem != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    public partial bool IsExporting { get; set; }

    [ObservableProperty]
    public partial ObservableCollection<QueueItem> QueueItems { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial QueueItem? SelectedQueueItem { get; set; }

    [ObservableProperty]
    public partial PresetContainer PresetContainer { get; set; } = new();

    private readonly PresetLibrary _presetLibrary = new();

    [RelayCommand]
    private void AddFileToQueue(string filePath)
    {
        var item = new QueueItem(filePath);
        QueueItems.Add(item);
        SelectedQueueItem ??= item;
    }

    [RelayCommand]
    private void RemoveFileFromQueue(QueueItem item)
    {
        if (QueueItems.Remove(item))
        {
            if (SelectedQueueItem == item)
            {
                SelectedQueueItem = QueueItems.FirstOrDefault();
            }
        }
    }

    [RelayCommand]
    private async Task LoadPresetsAsync()
    {
        try
        {
            var container = await _presetLibrary.LoadPresetsAsync();
            container ??= new PresetContainer();
            container.Presets ??= [];
            PresetContainer = container;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to load presets in VM: {ex}");
            PresetContainer = new PresetContainer();
        }
    }

    [RelayCommand]
    private async Task SavePresetAsync(Preset preset)
    {
        PresetContainer ??= new PresetContainer();
        PresetContainer.Presets ??= [];

        if (!PresetContainer.Presets.Contains(preset))
        {
            PresetContainer.Presets.Add(preset);
        }

        try
        {
            await _presetLibrary.SavePresetsAsync(PresetContainer);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to save preset: {ex}");
        }
    }

    [RelayCommand]
    private async Task DeletePresetAsync(Preset preset)
    {
        if (PresetContainer?.Presets == null) return;

        if (PresetContainer.Presets.Remove(preset))
        {
            try
            {
                await _presetLibrary.SavePresetsAsync(PresetContainer);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to save presets after delete: {ex}");
            }
        }
    }

    [RelayCommand]
    private void ApplyPreset(Preset preset)
    {
        if (SelectedQueueItem != null)
        {
            ApplyPresetTo(SelectedQueueItem, preset);
        }
    }

    public static void ApplyPresetTo(QueueItem item, Preset preset)
    {
        item.Record.TargetRatio = preset.TargetRatio;
        item.Record.BackgroundMode = preset.BackgroundMode;
        item.Record.BackgroundColor = preset.BackgroundColor;
        item.Record.BlurStrength = preset.BlurStrength;
        item.Record.PaddingPercent = preset.PaddingPercent;
        item.Record.DropShadow = preset.DropShadow;
    }

    [RelayCommand]
    private void ApplyToAll()
    {
        if (SelectedQueueItem == null) return;
        var r = SelectedQueueItem.Record;
        foreach (var item in QueueItems)
        {
            if (item != SelectedQueueItem)
            {
                item.Record.TargetRatio = r.TargetRatio;
                item.Record.BackgroundMode = r.BackgroundMode;
                item.Record.BackgroundColor = r.BackgroundColor;
                item.Record.BlurStrength = r.BlurStrength;
                item.Record.PaddingPercent = r.PaddingPercent;
                item.Record.DropShadow = r.DropShadow;
                item.Record.SafeZoneOverlay = r.SafeZoneOverlay;
                item.Record.IsCarousel = r.IsCarousel;
                item.Record.CarouselSlideCount = r.CarouselSlideCount;
            }
        }
    }
}

