using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.ViewModels;

internal sealed class PhotoListItem : BindableBase
{
    private BitmapImage? _thumbnail;
    private string? _thumbnailKey;
    private int _generation;
    private int? _pixelWidth;
    private int? _pixelHeight;
    private DateTimeOffset? _takenAt;
    private bool? _hasLocation;
    private bool _isLocationFixFailed;
    private string? _toolTipText;
    private readonly bool _isGeneratedToolTip;

    public PhotoListItem(PhotoItem item, BitmapImage? thumbnail, string? toolTipText = null, string? thumbnailKey = null, bool isGeneratedToolTip = false)
    {
        Item = item ?? throw new ArgumentNullException(nameof(item));
        _thumbnail = thumbnail;
        _toolTipText = toolTipText;
        _isGeneratedToolTip = isGeneratedToolTip;
        _thumbnailKey = thumbnailKey;
        _generation = 0;
        _pixelWidth = item.PixelWidth;
        _pixelHeight = item.PixelHeight;
        _takenAt = item.TakenAt;
        _hasLocation = item.HasLocation;
        _isLocationFixFailed = false;
    }

    public PhotoItem Item { get; }
    public string FilePath => Item.FilePath;
    public string FileName => Item.FileName;
    public string SizeText => Item.SizeText;
    public string ModifiedAtText => Item.ModifiedAtText;
    public DateTimeOffset? TakenAt => _takenAt;
    public bool? HasLocation => _hasLocation;
    public string TakenAtText => _takenAt?.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty;
    public Symbol LocationStatusSymbol => _hasLocation switch
    {
        true => Symbol.Map,
        false when _isLocationFixFailed => Symbol.Important,
        false => Symbol.Cancel,
        _ => Symbol.Map
    };
    public string? LocationStatusTooltip => _hasLocation switch
    {
        true => LocalizationService.GetString("StatusBar.GpsAvailable"),
        false when _isLocationFixFailed => LocalizationService.GetString("StatusBar.GpsFixFailed"),
        false => LocalizationService.GetString("StatusBar.GpsMissing"),
        _ => null
    };
    public Visibility LocationStatusVisibility => IsFolder || _hasLocation is null
        ? Visibility.Collapsed
        : Visibility.Visible;
    public string ResolutionText
    {
        get
        {
            if (IsFolder || _pixelWidth is null || _pixelHeight is null)
            {
                return string.Empty;
            }

            if (_pixelWidth <= 0 || _pixelHeight <= 0)
            {
                return string.Empty;
            }

            return $"{_pixelWidth} x {_pixelHeight}";
        }
    }
    public bool IsFolder => Item.IsFolder;
    public string? ToolTipText => _toolTipText;

    public BitmapImage? Thumbnail
    {
        get => _thumbnail;
        private set => SetProperty(ref _thumbnail, value);
    }

    public string? ThumbnailKey
    {
        get => _thumbnailKey;
        private set => SetProperty(ref _thumbnailKey, value);
    }

    public int Generation => _generation;

    public int? PixelWidth => _pixelWidth;
    public int? PixelHeight => _pixelHeight;

    public bool HasThumbnail => _thumbnail is not null;

    public Visibility ThumbnailVisibility => IsFolder || _thumbnail is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility PlaceholderVisibility => IsFolder || _thumbnail is not null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility FolderIconVisibility => IsFolder ? Visibility.Visible : Visibility.Collapsed;

    public bool UpdateThumbnail(BitmapImage? thumbnail, string? expectedKey, int expectedGeneration, int? width = null, int? height = null)
    {
        // 世代とキーが一致する場合のみ更新
        if (_generation != expectedGeneration || _thumbnailKey != expectedKey)
        {
            return false;
        }

        var updated = false;

        if (thumbnail is not null)
        {
            Thumbnail = thumbnail;
            updated = true;
        }

        // 解像度を更新
        if (width.HasValue && height.HasValue)
        {
            _pixelWidth = width;
            _pixelHeight = height;
            OnPropertyChanged(nameof(PixelWidth));
            OnPropertyChanged(nameof(PixelHeight));
            OnPropertyChanged(nameof(ResolutionText));
            updated = true;

            if (_isGeneratedToolTip)
            {
                UpdateGeneratedToolTipText();
            }
        }

        if (!updated)
        {
            return false;
        }

        OnPropertyChanged(nameof(HasThumbnail));
        OnPropertyChanged(nameof(ThumbnailVisibility));
        OnPropertyChanged(nameof(PlaceholderVisibility));
        return true;
    }

    public void SetThumbnailKey(string? key)
    {
        ThumbnailKey = key;
        _generation++;
    }

    public bool UpdateMetadata(DateTimeOffset? takenAt, bool? hasLocation, bool isLocationFixFailed = false)
    {
        var normalizedFixFailed = hasLocation == false && isLocationFixFailed;
        if (_takenAt == takenAt
            && _hasLocation == hasLocation
            && _isLocationFixFailed == normalizedFixFailed)
        {
            return false;
        }

        _takenAt = takenAt;
        _hasLocation = hasLocation;
        _isLocationFixFailed = normalizedFixFailed;
        OnPropertyChanged(nameof(TakenAt));
        OnPropertyChanged(nameof(HasLocation));
        OnPropertyChanged(nameof(TakenAtText));
        OnPropertyChanged(nameof(LocationStatusSymbol));
        OnPropertyChanged(nameof(LocationStatusTooltip));
        OnPropertyChanged(nameof(LocationStatusVisibility));
        return true;
    }

    // ListView・GridView の項目は ToString() を画面読み上げの名前にするため、型名にならないようファイル名・フォルダー名を返す（#424）
    public override string ToString() => FileName;

    private void UpdateGeneratedToolTipText()
    {
        var lines = new System.Collections.Generic.List<string>
        {
            $"{LocalizationService.GetString("ToolTip.FileName")}: {FileName}"
        };

        if (IsFolder)
        {
            lines.Add($"{LocalizationService.GetString("ToolTip.ModifiedAt")}: {ModifiedAtText}");
            _toolTipText = string.Join("\n", lines);
            OnPropertyChanged(nameof(ToolTipText));
            return;
        }

        if (!string.IsNullOrWhiteSpace(SizeText))
        {
            lines.Add($"{LocalizationService.GetString("ToolTip.Size")}: {SizeText}");
        }

        if (!string.IsNullOrWhiteSpace(ResolutionText))
        {
            lines.Add($"{LocalizationService.GetString("ToolTip.Resolution")}: {ResolutionText}");
        }

        lines.Add($"{LocalizationService.GetString("ToolTip.ModifiedAt")}: {ModifiedAtText}");
        lines.Add($"{LocalizationService.GetString("ToolTip.FullPath")}: {FilePath}");

        _toolTipText = string.Join("\n", lines);
        OnPropertyChanged(nameof(ToolTipText));
    }
}
