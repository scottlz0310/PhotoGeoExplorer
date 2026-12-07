namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>視点の中心（Web メルカトル、メートル）と解像度（メートル／論理ピクセル）。大きさは含まない。</summary>
internal readonly record struct MapViewPose(double CenterX, double CenterY, double Resolution);
