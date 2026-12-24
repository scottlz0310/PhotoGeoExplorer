using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services;
using PhotoGeoExplorer.Services.MapRendering;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// 要求を記録し、範囲ごとに 1 件の境界を返す <see cref="IAreaBoundaryProvider"/>。
/// </summary>
internal sealed class FakeAreaBoundaryProvider : IAreaBoundaryProvider
{
    public event EventHandler? Invalidated;

    internal List<(GeoExtent Extent, double Tolerance)> Requests { get; } = [];

    /// <summary>応答。既定は、すぐに 1 件を返す</summary>
    internal Func<Task<IReadOnlyList<AreaBoundary>>> Respond { get; set; }
        = static () => Task.FromResult<IReadOnlyList<AreaBoundary>>([new AreaBoundary("01000", [])]);

    internal bool HasSubscribers => Invalidated is not null;

    public Task<IReadOnlyList<AreaBoundary>> GetBoundariesAsync(GeoExtent extent, double tolerance, CancellationToken cancellationToken)
    {
        Requests.Add((extent, tolerance));
        return Respond();
    }

    internal void RaiseInvalidated() => Invalidated?.Invoke(this, EventArgs.Empty);
}
