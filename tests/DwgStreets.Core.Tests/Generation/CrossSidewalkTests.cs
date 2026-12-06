using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;
using DwgStreets.Core.Tests.Debug;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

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

        // Скругление R 4 не помещается ни в газон 0,75 м, ни в тротуар 3 м — прямые углы.
        Assert.DoesNotContain(g.Curves, c => c.Role == RoadGenerator.Roles.CrossCorner);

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
        var again = ElementAxes.ApplyEdits(Straight, with, new Dictionary<string, Path2> { [e.Id] = axis }, new List<string>());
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
        Assert.Equal(4, chamfers.Count);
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
        // газоном — фасок нет.
        Assert.DoesNotContain(g.Curves, c => c.Role == RoadGenerator.Roles.Chamfer);
        var bikeLines = g.Curves.Where(c => c.Layer == OutputLayer.Bike && c.Role is RoadGenerator.Roles.Edge or RoadGenerator.Roles.BikeCenter
                                            && Math.Min(c.Path.Start.X, c.Path.End.X) < 100 && Math.Max(c.Path.Start.X, c.Path.End.X) > 100).ToList();
        Assert.Equal(6, bikeLines.Count); // две кромки и осевая × 2 стороны
    }

    private sealed class TupleNear : IEqualityComparer<(double, double)>
    {
        public bool Equals((double, double) x, (double, double) y) => Math.Abs(x.Item1 - y.Item1) < 1e-9 && Math.Abs(x.Item2 - y.Item2) < 1e-9;

        public int GetHashCode((double, double) obj) => 0;
    }
}
