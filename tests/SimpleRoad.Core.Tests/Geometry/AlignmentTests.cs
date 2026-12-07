using System;
using SimpleRoad.Core.Geometry;
using Xunit;

namespace SimpleRoad.Core.Tests.Geometry;

public class AlignmentTests
{
    private readonly Alignment _axis = new(Path2Tests.LineArcLine(), stationStart: 100);

    [Fact]
    public void StationRange()
    {
        Near.Equal(100, _axis.StationStart);
        Near.Equal(100 + _axis.Length, _axis.StationEnd);
        Assert.True(_axis.Contains(100));
        Assert.False(_axis.Contains(99));
    }

    [Fact]
    public void PointAtWithLeftAndRightOffset()
    {
        Near.Equal(new Vec2(20, 0), _axis.PointAt(120));
        Near.Equal(new Vec2(20, 3.5), _axis.PointAt(120, 3.5));
        Near.Equal(new Vec2(20, -3.5), _axis.PointAt(120, -3.5));

        // На конечной прямой ось идёт на север, левая сторона — запад.
        Near.Equal(new Vec2(85, 70), _axis.PointAt(_axis.StationEnd, 5));
    }

    [Fact]
    public void PointAtOutsideAxisThrows() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => _axis.PointAt(50));

    [Fact]
    public void ProjectOnLine()
    {
        var r = _axis.Project(new Vec2(30, -4));
        Near.Equal(130, r.Station);
        Near.Equal(-4, r.Offset);
        Near.Equal(new Vec2(30, 0), r.AxisPoint);
        Assert.Equal(StationPosition.Within, r.Position);
    }

    [Fact]
    public void ProjectOnArcBothSides()
    {
        // Точка на биссектрисе дуги: внутрь (к центру) — слева, наружу — справа.
        var mid = 100 + 50 + (10 * Math.PI);
        var dir = new Vec2(Math.Cos(-Math.PI / 4), Math.Sin(-Math.PI / 4));
        var center = new Vec2(50, 40);

        var inside = _axis.Project(center + (dir * 30));
        Near.Equal(mid, inside.Station);
        Near.Equal(10, inside.Offset);

        var outside = _axis.Project(center + (dir * 46));
        Near.Equal(mid, outside.Station);
        Near.Equal(-6, outside.Offset);
    }

    [Fact]
    public void ProjectBeyondEnds()
    {
        var before = _axis.Project(new Vec2(-10, 2));
        Assert.Equal(StationPosition.Before, before.Position);
        Near.Equal(100, before.Station);

        var after = _axis.Project(new Vec2(91, 80));
        Assert.Equal(StationPosition.After, after.Position);
        Near.Equal(_axis.StationEnd, after.Station);
    }

    [Fact]
    public void PointOnAxisHasZeroOffset() =>
        Near.Equal(0, _axis.Project(_axis.PointAt(170)).Offset);

    [Fact]
    public void PointAtAndProjectRoundTrip()
    {
        for (var station = _axis.StationStart; station <= _axis.StationEnd; station += 7.3)
        {
            foreach (var offset in new[] { -15.0, -3.5, 0.0, 2.0, 12.0 })
            {
                var r = _axis.Project(_axis.PointAt(station, offset));
                Near.Equal(station, r.Station, 1e-9);
                Near.Equal(offset, r.Offset, 1e-9);
            }
        }
    }
}
