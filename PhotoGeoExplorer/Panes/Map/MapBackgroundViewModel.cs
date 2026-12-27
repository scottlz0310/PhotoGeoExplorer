using System;
using System.Threading;
using Microsoft.UI.Xaml;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 背景地図の切り替えと、表示中の背景の状態（選ばれた背景、注意書き、読み込み中）
/// </summary>
internal sealed class MapBackgroundViewModel : BindableBase
{
    private readonly IMapPaneService _service;
    private readonly MapBackgroundRequestResolver _requestResolver;
    private readonly MapViewController _viewController;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly Func<IMapSurface?> _getSurface;
    private int _generation;
    private string _notice = string.Empty;
    private IMapBackground? _background;
    private MapTileSourceType _currentTileSource = AppSettings.DefaultMapTileSource;

    /// <param name="service">背景の作成</param>
    /// <param name="requestResolver">選ばれた背景から、実際に表示する背景を決める処理</param>
    /// <param name="viewController">背景の変化と読み込みの状態を伝える先</param>
    /// <param name="uiDispatcher">UI スレッドへの受け渡し</param>
    /// <param name="getSurface">初期化済みの地図の表示面の取得。初期化前は <see langword="null"/></param>
    internal MapBackgroundViewModel(
        IMapPaneService service,
        MapBackgroundRequestResolver requestResolver,
        MapViewController viewController,
        IUiDispatcher uiDispatcher,
        Func<IMapSurface?> getSurface)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _requestResolver = requestResolver ?? throw new ArgumentNullException(nameof(requestResolver));
        _viewController = viewController ?? throw new ArgumentNullException(nameof(viewController));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        _getSurface = getSurface ?? throw new ArgumentNullException(nameof(getSurface));
    }

    /// <summary>
    /// 現在のタイルソース
    /// </summary>
    public MapTileSourceType CurrentTileSource
    {
        get => _currentTileSource;
        private set => SetProperty(ref _currentTileSource, value);
    }

    /// <summary>
    /// 背景地図についての注意書き（トークン未設定で代替表示中、認証エラーなど）。なければ空
    /// </summary>
    public string Notice
    {
        get => _notice;
        private set
        {
            if (SetProperty(ref _notice, value))
            {
                OnPropertyChanged(nameof(NoticeVisibility));
            }
        }
    }

    public Visibility NoticeVisibility => string.IsNullOrEmpty(_notice)
        ? Visibility.Collapsed
        : Visibility.Visible;

    /// <summary>
    /// 表示中の背景の生成要求。Mapbox のトークンがないときは、選ばれた背景ではなく代替の背景になる
    /// </summary>
    internal MapBackgroundRequest? DisplayedRequest { get; private set; }

    /// <summary>
    /// 地図に表示中の帰属表示の文言
    /// </summary>
    internal string AttributionText => _background?.AttributionText ?? string.Empty;

    /// <summary>
    /// 背景が読み込み・描画の待機中かどうか。待機中は地図画像を保存できない
    /// </summary>
    internal bool IsBusy => _background?.IsBusy == true;

    /// <summary>
    /// <see cref="IsBusy"/> が変化したとき。任意のスレッドから呼ばれる
    /// </summary>
    internal event EventHandler? BusyChanged;

    /// <summary>
    /// 表示中の背景を切り替えたとき。地図の初期化での最初の表示では発生しない
    /// </summary>
    internal event EventHandler? Switched;

    /// <summary>
    /// タイルソースを切り替える
    /// </summary>
    internal void SwitchTileSource(MapTileSourceType newSource)
    {
        if (_getSurface() is not { } surface)
        {
            // 地図の初期化前は、最初の描画に使う背景として記録するだけにする。
            // 既定の背景で先に通信を始めないよう、設定は地図の初期化より先に読む（MainWindow）。
            CurrentTileSource = newSource;
            return;
        }

        try
        {
            // 新しい背景を先に作ってから差し替える。作成に失敗しても、表示中の背景は変わらない
            var request = CreateRequest(newSource, out var notice);
            var background = _service.CreateBackground(request);
            Display(surface, background, newSource, request, notice);
            Switched?.Invoke(this, EventArgs.Empty);
            _viewController.UpdateTileSource(newSource, request.SourceType, background.AttributionText, background.IsBusy);

            AppLog.Info($"Switched map tile source to {newSource} (displaying {request.SourceType})");
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            AppLog.Error("Map tile switch failed.", ex);
        }
    }

    /// <summary>
    /// 作成済みの背景を地図に表示し、前の背景を破棄する
    /// </summary>
    internal void Display(
        IMapSurface surface,
        IMapBackground background,
        MapTileSourceType selectedSource,
        MapBackgroundRequest request,
        string notice)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(background);

        var oldBackground = SwapBackground(background);
        surface.ReplaceBackground(background);
        oldBackground?.Dispose();
        DisplayedRequest = request;
        CurrentTileSource = selectedSource;
        Notice = notice;
    }

    /// <summary>
    /// 表示中の背景を破棄する
    /// </summary>
    internal void Release()
    {
        var background = Interlocked.Exchange(ref _background, null);
        if (background is not null)
        {
            background.BusyChanged -= OnBackgroundBusyChanged;
            background.FrameRendered -= OnBackgroundFrameRendered;
            background.Dispose();
        }
    }

    // 代替の背景で表示するときも、保存済みの設定値（CurrentTileSource）は書き換えない
    internal MapBackgroundRequest CreateRequest(MapTileSourceType requested, out string notice)
    {
        var generation = ++_generation;
        return _requestResolver.Resolve(
            requested,
            () => OnMapboxAuthenticationFailed(generation),
            _uiDispatcher.TryEnqueue,
            out notice);
    }

    // 通知の購読は、新しい背景を地図へ載せる（描画を始める）前に付け替える。古い背景は、表示面が外したあとに呼び出し側が破棄する
    private IMapBackground? SwapBackground(IMapBackground newBackground)
    {
        var oldBackground = Volatile.Read(ref _background);
        if (oldBackground is not null)
        {
            oldBackground.BusyChanged -= OnBackgroundBusyChanged;
            oldBackground.FrameRendered -= OnBackgroundFrameRendered;
        }

        newBackground.BusyChanged += OnBackgroundBusyChanged;
        newBackground.FrameRendered += OnBackgroundFrameRendered;
        Volatile.Write(ref _background, newBackground);
        return oldBackground;
    }

    private void OnBackgroundBusyChanged(object? sender, EventArgs e)
    {
        _viewController.UpdateBusy(IsBusy);
        BusyChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnBackgroundFrameRendered(object? sender, EventArgs e)
        => _viewController.NotifyFrameRendered();

    // タイル取得スレッドから呼ばれる。切り替え済みの古い背景からの通知は捨てる。
    private void OnMapboxAuthenticationFailed(int generation)
    {
        void Apply()
        {
            if (generation == _generation)
            {
                Notice = LocalizationService.GetString("MapStatus.MapboxAuthFailed");
            }
        }

        if (!_uiDispatcher.IsAvailable)
        {
            Apply();
            return;
        }

        _ = _uiDispatcher.TryEnqueue(Apply);
    }
}
