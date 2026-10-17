using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using SkiaSharp.Views.Windows;
using SocialPrepTool.Models;
using SocialPrepTool.Services;
using SocialPrepTool.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;
using ImageControl = Microsoft.UI.Xaml.Controls.Image;
using Point = Windows.Foundation.Point;


namespace SocialPrepTool;

public sealed partial class MainPage : Page
{
    public MainViewModel ViewModel { get; } = new();

    private const int PreviewMaxDimension = 2048;
    private const float CheckerSize = 20;
    private const double SwipePreviewScale = 0.4;
    private static readonly SKSamplingOptions PreviewSampling = new(SKFilterMode.Linear);

    // The selected photo decoded at preview resolution, plus caches derived from it.
    private SKImage? _previewImage;
    private string? _previewImagePath;
    private SKImage? _displayImage;
    private SKImage? _backgroundCache;
    private BackgroundCacheKey _backgroundCacheKey;
    private SKShader? _checkerboardShader;
    private bool _repaintQueued;

    private EditRecord? _currentSubscribedRecord;
    private string? _loadingImagePath;
    // Carousel was switched on before the bitmap was decoded, so the slide count still needs fitting.
    private EditRecord? _slideAutoFitPendingFor;

    // Pointer tracking for Carousel dragging
    private bool _isDragging;
    private Point _lastPointerPosition;

    public MainPage()
    {
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        Loaded += MainPage_Loaded;
        Unloaded += MainPage_Unloaded;
    }

