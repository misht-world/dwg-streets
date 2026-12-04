using DwgStreets.Core.Geometry;
using Xunit;

namespace DwgStreets.Core.Tests.Geometry;

public class IntersectionsTests
{
    [Fact]
    public void LineLine()
    {
        var p = Intersections.LineLine(new Vec2(0, 0), new Vec2(1, 1), new Vec2(10, 0), new Vec2(-1, 1));
        Assert.NotNull(p);
        Near.Equal(new Vec2(5, 5), p!.Value);
        Assert.Null(Intersections.LineLine(new Vec2(0, 0), new Vec2(1, 0), new Vec2(0, 1), new Vec2(-3, 0)));
    }

    [Fact]
    public void LineCircle()
    {
        var two = Intersections.LineCircle(new Vec2(-20, 0), new Vec2(1, 0), new Vec2(0, 0), 5);
        Assert.Equal(2, two.Count);
        Near.Equal(new Vec2(-5, 0), two[0]);
        Near.Equal(new Vec2(5, 0), two[1]);

        var tangent = Intersections.LineCircle(new Vec2(-20, 5), new Vec2(1, 0), new Vec2(0, 0), 5);
        Near.Equal(new Vec2(0, 5), Assert.Single(tangent));

        Assert.Empty(Intersections.LineCircle(new Vec2(-20, 6), new Vec2(1, 0), new Vec2(0, 0), 5));
    }

    [Fact]
    public void CircleCircle()
    {
        var two = Intersections.CircleCircle(new Vec2(0, 0), 5, new Vec2(8, 0), 5);
        Assert.Equal(2, two.Count);
        Near.Equal(new Vec2(4, 3), two[0]);
        Near.Equal(new Vec2(4, -3), two[1]);

        Near.Equal(new Vec2(5, 0), Assert.Single(Intersections.CircleCircle(new Vec2(0, 0), 5, new Vec2(10, 0), 5)));
        Near.Equal(new Vec2(5, 0), Assert.Single(Intersections.CircleCircle(new Vec2(0, 0), 5, new Vec2(2, 0), 3)));
        Assert.Empty(Intersections.CircleCircle(new Vec2(0, 0), 5, new Vec2(20, 0), 5));
        Assert.Empty(Intersections.CircleCircle(new Vec2(0, 0), 5, new Vec2(0, 0), 3));
    }

    [Fact]
    public void BoundedSegmentsOnly()
    {
        var a = new LineSeg(new Vec2(0, 0), new Vec2(10, 0));
        Near.Equal(new Vec2(5, 0), Assert.Single(Intersections.Of(a, new LineSeg(new Vec2(5, -5), new Vec2(5, 5)))));
        Assert.Empty(Intersections.Of(a, new LineSeg(new Vec2(15, -5), new Vec2(15, 5))));

        // Четверть окружности (10,0)→(0,10): прямая y=x пересекает её один раз, вторая точка вне дуги.
        var arc = ArcSeg.FromBulge(new Vec2(10, 0), new Vec2(0, 10), System.Math.Tan(System.Math.PI / 8));
        var diag = new LineSeg(new Vec2(-20, -20), new Vec2(20, 20));
        var hit = Assert.Single(Intersections.Of(diag, arc));
        Near.Equal(new Vec2(7.0710678, 7.0710678), hit, 1e-6);
        Assert.Single(Intersections.Of(arc, diag));
    }
}
