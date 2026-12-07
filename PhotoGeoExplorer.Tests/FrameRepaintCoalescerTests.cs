using System;
using System.Collections.Generic;
using PhotoGeoExplorer.Panes.Map.SkiaAdapter;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public sealed class FrameRepaintCoalescerTests
{
    // R=要求、F=フレーム、C=取り消し。結果は、描画（p）・フレーム呼び出しの開始（+）と終了（-）の順
    [Theory]
    [InlineData("R", "+p")]
    [InlineData("RF", "+p-")]
    [InlineData("RRRR", "+p")]
    [InlineData("RRRRF", "+pp")]
    [InlineData("RRRRFF", "+pp-")]
    [InlineData("RFR", "+p-+p")]
    [InlineData("RRFRRF", "+ppp")]
    [InlineData("RRCF", "+p-")]
    [InlineData("RCR", "+p-+p")]
    [InlineData("RRCRF", "+p-+p-")]
    [InlineData("F", "")]
    [InlineData("C", "")]
    public void RepaintsAtMostOncePerFrame(string operations, string expected)
    {
        ArgumentNullException.ThrowIfNull(operations);
        var log = new List<char>();
        var coalescer = new FrameRepaintCoalescer(() => log.Add('p'), () => log.Add('+'), () => log.Add('-'));

        foreach (var operation in operations)
        {
            switch (operation)
            {
                case 'R':
                    coalescer.Request();
                    break;
                case 'F':
                    coalescer.OnFrame();
                    break;
                default:
                    coalescer.Cancel();
                    break;
            }
        }

        Assert.Equal(expected, string.Concat(log));
    }
}