    private async void MainPage_Loaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadPresetsCommand.ExecuteAsync(null);
    }

    private void MainPage_Unloaded(object sender, RoutedEventArgs e)
    {
        Loaded -= MainPage_Loaded;
        Unloaded -= MainPage_Unloaded;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        if (_currentSubscribedRecord != null)
        {
            _currentSubscribedRecord.PropertyChanged -= Record_PropertyChanged;
            _currentSubscribedRecord = null;
        }
        SetPreviewImage(null, null);
        _checkerboardShader?.Dispose();
        _checkerboardShader = null;
    }

    private void QueuePanel_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
    }

    // Photos are used in place: EXIF orientation is applied at decode time, so there's no copy to make.
    private async void QueuePanel_Drop(object sender, DragEventArgs e)
    {
        try
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                foreach (var item in items.OfType<StorageFile>())
                {
                    string path = item.Path;
                    string ext = Path.GetExtension(path).ToLowerInvariant();
                    if (ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".heic")
                    {
                        ViewModel.AddFileToQueueCommand.Execute(path);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            App.LogError("Drop failed", ex);
        }
    }

    private async void ImportPhotos_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.Thumbnail,
                SuggestedStartLocation = PickerLocationId.PicturesLibrary
            };
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".webp");
            picker.FileTypeFilter.Add(".heic");

            var hwnd = WindowNative.GetWindowHandle(App.MainWindow);
            InitializeWithWindow.Initialize(picker, hwnd);

            var files = await picker.PickMultipleFilesAsync();
            foreach (var file in files)
            {
                ViewModel.AddFileToQueueCommand.Execute(file.Path);
            }
        }
        catch (Exception ex)
        {
            App.LogError("Import failed", ex);
        }
    }

    private void ApplyToAll_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ApplyToAllCommand.Execute(null);
    }

    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        var itemsToExport = ViewModel.QueueItems.Where(x => x.IsChecked).ToList();
        if (itemsToExport.Count == 0 && ViewModel.SelectedQueueItem != null)
        {
            itemsToExport.Add(ViewModel.SelectedQueueItem);
        }

        await ExportItemsAsync(itemsToExport);
    }

    private async Task ExportItemsAsync(List<QueueItem> itemsToExport)
    {
        if (itemsToExport.Count == 0 || ViewModel.IsExporting) return;

        // Set before the picker opens so a second click can't start a parallel export.
        ViewModel.IsExporting = true;
        try
        {
            var folderPicker = new FolderPicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary
            };
            folderPicker.FileTypeFilter.Add("*");

            var hwnd = WindowNative.GetWindowHandle(App.MainWindow);
            InitializeWithWindow.Initialize(folderPicker, hwnd);

            var folder = await folderPicker.PickSingleFolderAsync();
            if (folder == null) return;

            // Snapshot settings on the UI thread: jobs run on worker threads while the user keeps editing.
            var jobs = itemsToExport.Select(item => (Item: item, Record: item.Record.Clone(), item.FileName)).ToList();
            foreach (var job in jobs)
            {
                job.Item.Status = QueueItemStatus.Pending;
            }

            var exportService = new ExportService();
            var options = new ParallelOptions { MaxDegreeOfParallelism = ExportService.MaxParallelJobs };

            await Task.Run(() => Parallel.ForEach(jobs, options, job =>
            {
                DispatcherQueue.TryEnqueue(() => job.Item.Status = QueueItemStatus.Processing);
                try
                {
                    exportService.ExportJob(job.Record, folder.Path, job.FileName);
                    DispatcherQueue.TryEnqueue(() => job.Item.Status = QueueItemStatus.Done);
                }
                catch (Exception ex)
                {
                    App.LogError($"Export failed for {job.FileName}", ex);
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        job.Item.Status = QueueItemStatus.Error;
                        job.Item.ErrorMessage = ex.Message;
                    });
                }
            }));
        }
        catch (Exception ex)
        {
            App.LogError("Export failed", ex);
        }
        finally
        {
            ViewModel.IsExporting = false;
        }
    }

    private async void NewPreset_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedQueueItem == null) return;

        int nextIndex = (ViewModel.PresetContainer?.Presets?.Count ?? 0) + 1;

        try
        {
            var preset = new Preset
            {
                Name = "Preset " + nextIndex,
                TargetRatio = ViewModel.SelectedQueueItem.Record.TargetRatio,
                BackgroundMode = ViewModel.SelectedQueueItem.Record.BackgroundMode,
                BackgroundColor = ViewModel.SelectedQueueItem.Record.BackgroundColor,
                BlurStrength = ViewModel.SelectedQueueItem.Record.BlurStrength,
                PaddingPercent = ViewModel.SelectedQueueItem.Record.PaddingPercent,
                DropShadow = ViewModel.SelectedQueueItem.Record.DropShadow
            };
            await ViewModel.SavePresetCommand.ExecuteAsync(preset);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error adding new preset: {ex}");
        }
    }

    private void PresetList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Preset preset && ViewModel.HasSelection)
        {
            ViewModel.ApplyPresetCommand.Execute(preset);
        }
    }

    // Shared row menus: the flyout's Target is the row (or its "..." button), whose DataContext is the item.
    private QueueItem? _menuQueueItem;
    private Preset? _menuPreset;

    private void QueueItemMenu_Opening(object? sender, object e)
    {
        if (sender is not MenuFlyout menu) return;
        _menuQueueItem = (menu.Target as FrameworkElement)?.DataContext as QueueItem;
        // "Export" is unavailable while an export is already running.
        menu.Items[0].IsEnabled = !ViewModel.IsExporting;

        var presetsMenu = menu.Items.OfType<MenuFlyoutSubItem>().First();
        presetsMenu.Items.Clear();
        var presets = ViewModel.PresetContainer?.Presets;
        if (presets == null || presets.Count == 0)
        {
            presetsMenu.Items.Add(new MenuFlyoutItem { Text = "No presets saved", IsEnabled = false });
            return;
        }
        foreach (var preset in presets)
        {
            var item = new MenuFlyoutItem { Text = preset.Name, Tag = preset };
            item.Click += QueueMenuApplyPreset_Click;
            presetsMenu.Items.Add(item);
        }
    }

    private async void QueueMenuExport_Click(object sender, RoutedEventArgs e)
    {
        if (_menuQueueItem != null)
        {
            await ExportItemsAsync([_menuQueueItem]);
        }
    }

    private void QueueMenuApplyPreset_Click(object sender, RoutedEventArgs e)
    {
        if (_menuQueueItem != null && sender is MenuFlyoutItem { Tag: Preset preset })
        {
            MainViewModel.ApplyPresetTo(_menuQueueItem, preset);
        }
    }

    private void QueueMenuRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_menuQueueItem != null)
        {
            ViewModel.RemoveFileFromQueueCommand.Execute(_menuQueueItem);
        }
    }

    private void PresetMenu_Opening(object? sender, object e)
    {
        if (sender is not MenuFlyout menu) return;
        _menuPreset = (menu.Target as FrameworkElement)?.DataContext as Preset;
        // "Apply to selected photo" needs a selected photo.
        menu.Items[0].IsEnabled = ViewModel.HasSelection;
    }

    private void PresetMenuApply_Click(object sender, RoutedEventArgs e)
    {
        if (_menuPreset != null)
        {
            ViewModel.ApplyPresetCommand.Execute(_menuPreset);
        }
    }

    private async void PresetMenuRename_Click(object sender, RoutedEventArgs e)
    {
        var preset = _menuPreset;
        if (preset == null) return;

        var nameBox = new TextBox { Text = preset.Name, AcceptsReturn = false };
        nameBox.Loaded += (_, _) => { nameBox.Focus(FocusState.Programmatic); nameBox.SelectAll(); };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Rename preset",
            Content = nameBox,
            PrimaryButtonText = "Rename",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            preset.Name = nameBox.Text.Trim();
            await ViewModel.SavePresetCommand.ExecuteAsync(preset);
        }
    }

    private async void PresetMenuDelete_Click(object sender, RoutedEventArgs e)
    {
        var preset = _menuPreset;
        if (preset == null) return;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Delete preset?",
            Content = $"“{preset.Name}” will be removed. This can't be undone.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.DeletePresetCommand.ExecuteAsync(preset);
        }
    }

    private void RatioMenu_Opening(object? sender, object e)
    {
        if (sender is not MenuFlyout menu) return;
        var record = ViewModel.SelectedQueueItem?.Record;
        AspectRatio? current = record == null ? null : AspectRatio.ParseOrDefault(record.TargetRatio);
        // Matched by value, so equivalent spellings ("7:3", or a preset saved as "32:18") tick the listed item.
        var listed = current is { } c ? RatioOptions.Find(c) : null;

        menu.Items.Clear();
        foreach (var group in RatioOptions.Groups)
        {
            if (menu.Items.Count > 0)
            {
                menu.Items.Add(new MenuFlyoutSeparator());
            }
            foreach (var option in group)
            {
                menu.Items.Add(CreateRatioMenuItem($"{option.Ratio}  {option.Name}", option.Ratio, option == listed));
            }
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        if (current is { } custom && listed == null)
        {
            menu.Items.Add(CreateRatioMenuItem($"{custom}  Custom", custom.ToString(), isChecked: true));
        }
        var customItem = new MenuFlyoutItem { Text = "Custom ratio…" };
        customItem.Click += CustomRatio_Click;
        menu.Items.Add(customItem);
    }

    private RadioMenuFlyoutItem CreateRatioMenuItem(string text, string ratio, bool isChecked)
    {
        var item = new RadioMenuFlyoutItem { Text = text, Tag = ratio, GroupName = "Ratio", IsChecked = isChecked };
        item.Click += RatioMenuItem_Click;
        return item;
    }

    private void RatioMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedQueueItem != null && sender is RadioMenuFlyoutItem { Tag: string ratio })
        {
            ViewModel.SelectedQueueItem.Record.TargetRatio = ratio;
        }
    }

    private async void CustomRatio_Click(object sender, RoutedEventArgs e)
    {
        var record = ViewModel.SelectedQueueItem?.Record;
        if (record == null) return;

        var current = AspectRatio.ParseOrDefault(record.TargetRatio);
        NumberBox CreateSideBox(string header, double value) => new()
        {
            Header = header,
            Value = value,
            Minimum = 0.01,
            SmallChange = 1,
            Width = 120,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact
        };
        var widthBox = CreateSideBox("Width", current.Width);
        var heightBox = CreateSideBox("Height", current.Height);
        var hint = new TextBlock
        {
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            TextWrapping = TextWrapping.Wrap
        };

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Custom ratio",
            PrimaryButtonText = "Apply",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Children =
                        {
                            widthBox,
                            new TextBlock { Text = ":", VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6) },
                            heightBox
                        }
                    },
                    hint
                }
            }
        };

        AspectRatio? ReadRatio()
        {
            // A cleared NumberBox reports NaN, which fails these comparisons.
            if (!(widthBox.Value > 0) || !(heightBox.Value > 0)) return null;
            var ratio = new AspectRatio(widthBox.Value, heightBox.Value);
            return ratio.Value is >= AspectRatio.MinValue and <= AspectRatio.MaxValue ? ratio : null;
        }

        void Validate()
        {
            bool valid = ReadRatio() != null;
            dialog.IsPrimaryButtonEnabled = valid;
            hint.Text = valid
                ? "Any ratio from 1:5 to 5:1. Decimals work too, like 1.91 : 1."
                : "Enter a ratio between 1:5 (tall) and 5:1 (wide).";
            hint.Foreground = ThemeBrush(valid ? "TextFillColorSecondaryBrush" : "SystemFillColorCriticalBrush");
        }

        widthBox.ValueChanged += (_, _) => Validate();
        heightBox.ValueChanged += (_, _) => Validate();
        Validate();

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && ReadRatio() is { } chosen)
        {
            // Prefer the familiar name when the custom ratio matches a listed one (21:9 rather than 7:3).
            record.TargetRatio = RatioOptions.Find(chosen)?.Ratio ?? chosen.ToString();
        }
    }

    private void BackgroundMenu_Opening(object? sender, object e)
    {
        if (sender is not MenuFlyout menu) return;
        string? current = ViewModel.SelectedQueueItem?.Record.BackgroundMode;
        foreach (var item in menu.Items.OfType<RadioMenuFlyoutItem>())
        {
            item.IsChecked = string.Equals((string)item.Tag, current, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void BackgroundMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedQueueItem != null && sender is RadioMenuFlyoutItem { Tag: string mode })
        {
            ViewModel.SelectedQueueItem.Record.BackgroundMode = mode;
        }
    }

    private async void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedQueueItem))
        {
            _isDragging = false;
            if (_currentSubscribedRecord != null)
            {
                _currentSubscribedRecord.PropertyChanged -= Record_PropertyChanged;
            }

            var item = ViewModel.SelectedQueueItem;
            if (item?.Record != null)
            {
                _currentSubscribedRecord = item.Record;
                _currentSubscribedRecord.PropertyChanged += Record_PropertyChanged;
                await LoadPreviewImageAsync(item.Record.SourceFilePath);
            }
            else
            {
                _currentSubscribedRecord = null;
                SetPreviewImage(null, null);
            }

            RequestRepaint();
        }
    }

    // Swaps the decoded preview photo and drops everything derived from the old one.
    private void SetPreviewImage(SKImage? image, string? path)
    {
        if (!ReferenceEquals(image, _previewImage))
        {
            _previewImage?.Dispose();
        }
        _previewImage = image;
        _previewImagePath = path;

        _displayImage?.Dispose();
        _displayImage = null;
        _backgroundCache?.Dispose();
        _backgroundCache = null;
        _backgroundCacheKey = default;
    }

    private async Task LoadPreviewImageAsync(string filePath)
    {
        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
        {
            SetPreviewImage(null, null);
            RequestRepaint();
            return;
        }

        if (_previewImagePath == filePath || _loadingImagePath == filePath)
            return;

        _loadingImagePath = filePath;

        try
        {
            var image = await Task.Run(() => ImageLoader.DecodeOriented(
                filePath,
                size => Math.Min(1f, (float)PreviewMaxDimension / Math.Max(size.Width, size.Height)),
                resizeToExactScale: true));

            if (ViewModel.SelectedQueueItem?.Record?.SourceFilePath == filePath)
            {
                SetPreviewImage(image, filePath);

                var record = ViewModel.SelectedQueueItem.Record;
                if (_slideAutoFitPendingFor == record)
                {
                    _slideAutoFitPendingFor = null;
                    if (record.IsCarousel)
                    {
                        AdjustOptimalSlideCount(record);
                    }
                }
            }
            else
            {
                image?.Dispose();
            }
        }
        catch (Exception ex)
        {
            App.LogError($"Couldn't decode preview for {filePath}", ex);
            if (ViewModel.SelectedQueueItem?.Record?.SourceFilePath == filePath)
            {
                SetPreviewImage(null, filePath);
            }
        }
        finally
        {
            if (_loadingImagePath == filePath)
            {
                _loadingImagePath = null;
            }
            RequestRepaint();
        }
    }

    private void AdjustOptimalSlideCount(EditRecord record)
    {
        if (_previewImage != null && _previewImage.Width > 0 && _previewImage.Height > 0)
        {
            var (bmpW, bmpH) = CompositionRenderer.GetRotatedSize(record, _previewImage.Width, _previewImage.Height);

            double slideRatio = AspectRatio.ParseOrDefault(record.TargetRatio).Value;
            double imageRatio = (double)bmpW / bmpH;
            int optimal = Math.Clamp((int)Math.Round(imageRatio / slideRatio), 2, 10);
            record.CarouselSlideCount = optimal;
        }
    }

    private void AutoSlideCount_Click(object sender, RoutedEventArgs e)
    {
        var item = ViewModel.SelectedQueueItem;
        if (item?.Record != null)
        {
            AdjustOptimalSlideCount(item.Record);
            RequestRepaint();
        }
    }

    private void Record_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditRecord.IsCarousel) && _currentSubscribedRecord?.IsCarousel == true)
        {
            if (_previewImage != null && _previewImagePath == _currentSubscribedRecord.SourceFilePath)
            {
                AdjustOptimalSlideCount(_currentSubscribedRecord);
            }
            else
            {
                _slideAutoFitPendingFor = _currentSubscribedRecord;
            }
        }
        RequestRepaint();
    }

    // SKXamlCanvas.Invalidate() queues a full repaint per call with no coalescing, and one drag step or
    // slider tick can raise several property changes. Collapse each burst into a single paint.
    private void RequestRepaint()
    {
        if (_repaintQueued) return;
        _repaintQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _repaintQueued = false;
            PreviewCanvas.Invalidate();
        });
    }

    private void PreviewCanvas_PaintSurface(object sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        var record = ViewModel.SelectedQueueItem?.Record;
        if (string.IsNullOrEmpty(record?.SourceFilePath))
        {
            return;
        }

        if (_previewImage == null || _previewImagePath != record.SourceFilePath)
        {
            _ = LoadPreviewImageAsync(record.SourceFilePath);
            return;
        }

        var (targetWidth, targetHeight) = CompositionRenderer.GetSlideSize(record.TargetRatio);
        int fullCanvasWidth = CompositionRenderer.GetCanvasWidth(record);

        float scale = Math.Min((float)e.Info.Width / fullCanvasWidth, (float)e.Info.Height / targetHeight);
        if (scale <= 0) return;

        UpdateCanvasInfo($"{fullCanvasWidth} × {targetHeight}", $"{(int)(scale * 100)}%");

        float drawWidth = fullCanvasWidth * scale;
        float drawHeight = targetHeight * scale;
        float dx = (e.Info.Width - drawWidth) / 2;
        float dy = (e.Info.Height - drawHeight) / 2;

        canvas.Save();
        canvas.Translate(dx, dy);
        canvas.Scale(scale);

        var targetRect = new SKRect(0, 0, fullCanvasWidth, targetHeight);
        canvas.ClipRect(targetRect);

        if (HasTransparentBackground(record))
        {
            DrawCheckerboard(canvas, targetRect);
        }

        var background = GetCachedBackground(record, fullCanvasWidth, targetHeight, scale);
        var foreground = GetDisplayImage(record, fullCanvasWidth, targetHeight, scale);
        CompositionRenderer.DrawComposition(canvas, record, foreground, background, fullCanvasWidth, targetHeight, PreviewSampling);

        if (record.IsCarousel)
        {
            using var cutLinePaint = new SKPaint
            {
                Color = SKColors.White,
                StrokeWidth = 2 / scale,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                PathEffect = SKPathEffect.CreateDash([10 / scale, 10 / scale], 0)
            };

            for (int i = 1; i < record.CarouselSlideCount; i++)
            {
                float cutX = i * targetWidth;
                canvas.DrawLine(cutX, 0, cutX, targetHeight, cutLinePaint);
            }

            if (record.SafeZoneOverlay)
            {
                using var safeZonePaint = new SKPaint
                {
                    Color = new SKColor(255, 0, 0, 100),
                    StrokeWidth = 4 / scale,
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke
                };

                for (int i = 0; i < record.CarouselSlideCount; i++)
                {
                    float startX = i * targetWidth;
                    float marginX = targetWidth * 0.05f;
                    float marginY = targetHeight * 0.1f;
                    var safeRect = new SKRect(startX + marginX, marginY, startX + targetWidth - marginX, targetHeight - marginY);
                    canvas.DrawRect(safeRect, safeZonePaint);
                }
            }
        }
        else if (record.SafeZoneOverlay)
        {
            using var safeZonePaint = new SKPaint
            {
                Color = new SKColor(255, 0, 0, 100),
                StrokeWidth = 4 / scale,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke
            };
            float marginX = fullCanvasWidth * 0.05f;
            float marginY = targetHeight * 0.1f;
            var safeRect = new SKRect(marginX, marginY, fullCanvasWidth - marginX, targetHeight - marginY);
            canvas.DrawRect(safeRect, safeZonePaint);
        }

        canvas.Restore();
    }

    private void UpdateCanvasInfo(string resolution, string zoom)
    {
        // Painting runs on the UI thread. Skip no-op sets so a repaint doesn't trigger a layout pass.
        if (ImageInfoText.Text != resolution) ImageInfoText.Text = resolution;
        if (ZoomInfoText.Text != zoom) ZoomInfoText.Text = zoom;
    }

    // The checkerboard only shows through a see-through background colour or a transparent photo.
    private bool HasTransparentBackground(EditRecord record) =>
        CompositionRenderer.IsSolidBackground(record)
            ? CompositionRenderer.GetBackgroundColor(record).Alpha < 255
            : _previewImage?.AlphaType != SKAlphaType.Opaque;

    private void DrawCheckerboard(SKCanvas canvas, SKRect rect)
    {
        // A 2×2 tile repeated by a shader, scaled so each square is CheckerSize layout units.
        if (_checkerboardShader == null)
        {
            var gray = new SKColor(230, 230, 230);
            using var tile = new SKBitmap(2, 2);
            tile.SetPixel(0, 0, gray);
            tile.SetPixel(1, 0, SKColors.White);
            tile.SetPixel(0, 1, SKColors.White);
            tile.SetPixel(1, 1, gray);
            tile.SetImmutable();
            using var tileImage = SKImage.FromBitmap(tile);
            _checkerboardShader = tileImage.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat,
                new SKSamplingOptions(SKFilterMode.Nearest), SKMatrix.CreateScale(CheckerSize, CheckerSize));
        }

        using var paint = new SKPaint { Shader = _checkerboardShader };
        canvas.DrawRect(rect, paint);
    }

    private readonly record struct BackgroundCacheKey(SKImage? Image, int CanvasWidth, int CanvasHeight, int Blur, int Rotation, float PixelsPerUnit);

    // The blurred background only depends on these inputs, so dragging, padding and shadow changes reuse it.
    private SKImage? GetCachedBackground(EditRecord record, int canvasWidth, int canvasHeight, float pixelsPerUnit)
    {
        if (_previewImage == null || CompositionRenderer.IsSolidBackground(record)) return null;

        var key = new BackgroundCacheKey(_previewImage, canvasWidth, canvasHeight, record.BlurStrength, record.ManualRotationDegrees, pixelsPerUnit);
        if (_backgroundCache == null || key != _backgroundCacheKey)
        {
            _backgroundCache?.Dispose();
            _backgroundCache = CompositionRenderer.CreateBlurredBackground(record, _previewImage, canvasWidth, canvasHeight, pixelsPerUnit);
            _backgroundCacheKey = key;
        }
        return _backgroundCache;
    }

    // Shrinking the 2048px preview photo to a few hundred pixels needs mipmaps to avoid aliasing, but Skia
    // rebuilds mipmaps for a raster image on every draw (~5 ms). Instead keep a copy near on-screen size and
    // draw it with plain bilinear filtering, which stays clean for downscales up to 2×.
    private SKImage GetDisplayImage(EditRecord record, int canvasWidth, int canvasHeight, float pixelsPerUnit)
    {
        var image = _previewImage!;
        var layout = CompositionRenderer.GetForegroundLayout(record, image.Width, image.Height, canvasWidth, canvasHeight);
        float drawnWidth = image.Width * layout.Scale * pixelsPerUnit;
        if (drawnWidth >= image.Width / 2f)
        {
            return image;
        }

        if (_displayImage == null || _displayImage.Width < drawnWidth || _displayImage.Width > drawnWidth * 2)
        {
            _displayImage?.Dispose();
            // Headroom so small size changes (e.g. dragging the Border slider) don't rebuild it every tick.
            _displayImage = CompositionRenderer.CreateScaledCopy(image, (int)Math.Ceiling(drawnWidth * 1.5f));
        }
        return _displayImage;
    }

    private void PreviewCanvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var item = ViewModel.SelectedQueueItem;
        if (item?.Record == null || !item.Record.IsCarousel) return;

        PreviewCanvas.CapturePointer(e.Pointer);
        _isDragging = true;
        _lastPointerPosition = e.GetCurrentPoint(PreviewCanvas).Position;
    }

    private void PreviewCanvas_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging) return;

        var item = ViewModel.SelectedQueueItem;
        if (item?.Record == null || !item.Record.IsCarousel || _previewImage == null) return;

        var currentPosition = e.GetCurrentPoint(PreviewCanvas).Position;
        double dx = currentPosition.X - _lastPointerPosition.X;
        double dy = currentPosition.Y - _lastPointerPosition.Y;

        _lastPointerPosition = currentPosition;

        var record = item.Record;

        var (_, targetHeight) = CompositionRenderer.GetSlideSize(record.TargetRatio);
        int fullCanvasWidth = CompositionRenderer.GetCanvasWidth(record);

        float scale = Math.Min((float)PreviewCanvas.ActualWidth / fullCanvasWidth, (float)PreviewCanvas.ActualHeight / targetHeight);
        if (scale <= 0) return;

        var fg = CompositionRenderer.GetForegroundLayout(record, _previewImage.Width, _previewImage.Height, fullCanvasWidth, targetHeight);

        // offset = (canvas - fg) * anchor, so the anchor change that moves the photo by the pointer delta is
        // delta / (canvas - fg). Keep the sign: when Border shrinks the photo below the canvas the direction flips.
        double panRangeX = fullCanvasWidth - fg.Width;
        double panRangeY = targetHeight - fg.Height;

        if (Math.Abs(panRangeX) > 0.5)
        {
            record.CropAnchorX = Math.Clamp(record.CropAnchorX + (dx / scale) / panRangeX, 0, 1);
        }

        if (Math.Abs(panRangeY) > 0.5)
        {
            record.CropAnchorY = Math.Clamp(record.CropAnchorY + (dy / scale) / panRangeY, 0, 1);
        }
    }

    private void PreviewCanvas_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_isDragging)
        {
            _isDragging = false;
            PreviewCanvas.ReleasePointerCapture(e.Pointer);
        }
    }

    private void PreviewCanvas_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        // Capture can be lost without a release (alt-tab, a dialog opening); otherwise plain hovering would keep panning.
        _isDragging = false;
    }

    private void SimulateSwipe_Click(object sender, RoutedEventArgs e)
    {
        var record = ViewModel.SelectedQueueItem?.Record;
        if (record == null || !record.IsCarousel || _previewImage == null) return;

        var (targetWidth, targetHeight) = CompositionRenderer.GetSlideSize(record.TargetRatio);
        int fullCanvasWidth = CompositionRenderer.GetCanvasWidth(record);

        // Render each slide straight at its on-screen size: no full-size strip and no JPEG round trip.
        double displayWidth = targetWidth * SwipePreviewScale;
        double displayHeight = targetHeight * SwipePreviewScale;
        float pixelsPerUnit = (float)(SwipePreviewScale * (XamlRoot?.RasterizationScale ?? 1.0));
        int pixelWidth = (int)Math.Ceiling(targetWidth * pixelsPerUnit);
        int pixelHeight = (int)Math.Ceiling(targetHeight * pixelsPerUnit);

        var layout = CompositionRenderer.GetForegroundLayout(record, _previewImage.Width, _previewImage.Height, fullCanvasWidth, targetHeight);
        float drawnWidth = _previewImage.Width * layout.Scale * pixelsPerUnit;
        using var scaledForeground = drawnWidth < _previewImage.Width / 2f
            ? CompositionRenderer.CreateScaledCopy(_previewImage, (int)Math.Ceiling(drawnWidth))
            : null;
        using var background = CompositionRenderer.CreateBlurredBackground(record, _previewImage, fullCanvasWidth, targetHeight, pixelsPerUnit);
        using var surface = SKSurface.Create(new SKImageInfo(pixelWidth, pixelHeight, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
        if (surface == null) return;

        SwipeImagesPanel.Children.Clear();

        var canvas = surface.Canvas;
        for (int i = 0; i < record.CarouselSlideCount; i++)
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Save();
            canvas.Scale(pixelsPerUnit);
            canvas.Translate(-i * targetWidth, 0);
            CompositionRenderer.DrawComposition(canvas, record, scaledForeground ?? _previewImage, background, fullCanvasWidth, targetHeight, PreviewSampling);
            canvas.Restore();

            using var slide = surface.Snapshot();
            SwipeImagesPanel.Children.Add(new ImageControl
            {
                Source = slide.ToWriteableBitmap(),
                Width = displayWidth,
                Height = displayHeight,
                Margin = new Thickness(0, 0, 4, 0)
            });
        }

        SwipeSimulatorOverlay.Visibility = Visibility.Visible;
    }

    private void CloseSwipeSimulator_Click(object sender, RoutedEventArgs e)
    {
        SwipeSimulatorOverlay.Visibility = Visibility.Collapsed;
        SwipeImagesPanel.Children.Clear();
    }

    private void PredefinedColor_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedQueueItem == null) return;
        if (sender is Button btn && btn.Tag is string hex)
        {
            ViewModel.SelectedQueueItem.Record.BackgroundColor = hex;
        }
    }

    public Visibility IsBlurMode(string mode) => (string.IsNullOrEmpty(mode) || string.Equals(mode, "blur", StringComparison.OrdinalIgnoreCase)) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility IsSolidMode(string mode) => (!string.IsNullOrEmpty(mode) && string.Equals(mode, "solid", StringComparison.OrdinalIgnoreCase)) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility IsEmpty(int count) => count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility IsCarouselMode(bool isCarousel) => isCarousel ? Visibility.Visible : Visibility.Collapsed;
    public Visibility VisibleWhenTrue(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public Visibility VisibleWhenFalse(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    // TextBlocks have no disabled state, so toolbar labels dim with their controls via this.
    public double EnabledOpacity(bool enabled) => enabled ? 1.0 : 0.4;

    public string RatioLabel(string ratio) => $"Ratio {ratio}";
    public string BackgroundLabel(string mode) =>
        string.Equals(mode, "solid", StringComparison.OrdinalIgnoreCase) ? "Background: Color" : "Background: Blur";

    private static bool AreColorsEquivalent(string? c1, string? c2)
    {
        if (string.IsNullOrWhiteSpace(c1) || string.IsNullOrWhiteSpace(c2)) return false;
        c1 = c1.Trim().TrimStart('#');
        c2 = c2.Trim().TrimStart('#');
        if (c1.Length == 8) c1 = c1[2..];
        if (c2.Length == 8) c2 = c2[2..];
        return string.Equals(c1, c2, StringComparison.OrdinalIgnoreCase);
    }

    public Brush GetColorSwatchStroke(string swatchColor, string currentColor) =>
        ThemeBrush(AreColorsEquivalent(swatchColor, currentColor) ? "AccentFillColorDefaultBrush" : "ControlStrongStrokeColorDefaultBrush");

    public Thickness GetColorSwatchThickness(string swatchColor, string currentColor) =>
        new(AreColorsEquivalent(swatchColor, currentColor) ? 2.5 : 1.0);

    private static Brush ThemeBrush(string key) =>
        Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : new SolidColorBrush(Microsoft.UI.Colors.Gray);

    private void DeleteAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (ViewModel.SelectedQueueItem != null)
        {
            ViewModel.RemoveFileFromQueueCommand.Execute(ViewModel.SelectedQueueItem);
            args.Handled = true;
        }
    }
}

