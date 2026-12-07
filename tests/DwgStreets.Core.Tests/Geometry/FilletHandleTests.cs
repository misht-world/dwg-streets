using System;
using System.Collections.Generic;
using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Tests.Debug;
using DwgStreets.Core.Tests.Generation;
using Xunit;

namespace DwgStreets.Core.Tests.Geometry;

/// <summary>Ручки радиусов (угол узла, кривая оси): положение, курсор → радиус, дуга по касательным.</summary>
public class FilletHandleTests
{
    /// <summary>Скругление R между лучом по +X к началу координат и лучом от него под углом <paramref name="degrees"/> влево.</summary>
    private static ArcSeg Fillet(double radius, double degrees)
    {
        var d = degrees * Math.PI / 180;
        var t = radius * Math.Tan(d / 2);
        return ArcSeg.FromBulge(new Vec2(-t, 0), Vec2.FromAngle(d) * t, Math.Tan(d / 4));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(35)]
    [InlineData(150)]
    public void HandleSitsOnTheArcMiddleAndGivesItsRadiusBack(double degrees)
    {
        var arc = Fillet(12, degrees);
        var h = FilletHandle.Of(arc)!;
        Assert.True(h.Vertex.AlmostEquals(Vec2.Zero, 1e-9));
        Assert.Equal(1, h.Turn);
        Near.Equal(degrees * Math.PI / 180, h.Deflection, 1e-9);

        var middle = arc.PointAt(arc.Length / 2);
        Assert.True(h.PointAt(12).AlmostEquals(middle, 1e-9));
        Near.Equal(12, h.RadiusAt(middle), 1e-9);

        // Курсор сбоку от биссектрисы — по проекции; за вершиной наружу — 0.
        Near.Equal(12, h.RadiusAt(middle + (h.Inward.PerpLeft * 5)), 1e-9);
        Near.Equal(0, h.RadiusAt(h.Vertex - (h.Inward * 3)), 1e-9);

        // Дуга другого радиуса — касательна к тем же прямым.
        var bigger = h.Arc(20);
        Near.Equal(20, bigger.Radius, 1e-9);
        Near.Equal(0, bigger.Start.Y, 1e-9);
        Assert.True(bigger.TangentAt(0).AlmostEquals(new Vec2(1, 0), 1e-9));
        Assert.True(bigger.TangentAt(bigger.Length).AlmostEquals(h.Out, 1e-9));
        Assert.True(bigger.PointAt(bigger.Length / 2).AlmostEquals(h.PointAt(20), 1e-9));
    }

    [Fact]
    public void RightTurnAndReversedArc()
    {
        var right = (ArcSeg)Fillet(10, 90).Reversed();
        var h = FilletHandle.Of(right)!;
        Assert.Equal(-1, h.Turn);
        Assert.True(h.Vertex.AlmostEquals(Vec2.Zero, 1e-9));
        Near.Equal(10, h.RadiusAt(right.PointAt(right.Length / 2)), 1e-9);
        var arc = h.Arc(10);
        Assert.True(arc.Start.AlmostEquals(right.Start, 1e-9) && arc.End.AlmostEquals(right.End, 1e-9));
        Near.Equal(right.Sweep, arc.Sweep, 1e-9);
    }

    [Fact]
    public void SnapRoundsToTheStepAndClamps()
    {
        Assert.Equal(12.5, FilletHandle.Snap(12.3, 0.5));
        Assert.Equal(12.0, FilletHandle.Snap(12.2, 0.5));
        Assert.Equal(0.5, FilletHandle.Snap(0.1, 0.5));
        Assert.Equal(30, FilletHandle.Snap(41, 0.5, max: 30));
        Assert.Equal(12.34, FilletHandle.Snap(12.34, 0), 9);
        Assert.Equal(4, FilletHandle.Snap(2, 0.5, min: 4));
    }

    [Fact]
    public void PolylineArcNeedsTangentLinesAndLimitsTheRadius()
    {
        var arc = Fillet(12, 90);
        var before = new Vec2(-50, 0);
        var after = new Vec2(0, 30);
        var h = FilletHandle.OfPolylineArc(before, arc, after)!;

        // Касательные 30 и 50 м при 90° — радиус не больше 30 (запас 1 мм).
        Near.Equal(30 - 1e-3, h.MaxRadius(before, after), 1e-9);

        // Соседняя прямая не по касательной — дуга не скругление, ручки нет.
        Assert.Null(FilletHandle.OfPolylineArc(new Vec2(-50, 5), arc, after));
        Assert.Null(FilletHandle.OfPolylineArc(before, arc, new Vec2(3, 30)));
    }

    [Fact]
    public void JunctionCornerHandleMovesTheCurbArc()
    {
        // Крест 90°, кромки ±7: у каждого угла вершина — пересечение кромок, ручка — середина дуги R 12.
        var t = StreetSnapshotTests.DefaultTemplate();
        var roads = JunctionSnapshotTests.Roads(("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), t), ("b", JunctionSnapshotTests.Line(0, -90, 0, 90), t));
        var junction = new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12);
        var g = JunctionGenerator.Generate(junction, roads);
        var corner = g.Corners.First(c => c.Curb is not null && c.Contains(Math.PI / 4));
        var h = FilletHandle.Of(corner.Curb!)!;
        Assert.True(h.Vertex.AlmostEquals(new Vec2(7, 7), 1e-6));
        Assert.True(h.PointAt(12).AlmostEquals(corner.Curb!.PointAt(corner.Curb.Length / 2), 1e-6));

        // Потянули на R 15 — узел строит этот угол R 15, его середина — там, где ручка.
        var dragged = h.PointAt(15) + (h.Inward.PerpLeft * 0.7);
        var r = FilletHandle.Snap(h.RadiusAt(dragged), 0.5);
        Assert.Equal(15, r);
        var changed = JunctionGenerator.Generate(junction with { CornerRadii = new Dictionary<string, double> { [corner.Key] = r } }, roads);
        var curb = changed.Corners.Single(c => c.Key == corner.Key).Curb!;
        Near.Equal(15, curb.Radius, 1e-6);
        Assert.True(curb.PointAt(curb.Length / 2).AlmostEquals(h.PointAt(15), 1e-6));
        Assert.All(changed.Corners.Where(c => c.Key != corner.Key && c.Curb is not null), c => Near.Equal(12, c.Curb!.Radius, 1e-6));
    }
}
