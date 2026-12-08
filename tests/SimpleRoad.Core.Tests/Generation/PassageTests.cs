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
/// Примыкания проездов. Улица по умолчанию по оси X (0…200): кромка ±7, газон до ±7,75, велодорожка до ±10,25,
/// тротуар до ±13,25. Проезд 6 м + тротуары 2 м (кромки ±3, тротуары до ±5).
/// </summary>
public class PassageTests
{
    private static Dictionary<string, JunctionRoad> Roads(double x1, double y1, double x2, double y2, double radius = Street.DefaultJoinRadius) =>
        PassageSnapshotTests.Roads(JunctionSnapshotTests.Line(x1, y1, x2, y2), radius);

    private static List<AdjoiningGeometry> Generate(Dictionary<string, JunctionRoad> roads, List<Issue>? warnings = null) =>
        Adjoinings.Generate(roads, new List<Junction>(), warnings ?? new List<Issue>());

    [Fact]
    public void EndOnTheAxisOrAtTheCurbAdjoins()
    {
        Assert.Equal(new Adjoining("p", false, "s"), Assert.Single(Adjoinings.Find(Roads(100, 0, 100, 60), new List<Junction>())));
        Assert.Equal(new Adjoining("p", true, "s"), Assert.Single(Adjoinings.Find(Roads(100, 60, 100, 6.9), new List<Junction>())));
        Assert.Equal(new Adjoining("p", true, "s"), Assert.Single(Adjoinings.Find(Roads(100, -60, 100, -13), new List<Junction>())));
    }

    [Fact]
    public void EndOutsideTheStreetDoesNotAdjoin() =>
        Assert.Empty(Adjoinings.Find(Roads(100, 14, 100, 60), new List<Junction>()));

    [Fact]
    public void JunctionWins() =>
        Assert.Empty(Adjoinings.Find(Roads(100, 0, 100, 60), new List<Junction> { new("j", new Vec2(100, 0), new[] { "s", "p" }, 12) }));

    [Fact]
    public void OnlyPassagesAdjoin()
    {
        var roads = Roads(100, 0, 100, 60);
        roads["p"] = roads["p"] with { Street = roads["p"].Street with { IsPassage = false } };
        Assert.Empty(Adjoinings.Find(roads, new List<Junction>()));
    }

    [Fact]
    public void BothEndsAdjoinTheirStreets()
    {
        var roads = Roads(100, 0, 100, 80);
        roads["b"] = new(JunctionSnapshotTests.Line(0, 80, 200, 80), StreetTemplates.NewStreet("b", "b", SampleTemplates.TwoLane()));
        Assert.Equal(new[] { new Adjoining("p", false, "s"), new Adjoining("p", true, "b") }, Adjoinings.Find(roads, new List<Junction>()));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(10)]
    public void CornersTouchTheCurbAndThePassageEdges(double r)
    {
        var warnings = new List<Issue>();
        var mouth = Assert.Single(Generate(Roads(100, 0, 100, 60, r), warnings));
        Assert.Empty(warnings);
        Assert.Equal(Side.Left, mouth.Side);
        Near.Equal(100, mouth.S, 1e-6);
        foreach (var (side, k) in mouth.Sides.Zip(new[] { -1, 1 }, (p, k) => (p, k)))
        {
            var arc = Assert.IsType<ArcSeg>(side.Segments[0]);
            Near.Equal(r, arc.Radius, 1e-6);
            var x = 100 + (k * (3 + r));
            Near.Equal(new Vec2(x, 7 + r), arc.Center, 1e-6);
            Near.Equal(new Vec2(x, 7), arc.Start, 1e-6);
            Near.Equal(new Vec2(100 + (k * 3), 7 + r), arc.End, 1e-6);
        }
    }

    [Fact]
    public void CurbStaysWholeAndSidewalkAndBikeAreDashedAcross()
    {
        var roads = Roads(100, 0, 100, 60);
        var mouth = Assert.Single(Generate(roads));
        var g = RoadGenerator.Generate(roads["s"].Axis, roads["s"].Street, mouths: new[] { mouth });
        var curb = g.Curves.Where(c => c.Layer == OutputLayer.Carriageway && c.Role == RoadGenerator.Roles.Edge && c.Path.Start.Y > 0).ToList();
        Near.Equal(200, Assert.Single(curb).Path.Length, 1e-6);

        // Газон, велодорожка, тротуар: линии прерываются, через проезд — пунктир у тротуара и велодорожки.
        foreach (var y in new[] { 7.75, 10.25, 13.25 })
        {
            Assert.DoesNotContain(g.Curves, c => c.Layer != OutputLayer.Crossing && Fills.IsBoundary(c) && OnLine(c.Path, new Vec2(100, y)));
        }

        Assert.Contains(g.Curves, c => c.Layer == OutputLayer.Crossing && OnLine(c.Path, new Vec2(100, 10.25)));
        Assert.Contains(g.Curves, c => c.Layer == OutputLayer.Crossing && OnLine(c.Path, new Vec2(100, 7.75)));
        Assert.Equal(2, g.Curves.Count(c => c.Role == RoadGenerator.Roles.Corner));
    }

