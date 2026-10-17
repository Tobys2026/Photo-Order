using System;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using SocialPrepTool.Models;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace SocialPrepTool.ViewModels;

public enum QueueItemStatus
{
    Pending,
    Processing,
    Done,
    Error
}

public partial class QueueItem : ObservableObject
{
    // Thumbnails show at 56×56 DIPs; this covers up to 200% display scaling.
    private const uint ThumbnailRequestSize = 112;

    public QueueItem(string filePath)
    {
        Id = Guid.NewGuid().ToString();
        Record = new EditRecord { SourceFilePath = filePath };
        Status = QueueItemStatus.Pending;
        FileName = CapitalizeFileName(Path.GetFileName(filePath));
        LoadThumbnail(filePath);
    }

    public string Id { get; }

    [ObservableProperty]
    public partial EditRecord Record { get; set; } = null!;

    [ObservableProperty]
    public partial QueueItemStatus Status { get; set; }

    [ObservableProperty]
    public partial string FileName { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaceholderVisibility))]
    [NotifyPropertyChangedFor(nameof(ThumbnailVisibility))]
    public partial BitmapImage? Thumbnail { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = false;

    public Visibility PlaceholderVisibility => Thumbnail == null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ThumbnailVisibility => Thumbnail != null ? Visibility.Visible : Visibility.Collapsed;

    public string TruncatedFileName
    {
        get
        {
            if (string.IsNullOrEmpty(FileName)) return string.Empty;
            return FileName.Length <= 20 ? FileName : string.Concat(FileName.AsSpan(0, 17), "...");
        }
    }

    partial void OnFileNameChanged(string value)
    {
        OnPropertyChanged(nameof(TruncatedFileName));
    }

    // Created on the UI thread, so the awaits resume there and Thumbnail can be set directly.
    private async void LoadThumbnail(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return;

            var file = await StorageFile.GetFileFromPathAsync(filePath);
            var bitmap = new BitmapImage();

            // The shell thumbnail cache is fast, already EXIF-rotated, and keeps the aspect ratio.
            using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, ThumbnailRequestSize, ThumbnailOptions.ResizeThumbnail);
            if (thumbnail != null && thumbnail.Type == ThumbnailType.Image)
            {
                await bitmap.SetSourceAsync(thumbnail);
            }
            else
            {
                // No thumbnail handler for this format: decode it ourselves. Setting only the width keeps the aspect ratio.
                using var stream = await file.OpenReadAsync();
                bitmap.DecodePixelType = DecodePixelType.Logical;
                bitmap.DecodePixelWidth = 56;
                await bitmap.SetSourceAsync(stream);
            }

            Thumbnail = bitmap;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error loading thumbnail: {ex}");
        }
    }

    private static string CapitalizeFileName(string fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return fileName;
        string name = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        char[] chars = name.ToCharArray();
        bool newWord = true;
        for (int i = 0; i < chars.Length; i++)
        {
            if (char.IsLetter(chars[i]))
            {
                if (newWord)
                {
                    chars[i] = char.ToUpper(chars[i]);
                    newWord = false;
                }
            }
            else if (chars[i] is ' ' or '_' or '-')
            {
                newWord = true;
            }
        }
        return new string(chars) + ext;
    }
}
