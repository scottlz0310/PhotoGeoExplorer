using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 地図に重ねる案内カードの内容・表示状態・位置
/// </summary>
internal sealed class MapStatusViewModel : BindableBase
{
    private string _title = string.Empty;
    private string _detail = string.Empty;
    private Symbol _icon = Symbol.Map;
    private Visibility _visibility = Visibility.Collapsed;
    private Thickness _panelMargin = CreatePanelMargin(MapBackgroundCatalog.Default.Type, showsAreaBoundaries: false);

    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    public string Detail
    {
        get => _detail;
        private set => SetProperty(ref _detail, value);
    }

    public Symbol Icon
    {
        get => _icon;
        private set => SetProperty(ref _icon, value);
    }

    public Visibility Visibility
    {
        get => _visibility;
        private set => SetProperty(ref _visibility, value);
    }

    /// <summary>
    /// 案内カードの外側の余白。下側は、表示中の背景の帰属表示を避ける高さにする
    /// </summary>
    public Thickness PanelMargin
    {
        get => _panelMargin;
        private set => SetProperty(ref _panelMargin, value);
    }

    internal void ShowInitializationFailed() => Show("MapStatus.InitFailedTitle", "MapStatus.SeeLogDetail");

    internal void ShowPhotoNotSelected() => Show("MapStatus.SelectPhotoTitle", "MapStatus.SelectPhotoDetail");

    internal void ShowLocationMissing() => Show("MapStatus.LocationMissingTitle", "MapStatus.LocationMissingSelectionDetail");

    internal void Hide() => Visibility = Visibility.Collapsed;

    /// <summary>
    /// 帰属表示に重ならない位置へ動かす
    /// </summary>
    /// <param name="displayedSource">実際に表示する背景（トークンがない Mapbox の代わりの背景を含む）</param>
    /// <param name="showsAreaBoundaries">字地名の境界を表示中か。境界の出典の分だけ、帰属表示が高くなる</param>
    internal void AvoidAttribution(MapTileSourceType displayedSource, bool showsAreaBoundaries)
        => PanelMargin = CreatePanelMargin(displayedSource, showsAreaBoundaries);

    private void Show(string titleKey, string detailKey)
    {
        Title = LocalizationService.GetString(titleKey);
        Detail = LocalizationService.GetString(detailKey);
        Icon = Symbol.Map;
        Visibility = Visibility.Visible;
    }

    private static Thickness CreatePanelMargin(MapTileSourceType displayedSource, bool showsAreaBoundaries)
    {
        const double margin = 8;
        var descriptor = MapBackgroundCatalog.Get(displayedSource);
        var bottom = MapAttributionLayout.GetReservedHeight(showsAreaBoundaries ? descriptor.WithAreaBoundaries() : descriptor);
        return new Thickness(margin, margin, margin, bottom);
    }
}
