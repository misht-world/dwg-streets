using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>
/// Заливки — области между линиями. Улица по умолчанию: проезжая часть ±7, газон до ±7,75, велодорожка до ±10,25,
/// тротуар до ±13,25. Площади сходятся с аналитическими: каждая точка залита ровно один раз.
/// </summary>
public class FillsTests
{
    private static double Sum(IEnumerable<Fill> fills, ElementType? type = null) => fills.Where(f => type is null || f.Type == type).Sum(f => f.Area);

    /// <summary>Тип заливки в точке (ровно одна заливка) или <c>null</c> — не залито.</summary>
    private static ElementType? TypeAt(IEnumerable<Fill> fills, double x, double y)
    {
        var p = new Vec2(x, y);
        var at = fills.Where(f => Faces.Contains(Faces.Polygon(f.Outer), p) && !f.Holes.Any(h => Faces.Contains(Faces.Polygon(h), p))).ToList();
        Assert.True(at.Count <= 1, $"({x}; {y}) залита {at.Count} раз");
        return at.Count == 0 ? null : at[0].Type;
    }

    [Fact]
    public void StraightStreetIsFilledElementByElement()
    {
        var roads = new Dictionary<string, JunctionRoad> { ["s"] = new(JunctionSnapshotTests.Line(0, 0, 200, 0), StreetTemplates.NewStreet("s", "s", StreetSnapshotTests.DefaultTemplate())) };
        var (fills, _, _) = FillSnapshotTests.Build(roads, null);
        Assert.Equal(7, fills.Count);
        Near.Equal(2800, Sum(fills, ElementType.Carriageway), 1e-6);
        Near.Equal(300, Sum(fills, ElementType.Green), 1e-6);
        Near.Equal(1000, Sum(fills, ElementType.Bike), 1e-6);
        Near.Equal(1200, Sum(fills, ElementType.Sidewalk), 1e-6);
    }