    [Fact]
    public void PassageEndsAtTheStreetWithoutACap()
    {
        var roads = Roads(100, 0, 100, 60);
        var mouth = Assert.Single(Generate(roads));
        var g = RoadGenerator.Generate(roads["p"].Axis, roads["p"].Street);
        var trimmed = mouth.TrimPassage(g.Curves);
        Assert.All(trimmed, c => Assert.True(c.Path.Bounds.MinY >= 13.25 - 1e-6, $"{c.Layer} {c.Role} заходит в улицу"));
        Assert.Equal(5, trimmed.Count(c => c.Path.Bounds.MinY <= 13.25 + 1e-6));
    }

    [Fact]
    public void FillsAddUpWithoutGapsOrOverlaps()
    {
        var (fills, _, warnings) = PassageSnapshotTests.Build(Roads(100, 0, 100, 60));
        Assert.Empty(warnings);

        // Улица 200 × 26,5 и проезд 10 м от наружной линии улицы (13,25) до 60.
        Near.Equal((200 * 26.5) + (10 * 46.75), fills.Sum(f => f.Area), 1e-3);

        // Проезжая часть: улица, устье 6 × 6,25 с двумя углами R 6, проезд.
        var corner = 36 * (1 - (Math.PI / 4));
        Near.Equal((200 * 14) + (6 * 6.25) + (2 * corner) + (6 * 46.75), fills.Where(f => f.Type == ElementType.Carriageway).Sum(f => f.Area), 1e-3);

        Assert.Equal(ElementType.Carriageway, TypeAt(fills, 100, 9));
        Assert.Equal(ElementType.Carriageway, TypeAt(fills, 100, 20));
        Assert.Equal(ElementType.Sidewalk, TypeAt(fills, 96, 20));
        Assert.Equal(ElementType.Bike, TypeAt(fills, 80, 9));
        Assert.Equal(ElementType.Sidewalk, TypeAt(fills, 80, 12));
    }

    [Fact]
    public void RadiusThatDoesNotFitWarns()
    {
        // Улица 2 полосы: кромка ±3,5, газон до ±5,5, тротуар до ±7,75; проезд к ней под острым углом с R 200.
        var roads = new Dictionary<string, JunctionRoad>
        {
            ["s"] = new(JunctionSnapshotTests.Line(0, 0, 200, 0), StreetTemplates.NewStreet("s", "s", SampleTemplates.TwoLane())),
            ["p"] = new(JunctionSnapshotTests.Line(100, 0, 100, 60), PassageSnapshotTests.PassageStreet("p", 200)),
        };
        var warnings = new List<Issue>();
        var mouth = Assert.Single(Generate(roads, warnings));
        Assert.Contains(warnings, w => w.Contains("не вписывается"));
        Assert.All(mouth.Sides, s => Assert.IsType<LineSeg>(s.Segments[0]));
    }

    [Fact]
    public void IssueWithoutItsOwnPlaceSitsAtThePassageEnd()
    {
        // Ось проезда целиком внутри улицы — оба конца примыкают и не строятся; маркер у своего конца оси.
        var warnings = new List<Issue>();
        Generate(Roads(100, 2, 100, 10), warnings);
        var places = warnings.Where(x => x.Contains("целиком внутри")).Select(x => x.Place(null)!.Value).OrderBy(p => p.Y);
        Assert.Equal(new[] { new Vec2(100, 2), new Vec2(100, 10) }, places);
    }

    private static bool OnLine(Path2 path, Vec2 p) => path.PointAt(path.ClosestParameter(p)).DistanceTo(p) <= 1e-3;

    private static ElementType? TypeAt(IEnumerable<Fill> fills, double x, double y)
    {
        var p = new Vec2(x, y);
        var at = fills.Where(f => Faces.Contains(Faces.Polygon(f.Outer), p) && !f.Holes.Any(h => Faces.Contains(Faces.Polygon(h), p))).ToList();
        Assert.True(at.Count <= 1, $"({x}; {y}) залита {at.Count} раз");
        return at.Count == 0 ? null : at[0].Type;
    }
}
