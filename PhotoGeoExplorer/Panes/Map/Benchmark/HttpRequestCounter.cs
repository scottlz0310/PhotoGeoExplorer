using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Tracing;
using System.Threading;

namespace PhotoGeoExplorer.Panes.Map.Benchmark;

/// <summary>
/// プロセス内の HTTP リクエストの開始を数える。どちらの描画エンジンの取得も、エンジンに手を入れずに同じ方法で数えられる。
/// URL は記録しない。
/// </summary>
[ExcludeFromCodeCoverage(Justification = "ランタイムの EventSource の購読だけで、判断を持たない。数え方は計測の実行で確かめる。")]
internal sealed class HttpRequestCounter : EventListener
{
    private long _count;

    internal long Count => Interlocked.Read(ref _count);

    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (eventSource.Name == "System.Net.Http")
        {
            EnableEvents(eventSource, EventLevel.Informational);
        }
    }

    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        if (eventData.EventName == "RequestStart")
        {
            Interlocked.Increment(ref _count);
        }
    }
}