    [Fact]
    public void CrossFillsAddUpWithoutGapsOrOverlaps()
    {
        var t = StreetSnapshotTests.DefaultTemplate();
        var roads = JunctionSnapshotTests.Roads(("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), t), ("b", JunctionSnapshotTests.Line(0, -90, 0, 90), t));
        var (fills, _, warnings) = FillSnapshotTests.Build(roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12));
        Assert.Empty(warnings);
        var fillet = 1 - (Math.PI / 4);

        // Проезжая часть: две полосы по 14 м минус общий квадрат плюс четыре угла R 12.
        Near.Equal((200 * 14) + (180 * 14) - (14 * 14) + (4 * fillet * 144), Sum(fills, ElementType.Carriageway), 1e-3);

        // Всё вместе: полосы по 26,5 м, углы — по наружной линии тротуара (R 12 − 6,25 = 5,75).
        Near.Equal((200 * 26.5) + (180 * 26.5) - (26.5 * 26.5) + (4 * fillet * 5.75 * 5.75), Sum(fills), 1e-3);
    }

    [Fact]
    public void CrossingsSideBySideKeepEverythingFilled()
    {
        // Улица 200 × 26,5 и полосы за ней по 8,75 м с обеих сторон: внахлёст 28,5–33,5, 68–72, 72,3–74,8, 108–114,5.
        var (fills, _, warnings) = FillSnapshotTests.Build(FillSnapshotTests.SideBySide(), null);
        Assert.Empty(warnings);
        // Улица и полосы за ней — целиком; сверху — сопряжения за краем тротуара (фаски переходов 1 × 1 м: 8 × 0,5 м²,
        // скругления велопереездов R 4 — сотые доли м²).
        var core = (200 * 26.5) + ((5 + 4 + 2.5 + 6.5) * 8.75 * 2);
        Assert.InRange(Sum(fills), core + 4, core + 4.5);
        foreach (var y in new[] { 1.0, -1.0 })
        {
            foreach (var x in new[] { 15.0, 50, 90, 150 })
            {
                Assert.Equal(ElementType.Sidewalk, TypeAt(fills, x, y * 11.75));
                Assert.Equal(ElementType.Bike, TypeAt(fills, x, y * 9));
            }

            Assert.Equal(ElementType.Sidewalk, TypeAt(fills, 31, y * 18));
            Assert.Equal(ElementType.Sidewalk, TypeAt(fills, 70, y * 18));
            Assert.Null(TypeAt(fills, 72.15, y * 18));
            Assert.Equal(ElementType.Bike, TypeAt(fills, 73.55, y * 18));
            Assert.Equal(ElementType.Sidewalk, TypeAt(fills, 110, y * 18));
            Assert.Equal(ElementType.Bike, TypeAt(fills, 113.25, y * 18));
        }
    }

    [Fact]
    public void CrossingsConvergingOnACurveStaySeparate()
    {
        // Внутренняя сторона — слева (центр дуги (60; 60)). Кромки перехода и велопереезда пересекаются в 16,7 м от оси.
        var roads = FillSnapshotTests.OnACurve();
        var (fills, _, _) = FillSnapshotTests.Build(roads, null);
        var axis = roads["c"].Axis;
        Vec2 At(double s, double offset) => axis.PointAt(s) + (axis.TangentAt(s).PerpLeft * offset);
        var mid = 60 + (60 * Math.PI / 4);
        foreach (var offset in new[] { 1.0, -1.0 })
        {
            var (bike, walk) = (At(20, offset * 9), At(20, offset * 11.75));
            Assert.Equal(ElementType.Bike, TypeAt(fills, bike.X, bike.Y));
            Assert.Equal(ElementType.Sidewalk, TypeAt(fills, walk.X, walk.Y));
        }

        var (beforeCross, overlap, bikeEnd) = (At(mid, 15), At(mid + 4.5, 20), At(mid + 4.5, -20));
        Assert.Equal(ElementType.Sidewalk, TypeAt(fills, beforeCross.X, beforeCross.Y));
        Assert.Equal(ElementType.Bike, TypeAt(fills, overlap.X, overlap.Y));
        Assert.Equal(ElementType.Bike, TypeAt(fills, bikeEnd.X, bikeEnd.Y));
    }

    [Fact]
    public void BikeCrossingInTheRadiusZoneKeepsTheArmFilled()
    {
        var (roads, junction) = FillSnapshotTests.AtTheRadius();
        var (fills, _, warnings) = FillSnapshotTests.Build(roads, junction);
        Assert.Equal(3, warnings.Count(w => w.Contains("зону закругления")));
        foreach (var k in new[] { 1.0, -1.0 })
        {
            Assert.Equal(ElementType.Bike, TypeAt(fills, k * 60, 9));
            Assert.Equal(ElementType.Sidewalk, TypeAt(fills, k * 60, 11.75));
            Assert.Equal(ElementType.Bike, TypeAt(fills, k * 60, -9));
            Assert.Equal(ElementType.Sidewalk, TypeAt(fills, k * 60, -11.75));
            Assert.Equal(ElementType.Bike, TypeAt(fills, k * 9, -60));
            Assert.Equal(ElementType.Sidewalk, TypeAt(fills, k * 11.75, -60));
            Assert.Equal(ElementType.Bike, TypeAt(fills, k * 20, 18));
            Assert.Equal(ElementType.Sidewalk, TypeAt(fills, k * 22.5, 18));
        }
    }

    [Fact]
    public void BikeCrossingOnTheArcCutsTheJunctionRing()
    {
        // Переезды по 2,5 м на x = −19,25 и y = −19,25 заходят на 1 м в закругление R 12 (начало дуг — ±19).
        var (roads, junction) = FillSnapshotTests.AtTheRadius();
        var (fills, curves, _) = FillSnapshotTests.Build(roads, junction);

        // Под переездом — велодорожка, не кольцо тротуара узла; угол квартала за тротуаром не залит.
        Assert.Equal(ElementType.Bike, TypeAt(fills, -18.5, -11.8));
        Assert.Equal(ElementType.Bike, TypeAt(fills, -11.8, -18.5));
        Assert.Null(TypeAt(fills, -16, -16));
        Assert.Equal(ElementType.Sidewalk, TypeAt(fills, -13, -13));

        // Дуги узла (кроме бортового камня) под переездом убраны, сопряжения по дугам — есть.
        var ring = curves.Where(c => c.Role == RoadGenerator.Roles.Corner && c.Layer != OutputLayer.Carriageway).ToList();
        Assert.DoesNotContain(ring, c => c.Path.Segments.Any(s => (s.Start.X < -18.01 && s.Start.Y < -5) || (s.End.X < -18.01 && s.End.Y < -5)));
        Assert.Equal(4, curves.Count(c => c.Role == RoadGenerator.Roles.CrossJoin && c.Path.Bounds.MaxX < 0));
    }

    [Fact]
    public void TurnFillsTheOuterCornerByExtendedLines()
    {
        // «2 полосы»: кромка ±3,5, газон до ±5,5, тротуар до ±7,75. Внешний угол — квадрат 7,75 × 7,75 продлением линий.
        var t = SampleTemplates.TwoLane();
        var roads = JunctionSnapshotTests.Roads(("a", JunctionSnapshotTests.Line(-90, 0, 0, 0), t), ("b", JunctionSnapshotTests.Line(0, 0, 0, 80), t));
        var (fills, _, _) = FillSnapshotTests.Build(roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 10));
        var fillet = 1 - (Math.PI / 4);
        Near.Equal((90 * 15.5) + (80 * 15.5) + (fillet * 5.75 * 5.75), Sum(fills), 1e-3);
        Near.Equal((90 * 7) + (80 * 7) + (fillet * 100), Sum(fills, ElementType.Carriageway), 1e-3);
    }
}
