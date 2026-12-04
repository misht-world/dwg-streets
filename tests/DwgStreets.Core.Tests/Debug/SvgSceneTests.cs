using DwgStreets.Core.Debug;
using DwgStreets.Core.Geometry;
using Xunit;

namespace DwgStreets.Core.Tests.Debug;

public class SvgSceneTests
{
    [Fact]
    public void FlipsYAxisAndUsesInvariantNumbers()
    {
        var svg = new SvgScene("t")
            .AddLine(new Vec2(0, 0), new Vec2(10.5, 20), SvgStyle.Edge)
            .ToSvg(pixelsPerMeter: 2, marginPx: 10);

        // (0,0) — внизу слева: y = (20 − 0)·2 + 10 = 50; (10.5, 20) — вверху справа.
        Assert.Contains("M 10 50 L 31 10", svg);
        Assert.DoesNotContain(",5", svg);
    }

    [Fact]
    public void CounterClockwiseArcHasZeroSweepFlag()
    {
        var ccw = ArcSeg.FromBulge(new Vec2(10, 0), new Vec2(0, 10), 0.4);
        Assert.Contains(" 0 0 0 ", new SvgScene("ccw").Add(ccw, SvgStyle.Edge).ToSvg());
        Assert.Contains(" 0 0 1 ", new SvgScene("cw").Add(ccw.Reversed(), SvgStyle.Edge).ToSvg());
    }

    [Fact]
    public void EscapesText()
    {
        var svg = new SvgScene("a<b").AddText(new Vec2(0, 0), "R&D").ToSvg();
        Assert.Contains("a&lt;b", svg);
        Assert.Contains("R&amp;D", svg);
    }
}
