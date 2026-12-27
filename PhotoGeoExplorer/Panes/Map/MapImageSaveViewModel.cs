using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;
using PhotoGeoExplorer.State;
using PhotoGeoExplorer.ViewModels;

namespace PhotoGeoExplorer.Panes.Map;

/// <summary>
/// 地図画像の保存の可否と手順。保存の条件を選ぶダイアログの状態は <see cref="MapImageExportViewModel"/> が持つ
/// </summary>
internal sealed class MapImageSaveViewModel : BindableBase
{
    private readonly IMapImageService _imageService;
    private readonly WorkspaceState _workspaceState;
    private readonly Func<bool> _isMapInitialized;
    private readonly Func<MapImageExportSource> _createSource;
    private readonly Func<IMapImageExporter> _createExporter;
    private readonly FolderPickerHistory _saveFolderHistory = new();
    private CancellationTokenSource? _saveCts;
    private bool _hasValidViewport;
    private bool _isTileLoading;
    private bool _isSaving;

    /// <param name="imageService">ファイル名の決定と書き込み</param>
    /// <param name="workspaceState">保存先の初期値にするフォルダーと、結果の通知先</param>
    /// <param name="isMapInitialized">地図が初期化済みか</param>
    /// <param name="createSource">保存を始める時点の地図の取得</param>
    /// <param name="createExporter">画像を作る処理の生成</param>
    internal MapImageSaveViewModel(
        IMapImageService imageService,
        WorkspaceState workspaceState,
        Func<bool> isMapInitialized,
        Func<MapImageExportSource> createSource,
        Func<IMapImageExporter> createExporter)
    {
        _imageService = imageService ?? throw new ArgumentNullException(nameof(imageService));
        _workspaceState = workspaceState ?? throw new ArgumentNullException(nameof(workspaceState));
        _isMapInitialized = isMapInitialized ?? throw new ArgumentNullException(nameof(isMapInitialized));
        _createSource = createSource ?? throw new ArgumentNullException(nameof(createSource));
        _createExporter = createExporter ?? throw new ArgumentNullException(nameof(createExporter));
    }

    /// <summary>
    /// 地図画像を保存中かどうか
    /// </summary>
    public bool IsSaving
    {
        get => _isSaving;
        private set
        {
            if (SetProperty(ref _isSaving, value))
            {
                OnPropertyChanged(nameof(CanSave));
            }
        }
    }

    /// <summary>
    /// 現在の地図表示を画像として保存できるかどうか
    /// </summary>
    public bool CanSave => _isMapInitialized()
        && _hasValidViewport
        && !_isTileLoading
        && !IsSaving;

    internal void NotifyMapInitializedChanged() => OnPropertyChanged(nameof(CanSave));

    /// <summary>
    /// View が保持する Viewport とタイル読み込み状態を保存可否へ反映する
    /// </summary>
    internal void UpdateState(bool hasValidViewport, bool isTileLoading)
    {
        if (_hasValidViewport == hasValidViewport && _isTileLoading == isTileLoading)
        {
            return;
        }

        _hasValidViewport = hasValidViewport;
        _isTileLoading = isTileLoading;
        OnPropertyChanged(nameof(CanSave));
    }

    /// <summary>
    /// 進行中の保存を取り消し、保存できない状態にする
    /// </summary>
    internal void Stop()
    {
        _saveCts?.Cancel();
        UpdateState(hasValidViewport: false, isTileLoading: false);
    }

    /// <summary>
    /// 条件を選ぶダイアログと保存先の選択を View に委譲して、地図画像を PNG で保存する
    /// </summary>
    internal async Task SaveAsync(
        MapImageExportDialogAsync showDialogAsync,
        MapImageSavePickerAsync showSavePickerAsync)
    {
        ArgumentNullException.ThrowIfNull(showDialogAsync);
        ArgumentNullException.ThrowIfNull(showSavePickerAsync);

        if (!CanSave)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _saveCts = cts;
        IsSaving = true;

        try
        {
            var source = _createSource();
            var export = new MapImageExportViewModel(_createExporter(), source);
            await using (export.ConfigureAwait(true))
            {
                export.Start();
                if (!await showDialogAsync(export, cts.Token).ConfigureAwait(true))
                {
                    NotifyCanceled();
                    return;
                }

                var suggestedFileName = _imageService.CreateDefaultFileName(DateTimeOffset.Now);
                var pickerOptions = MapImageSavePickerOptions.Create(
                    _saveFolderHistory.GetStartFolder(MapImageSavePickerOptions.SettingsIdentifier),
                    _workspaceState.CurrentFolderPath,
                    suggestedFileName);
                var outputPath = await showSavePickerAsync(pickerOptions, cts.Token).ConfigureAwait(true);

                if (outputPath is null)
                {
                    NotifyCanceled();
                    return;
                }

                _saveFolderHistory.RecordFileLocation(MapImageSavePickerOptions.SettingsIdentifier, outputPath);
                using var pngStream = export.OpenImageToSave();
                await _imageService.SavePngAsync(pngStream, outputPath, cts.Token).ConfigureAwait(true);
                _workspaceState.RequestNotification(
                    $"{LocalizationService.GetString("Message.MapImageSaveSucceeded")} {outputPath}",
                    InfoBarSeverity.Success);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            NotifyCanceled();
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to save the current map image.", ex);
            _workspaceState.RequestNotification(
                $"{LocalizationService.GetString("Message.MapImageSaveFailed")} {ex.Message}",
                InfoBarSeverity.Error);
            throw;
        }
        finally
        {
            if (ReferenceEquals(_saveCts, cts))
            {
                _saveCts = null;
            }

            cts.Dispose();
            IsSaving = false;
        }
    }

    private void NotifyCanceled()
        => _workspaceState.RequestNotification(
            LocalizationService.GetString("Message.MapImageSaveCanceled"),
            InfoBarSeverity.Informational);
}
