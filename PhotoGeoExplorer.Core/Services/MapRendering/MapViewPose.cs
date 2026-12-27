namespace PhotoGeoExplorer.Services.MapRendering;

/// <summary>視点の中心（Web メルカトル、メートル）・解像度（メートル／論理ピクセル）・向き（画面の上にする方位。度）・傾き（度）。大きさは含まない。</summary>
internal readonly record struct MapViewPose(double CenterX, double CenterY, double Resolution, double Bearing = 0, double Pitch = 0);
