using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>Поперечный тротуар (этап 4): режет газон, через проезжую часть — переход пунктиром, фаски 1 м.</summary>
public class CrossSidewalkTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    internal static ElementTemplate CrossSidewalk() =>
        ElementTemplate.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "elements", "cross_sidewalk.json")));

    internal static ElementTemplate BikeCrossing() =>
        ElementTemplate.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "elements", "bike_crossing.json")));

    /// <summary>Проезжая часть 3,5, газон 6, тротуар 3 — с каждой стороны.</summary>
    internal static RoadTemplate WideGreen() => new("t", "t", new[]
    {
        TemplateElement.Carriageway(new Lane(3.5)),
        TemplateElement.Of(ElementType.Green, 6),
        TemplateElement.Of(ElementType.Sidewalk, 3),
    });

    private static bool Near(Vec2 a, Vec2 b, double tol = 1e-6) => a.DistanceTo(b) <= tol;

    [Fact]
    public void BikeCrossingDefaultsAreFromSpec()
    {
        var t = BikeCrossing();
        Assert.Equal((AttachKind.BikeCrossing, 2.5, 4.0), (t.Kind, t.Width, t.CornerRadius));
    }

    [Fact]
    public void BikeCrossingJoinsTheBikeLaneCutsTheSidewalkDashesOverRoadAndBreaksMarkings()
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        var (with, e) = ElementEdits.Add(Straight, street, BikeCrossing(), new Vec2(100, -20), new Vec2(100, 20));
        Assert.Equal((AttachKind.BikeCrossing, ElementType.Bike), (e.Attach, e.Type));
        var json = StreetSerializer.Deserialize(StreetSerializer.Serialize(with)).Elements.Single(x => x.Id == e.Id);
        Assert.Equal(e.Cross, json.Cross);
        Assert.Equal(AttachKind.BikeCrossing, json.Attach);

        var g = RoadGenerator.Generate(Straight, with);
        Assert.Empty(g.Warnings);

        // У тротуара скругление R 4 помещается: переезд уходит за улицу, дуга пересекает край тротуара (пользователь,
        // 2026-12-08: в первую очередь радиус). В газон 0,75 м у проезжей части — нет: фаска до бордюра × 4 м.
        var corners = g.Curves.Where(c => c.Role == RoadGenerator.Roles.CrossCorner).ToList();
        Assert.Equal(8, corners.Count);
        var atCurb = corners.Where(c => Math.Abs(new[] { Math.Abs(c.Path.Start.Y), Math.Abs(c.Path.End.Y) }.Min() - edge) < 1e-6).ToList();
        Assert.Equal(4, atCurb.Count);
        Assert.All(atCurb, c => Assert.Equal(Math.Sqrt((0.75 * 0.75) + 16), Assert.IsType<LineSeg>(Assert.Single(c.Path.Segments)).Length, 6));
        Assert.All(corners.Except(atCurb), c => Assert.Equal(4, Assert.IsType<ArcSeg>(Assert.Single(c.Path.Segments)).Radius, 6));

        // Край тротуара (на 1 м ближе конца дуги) обрезан по дуге: центр в 4 м от кромки переезда и линии велодорожки.
        var outer = edge + 0.75 + 2.5 + 3;
        var cut = Math.Sqrt(16 - 1);
        var ends = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Edge && Math.Abs(Math.Abs(c.Path.Start.Y) - outer) < 1e-6)
            .SelectMany(c => new[] { c.Path.Start.X, c.Path.End.X }).Where(x => x > 90 && x < 110).OrderBy(x => x).ToList();
        Assert.Equal(new[] { 94.75 + cut, 94.75 + cut, 105.25 - cut, 105.25 - cut }, ends, new DoubleNear());

        // Велопереезд режет тротуар: границы тротуара через него не проходят.
        Assert.DoesNotContain(g.Curves, c => c.Layer == OutputLayer.Sidewalk && c.Role == RoadGenerator.Roles.Edge
                                             && Math.Min(c.Path.Start.X, c.Path.End.X) < 100 && Math.Max(c.Path.Start.X, c.Path.End.X) > 100);

        // Пунктир — только через проезжую часть; тротуар велопереезд режет.
        var dashes = g.Curves.Where(c => c.Layer == OutputLayer.Crossing).ToList();
        Assert.Equal(2, dashes.Count);
        Assert.All(dashes, d => Assert.Equal(2 * edge, d.Path.Length, 6));

        // Кромки велопереезда в газоне — на слое велодорожки; разметка и осевые велодорожек прерваны.
        Assert.Contains(g.Curves, c => c.Role == RoadGenerator.Roles.BikeCrossing && c.Layer == OutputLayer.Bike);
        foreach (var c in g.Curves.Where(c => c.Role is RoadGenerator.Roles.CenterLine or RoadGenerator.Roles.LaneDivider or RoadGenerator.Roles.BikeCenter))
        {
            var (a, b) = (Math.Min(c.Path.Start.X, c.Path.End.X), Math.Max(c.Path.Start.X, c.Path.End.X));
            Assert.False(a < 100 && b > 100, $"{c.Role} на {c.Path.Start.Y:0.##} проходит через велопереезд");
        }

        Assert.Contains(g.Strips, x => x.Index == -1 && x.Type == ElementType.Bike);
    }

    [Fact]
    public void BikeCrossingRoundsWhereTheRadiusFitsAndChamfersOnlyWhereItDoesNot()
    {
        // Тротуары отодвинуты на 5 м: между велодорожкой и тротуаром газон 5 м — скругление R 4 помещается
        // (пользователь, 2026-12-08: в первую очередь — радиус). У проезжей части газон 0,75 м — фаска.
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        foreach (var walk in street.Elements.Where(x => x.Type == ElementType.Sidewalk).ToList())
        {
            var axis = ElementAxes.Build(Straight, street, walk)!;
            var o = axis.Start.Y + (Math.Sign(axis.Start.Y) * 5);
            var moved = new Path2(new Segment[] { new LineSeg(new Vec2(0, o), new Vec2(Straight.Length, o)) });
            street = ElementAxes.WithProfile(street, walk.Id, ElementAxes.ProfileFrom(Straight, street, walk, moved));
        }

        var with = ElementEdits.Add(Straight, street, BikeCrossing(), new Vec2(100, -25), new Vec2(100, 25)).Street;
        var corners = RoadGenerator.Generate(Straight, with).Curves.Where(c => c.Role == RoadGenerator.Roles.CrossCorner).ToList();
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        bool AtCurb(OutputCurve c) => Math.Abs(new[] { Math.Abs(c.Path.Start.Y), Math.Abs(c.Path.End.Y) }.Min() - edge) < 1e-6;

        Assert.Equal(8, corners.Count);
        Assert.All(corners.Where(AtCurb), c => Assert.IsType<LineSeg>(Assert.Single(c.Path.Segments)));
        Assert.Equal(4, corners.Count(c => !AtCurb(c)));
        Assert.All(corners.Where(c => !AtCurb(c)), c => Assert.Equal(4, Assert.IsType<ArcSeg>(Assert.Single(c.Path.Segments)).Radius, 6));
    }

    [Fact]
    public void BikeCrossingNextToACrossingChamfersOverIt()
    {
        // Переход 4 м на 70 м (до 72), велопереезд 2,5 м на 73,55 (с 72,3): фаски велопереезда в полный размер, со стороны
        // перехода — по нему (пользователь, 2026-12-08: не уменьшать, сопряжение идёт по переходу).
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        street = ElementEdits.Add(Straight, street, CrossSidewalk() with { Width = 4 }, new Vec2(70, -25), new Vec2(70, 25)).Street;
        street = ElementEdits.Add(Straight, street, BikeCrossing(), new Vec2(73.55, -25), new Vec2(73.55, 25)).Street;
        var corners = RoadGenerator.Generate(Straight, street).Curves.Where(c => c.Role == RoadGenerator.Roles.CrossCorner).ToList();
        Assert.Equal(8, corners.Count);
        Assert.Equal(4, corners.Count(c => Math.Abs(Math.Min(c.Path.Start.X, c.Path.End.X) - (72.3 - 4)) < 1e-6));
        Assert.Equal(4, corners.Count(c => Math.Abs(Math.Max(c.Path.Start.X, c.Path.End.X) - (74.8 + 4)) < 1e-6));
    }

    [Fact]
    public void BikeCrossingNearTheRadiusJoinsAlongTheJunctionArc()
    {
        var template = StreetSnapshotTests.DefaultTemplate();
        var end = StreetTemplates.EdgeOf(template, Side.Left) + 12;
        (JunctionGeometry J, List<OutputCurve> Joins) Build(double shift)
        {
            var roads = JunctionSnapshotTests.Roads(("a", JunctionSnapshotTests.Line(-90, 0, 90, 0), template), ("b", JunctionSnapshotTests.Line(0, -90, 0, 90), template));
            var a = roads["a"];
            var x = end + shift;
            roads["a"] = a with { Street = ElementEdits.Add(a.Axis, a.Street, BikeCrossing(), new Vec2(x, -25), new Vec2(x, 25)).Street };
            var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12), roads);
            var g = RoadGenerator.Generate(roads["a"].Axis, roads["a"].Street, junctions: new[] { JunctionArms.Of(j, "a") });
            return (j, g.Curves.Where(c => c.Role == RoadGenerator.Roles.CrossJoin).ToList());
        }

        // 1,25 м за концом радиуса: со стороны узла сопряжения (у газона и у тротуара, с обеих сторон улицы) уходят
        // на дуги узла, дуги укорочены до их концов.
        var (near, joins) = Build(1.25);
        Assert.Equal(4, joins.Count);
        var arcs = near.Curves.Where(c => c.Role == RoadGenerator.Roles.Corner && c.Layer == OutputLayer.Bike).ToList();
        foreach (var join in joins)
        {
            var onArc = new[] { join.Path.Start, join.Path.End }.Single(p => p.X < end);
            Assert.Contains(near.CornerCurves, c => c.Path.PointAt(c.Path.ClosestParameter(onArc)).DistanceTo(onArc) < 1e-6);
            Assert.Contains(arcs, c => c.Path.Start.DistanceTo(onArc) < 1e-6 || c.Path.End.DistanceTo(onArc) < 1e-6);
        }

        Assert.True(arcs.Sum(c => c.Path.Length) < near.CornerCurves.Where(c => c.Role == RoadGenerator.Roles.Corner && c.Layer == OutputLayer.Bike).Sum(c => c.Path.Length) - 1);

        // 6 м — сопряжение помещается на улице, дуги узла целые.
        var (far, none) = Build(6);
        Assert.Empty(none);
        Assert.Equal(far.CornerCurves.Count, far.Curves.Count);
    }

    [Fact]
    public void CrossingInsideTheJunctionRadiusIsReported()
    {
        var roads = JunctionSnapshotTests.Roads(
            ("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), SampleTemplates.TwoLane()),
            ("b", JunctionSnapshotTests.Line(0, -100, 0, 100), SampleTemplates.TwoLane()));
        var a = roads["a"];
        roads["a"] = a with { Street = ElementEdits.Add(a.Axis, a.Street, CrossSidewalk(), new Vec2(12, -15), new Vec2(12, 15)).Street };
        var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12), roads);
        Assert.Contains(j.Warnings, w => w.Contains("зону закругления"));

        roads["a"] = a with { Street = ElementEdits.Add(a.Axis, a.Street, CrossSidewalk(), new Vec2(20, -15), new Vec2(20, 15)).Street };
        Assert.DoesNotContain(JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12), roads).Warnings, w => w.Contains("зону закругления"));
    }

    [Fact]
    public void DefaultsFromSpec()
    {
        var t = CrossSidewalk();
        Assert.Equal((AttachKind.CrossSidewalk, 3.0, 1.0), (t.Kind, t.Width, t.Cut));
    }

    [Fact]
    public void PlacedByTwoPointsAndRoundTrips()
    {
        Assert.Equal((100.0, 90.0, -20.0, 20.0), CrossSidewalks.Place(Straight, new Vec2(100, 20), new Vec2(100, -20)));
        var (s, angle, start, end) = CrossSidewalks.Place(Straight, new Vec2(90, -10), new Vec2(110, 10));
        Assert.Equal((100.0, 45.0), (Math.Round(s, 9), Math.Round(angle, 9)));
        Assert.Equal((-Math.Sqrt(200), Math.Sqrt(200)), (Math.Round(start, 9), Math.Round(end, 9)), new TupleNear());
        Assert.Throws<GeometryException>(() => CrossSidewalks.Place(Straight, new Vec2(10, 5), new Vec2(60, 5)));

        var street = StreetTemplates.NewStreet("s", "", WideGreen());
        var (with, e) = ElementEdits.Add(Straight, street, CrossSidewalk(), new Vec2(100, -20), new Vec2(100, 20));
        Assert.True(e.IsCross);
        var axis = ElementAxes.Build(Straight, with, e)!;
        Assert.True(Near(new Vec2(100, -20), axis.Start) && Near(new Vec2(100, 20), axis.End));
        var again = ElementAxes.ApplyEdits(Straight, with, new Dictionary<string, Path2> { [e.Id] = axis }, new List<Issue>());
        Assert.Equal(e.Cross, again.Elements.Single(x => x.Id == e.Id).Cross);

        var json = StreetSerializer.Deserialize(StreetSerializer.Serialize(with)).Elements.Single(x => x.Id == e.Id);
        Assert.Equal(e.Cross, json.Cross);
    }

    [Fact]
    public void CutsGreenDashesCarriagewayAndChamfersAtSidewalk()
    {
        var street = StreetTemplates.NewStreet("s", "", WideGreen());
        street = ElementEdits.Add(Straight, street, CrossSidewalk(), new Vec2(100, -20), new Vec2(100, 20)).Street;
        var g = RoadGenerator.Generate(Straight, street);
        Assert.Empty(g.Warnings);

        // Кромки проезжей части целые.
        Assert.Equal(2, g.Curves.Count(c => c.Layer == OutputLayer.Carriageway && c.Role == RoadGenerator.Roles.Edge
                                             && Near(c.Path.Start, new Vec2(0, c.Path.Start.Y)) && Near(c.Path.End, new Vec2(200, c.Path.Start.Y))));

        // Переход: контур пунктиром через проезжую часть (2 линии, −3,5…3,5).
        var dashes = g.Curves.Where(c => c.Layer == OutputLayer.Crossing).ToList();
        Assert.Equal(2, dashes.Count);
        Assert.All(dashes, d => Assert.Equal(7, d.Path.Length, 6));

        // В газоне — кромки тротуара от проезжей части до фаски (6 − 1 м), фаски 1 × 1 у продольного тротуара.
        var edges = g.Curves.Where(c => c.Role == RoadGenerator.Roles.CrossSidewalk).ToList();
        Assert.Equal(8, edges.Count); // 2 кромки × (газон слева, газон справа, за улицей слева, за улицей справа)
        Assert.Equal(4, edges.Count(c => Math.Abs(c.Path.Length - 5) < 1e-6));
        var chamfers = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Chamfer).ToList();
        Assert.Equal(8, chamfers.Count); // у газона и у края тротуара (переход уходит за улицу)
        Assert.All(chamfers, c => Assert.Equal(Math.Sqrt(2), c.Path.Length, 6));
        Assert.Contains(chamfers, c => Near(c.Path.Start, new Vec2(98.5, -8.5)) && Near(c.Path.End, new Vec2(97.5, -9.5)));

        // Граница газон|тротуар разрезана с запасом под фаски: 97,5…102,5.
        Assert.DoesNotContain(g.Curves, c => c.Layer is OutputLayer.Green or OutputLayer.Sidewalk && c.Role == RoadGenerator.Roles.Edge
                                             && Math.Abs(Math.Abs(c.Path.Start.Y) - 9.5) < 1e-6
                                             && Math.Min(c.Path.Start.X, c.Path.End.X) < 102.5 - 1e-6 && Math.Max(c.Path.Start.X, c.Path.End.X) > 97.5 + 1e-6);
    }

    [Fact]
    public void OnTheDefaultStreetTheCrossingAdjoinsTheBikeLaneWhichStaysWhole()
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        street = ElementEdits.Add(Straight, street, CrossSidewalk(), new Vec2(100, -20), new Vec2(100, 20)).Street;
        var g = RoadGenerator.Generate(Straight, street);
        Assert.Empty(g.Warnings);

        // Пунктир — только через проезжую часть (по одному на кромку); кромки перехода в газоне — до борта.
        var dashes = g.Curves.Where(c => c.Layer == OutputLayer.Crossing).ToList();
        Assert.Equal(2, dashes.Count);
        Assert.All(dashes, d => Assert.Equal(2 * edge, d.Path.Length, 6));
        foreach (var x in new[] { 98.5, 101.5 })
        {
            Assert.Contains(g.Curves, c => c.Role == RoadGenerator.Roles.CrossSidewalk && (Near(c.Path.Start, new Vec2(x, -edge)) || Near(c.Path.End, new Vec2(x, -edge))));
        }

        // Велодорожка — целая лента под переходом (кромки и осевая), переход примыкает к ней; тротуар не граничит с
        // газоном — фаски только у края тротуара, где переход уходит за улицу (пользователь, 2026-12-08).
        var outer = StreetTemplates.EdgeOf(street.Template, Side.Right) + 0.75 + 2.5 + 3;
        var chamfers = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Chamfer).ToList();
        Assert.Equal(4, chamfers.Count);
        Assert.All(chamfers, c => Assert.Equal(outer, new[] { Math.Abs(c.Path.Start.Y), Math.Abs(c.Path.End.Y) }.Min(), 6));
        var bikeLines = g.Curves.Where(c => ((c.Layer == OutputLayer.Bike && c.Role == RoadGenerator.Roles.Edge) || c.Role == RoadGenerator.Roles.BikeCenter)
                                            && Math.Min(c.Path.Start.X, c.Path.End.X) < 100 && Math.Max(c.Path.Start.X, c.Path.End.X) > 100).ToList();
        Assert.Equal(6, bikeLines.Count); // две кромки и осевая × 2 стороны
    }

    private sealed class DoubleNear : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) < 1e-6;

        public int GetHashCode(double obj) => 0;
    }

    private sealed class TupleNear : IEqualityComparer<(double, double)>
    {
        public bool Equals((double, double) x, (double, double) y) => Math.Abs(x.Item1 - y.Item1) < 1e-9 && Math.Abs(x.Item2 - y.Item2) < 1e-9;

        public int GetHashCode((double, double) obj) => 0;
    }
}