public class StringHexToColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is string hex)
        {
            hex = hex.Replace("#", "");
            if (hex.Length == 6)
            {
                if (byte.TryParse(hex[..2], NumberStyles.HexNumber, null, out byte r) &&
                    byte.TryParse(hex.Substring(2, 2), NumberStyles.HexNumber, null, out byte g) &&
                    byte.TryParse(hex.Substring(4, 2), NumberStyles.HexNumber, null, out byte b))
                {
                    return Windows.UI.Color.FromArgb(255, r, g, b);
                }
            }
            else if (hex.Length == 8)
            {
                if (byte.TryParse(hex[..2], NumberStyles.HexNumber, null, out byte a) &&
                    byte.TryParse(hex.Substring(2, 2), NumberStyles.HexNumber, null, out byte r) &&
                    byte.TryParse(hex.Substring(4, 2), NumberStyles.HexNumber, null, out byte g) &&
                    byte.TryParse(hex.Substring(6, 2), NumberStyles.HexNumber, null, out byte b))
                {
                    return Windows.UI.Color.FromArgb(a, r, g, b);
                }
            }
        }
        return Windows.UI.Color.FromArgb(255, 0, 0, 0);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        if (value is Windows.UI.Color c)
        {
            return $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        }
        return "#FF000000";
    }
}

