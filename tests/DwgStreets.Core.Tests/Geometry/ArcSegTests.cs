using System;
using DwgStreets.Core.Geometry;
using Xunit;

namespace DwgStreets.Core.Tests.Geometry;

public class ArcSegTests
{
    // Четверть окружности R=10 с центром в начале координат: (10,0) → (0,10) против часовой.
    private static readonly double QuarterBulge = Math.Tan(Math.PI / 8);

    private readonly ArcSeg _ccw = ArcSeg.FromBulge(new Vec2(10, 0), new Vec2(0, 10), QuarterBulge);

    [Fact]
    public void FromPositiveBulgeIsCounterClockwise()
    {
        Assert.True(_ccw.IsCcw);
        Near.Equal(new Vec2(0, 0), _ccw.Center);
        Near.Equal(10, _ccw.Radius);
        Near.Equal(Math.PI / 2, _ccw.Sweep);
        Near.Equal(5 * Math.PI, _ccw.Length);
        Near.Equal(new Vec2(10, 0), _ccw.Start);
        Near.Equal(new Vec2(0, 10), _ccw.End);
    }

    [Fact]
    public void FromNegativeBulgeIsClockwise()
    {
        var cw = ArcSeg.FromBulge(new Vec2(10, 0), new Vec2(0, 10), -QuarterBulge);
        Assert.False(cw.IsCcw);
        Near.Equal(new Vec2(10, 10), cw.Center);
        Near.Equal(10, cw.Radius);
        Near.Equal(new Vec2(-1, 0), cw.TangentAt(0));
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(-0.3)]
    [InlineData(1.0)]
    [InlineData(-2.5)]
    public void BulgeRoundTrip(double bulge)
    {
        var start = new Vec2(3, -2);
        var end = new Vec2(17, 5);
        var arc = ArcSeg.FromBulge(start, end, bulge);
        Near.Equal(bulge, arc.Bulge, 1e-12);
        Near.Equal(start, arc.Start);
        Near.Equal(end, arc.End);
    }

    [Fact]
    public void TangentIsPerpendicularToRadius()
    {
        Near.Equal(new Vec2(0, 1), _ccw.TangentAt(0));
        Near.Equal(new Vec2(-1, 0), _ccw.TangentAt(_ccw.Length));
        var s = _ccw.Length / 3;
        Near.Equal(0, _ccw.TangentAt(s).Dot(_ccw.PointAt(s) - _ccw.Center), 1e-12);
    }

    [Fact]
    public void OffsetKeepsArcAndChangesRadius()
    {
        // Против часовой: левая сторона — к центру.
        var left = Assert.IsType<ArcSeg>(_ccw.Offset(2));
        Near.Equal(8, left.Radius);
        Near.Equal(_ccw.Center, left.Center);
        Near.Equal(_ccw.Sweep, left.Sweep);

        var right = Assert.IsType<ArcSeg>(_ccw.Offset(-2));
        Near.Equal(12, right.Radius);

        // По часовой: левая сторона — от центра.
        var cw = (ArcSeg)_ccw.Reversed();
        Near.Equal(12, Assert.IsType<ArcSeg>(cw.Offset(2)).Radius);
    }

    [Fact]
    public void OffsetToCenterDegenerates()
    {
        Assert.Null(_ccw.Offset(10));
        Assert.Null(_ccw.Offset(12));
    }

    [Fact]
    public void ClosestParameter()
    {
        Near.Equal(_ccw.Length / 2, _ccw.ClosestParameter(new Vec2(20, 20)));
        Near.Equal(0, _ccw.ClosestParameter(new Vec2(5, -1)));
        Near.Equal(_ccw.Length, _ccw.ClosestParameter(new Vec2(-1, 5)));
    }

    [Fact]
    public void ReversedAndSub()
    {
        var rev = (ArcSeg)_ccw.Reversed();
        Near.Equal(_ccw.End, rev.Start);
        Near.Equal(_ccw.Start, rev.End);
        Assert.False(rev.IsCcw);

        var sub = _ccw.Sub(_ccw.Length / 4, _ccw.Length / 2);
        Near.Equal(_ccw.PointAt(_ccw.Length / 4), sub.Start);
        Near.Equal(_ccw.PointAt(_ccw.Length / 2), sub.End);
    }

    [Fact]
    public void BoundsIncludeExtremePoints()
    {
        var half = ArcSeg.FromBulge(new Vec2(10, 0), new Vec2(-10, 0), 1);
        var box = half.Bounds;
        Near.Equal(10, box.MaxY);
        Near.Equal(0, box.MinY);
        Near.Equal(-10, box.MinX);
    }

    [Fact]
    public void WithStartAndEndMoveAlongCircle()
    {
        var longer = (ArcSeg)_ccw.WithEnd(new Vec2(-10, 0));
        Near.Equal(Math.PI, longer.Sweep);
        var shorter = (ArcSeg)_ccw.WithStart(Vec2.FromAngle(Math.PI / 4) * 10);
        Near.Equal(Math.PI / 4, shorter.Sweep);
        Near.Equal(Math.PI / 4, shorter.StartAngle);
        Assert.Throws<GeometryException>(() => _ccw.WithStart(new Vec2(-10, 0)));
    }
}