public class ProcessingVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is QueueItemStatus status && status == QueueItemStatus.Processing ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotImplementedException();
}

public class DoneVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is QueueItemStatus status && status == QueueItemStatus.Done ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotImplementedException();
}

public class ErrorVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is QueueItemStatus status && status == QueueItemStatus.Error ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotImplementedException();
}

public class PresetModeVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is string mode && parameter is string targetMode)
        {
            return string.Equals(mode, targetMode, StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
        }
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotImplementedException();
}

public class StringHexToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is string hex)
        {
            hex = hex.Replace("#", "");
            if (hex.Length == 6)
            {
                if (byte.TryParse(hex[..2], NumberStyles.HexNumber, null, out byte r) &&
                    byte.TryParse(hex.Substring(2, 2), NumberStyles.HexNumber, null, out byte g) &&
                    byte.TryParse(hex.Substring(4, 2), NumberStyles.HexNumber, null, out byte b))
                {
                    return new SolidColorBrush(Windows.UI.Color.FromArgb(255, r, g, b));
                }
            }
            else if (hex.Length == 8)
            {
                if (byte.TryParse(hex[..2], NumberStyles.HexNumber, null, out byte a) &&
                    byte.TryParse(hex.Substring(2, 2), NumberStyles.HexNumber, null, out byte r) &&
                    byte.TryParse(hex.Substring(4, 2), NumberStyles.HexNumber, null, out byte g) &&
                    byte.TryParse(hex.Substring(6, 2), NumberStyles.HexNumber, null, out byte b))
                {
                    return new SolidColorBrush(Windows.UI.Color.FromArgb(a, r, g, b));
                }
            }
        }
        return new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0));
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        if (value is SolidColorBrush brush)
        {
            var c = brush.Color;
            return $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        }
        return "#FF000000";
    }
}

