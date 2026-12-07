using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>
/// Узлы. Шаблон «2 полосы»: кромка проезжей части ±3.5, газон до ±5.5, тротуар до ±7.75.
/// </summary>
public class JunctionTests
{
    private static Dictionary<string, JunctionRoad> Cross() => JunctionSnapshotTests.Roads(
        ("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), SampleTemplates.TwoLane()),
        ("b", JunctionSnapshotTests.Line(0, -100, 0, 100), SampleTemplates.TwoLane()));

    private static Dictionary<string, JunctionRoad> Tee() => JunctionSnapshotTests.Roads(
        ("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), SampleTemplates.TwoLane()),
        ("b", JunctionSnapshotTests.Line(0, 100, 0, 0), SampleTemplates.TwoLane()));

    private static IReadOnlyList<OutputCurve> Trimmed(Dictionary<string, JunctionRoad> roads, string id, JunctionGeometry j) =>
        JunctionGeometry.TrimRoad(id, RoadGenerator.Generate(roads[id].Axis, roads[id].Street).Curves, new[] { j });

    private static OutputCurve[] AtY(IEnumerable<OutputCurve> curves, double y, string role = RoadGenerator.Roles.Edge) =>
        curves.Where(c => c.Role == role && Tolerance.AreEqual(c.Path.Start.Y, y) && Tolerance.AreEqual(c.Path.End.Y, y))
            .OrderBy(c => c.Path.Start.X).ToArray();

    [Fact]
    public void CrossHasFourCurbFilletsTangentToEdges()
    {
        var j = JunctionGenerator.Generate(new Junction("j", new Vec2(1, 1), new[] { "a", "b" }, 10), Cross());
        Assert.Empty(j.Warnings);
        Near.Equal(Vec2.Zero, j.Point);
        Assert.Equal(4, j.Corners.Count);
        foreach (var corner in j.Corners)
        {
            var arc = Assert.IsType<ArcSeg>(corner.Curb);
            Near.Equal(10, arc.Radius);
            Near.Equal(13.5, System.Math.Abs(arc.Center.X));
            Near.Equal(13.5, System.Math.Abs(arc.Center.Y));
            Near.Equal(System.Math.PI / 2, System.Math.Abs(arc.Sweep));
        }

        Assert.Equal(new[] { "0+", "0-", "1+", "1-" }, j.Corners.Select(c => c.Key).OrderBy(k => k));
    }

    [Fact]
    public void SidewalkArcsAreConcentric()
    {
        var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 10), Cross());
        var arcs = j.Curves.Where(c => c.Role == RoadGenerator.Roles.Corner).Select(c => (ArcSeg)c.Path.Segments[0])
            .Where(a => a.Center.X > 0 && a.Center.Y > 0).OrderBy(a => a.Radius).ToArray();
        Assert.Equal(new[] { 5.75, 8, 10 }, arcs.Select(a => System.Math.Round(a.Radius, 6)));
        Assert.All(arcs, a => Near.Equal(new Vec2(13.5, 13.5), a.Center));
    }

    [Fact]
    public void BranchLinesEndAtTangentPoints()
    {
        var roads = Cross();
        var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 10), roads);
        var a = Trimmed(roads, "a", j);
        foreach (var y in new[] { 3.5, -3.5, 5.5, 7.75 })
        {
            var edge = AtY(a, y);
            Assert.Equal(2, edge.Length);
            Near.Equal(-13.5, edge[0].Path.End.X, 1e-6);
            Near.Equal(13.5, edge[1].Path.Start.X, 1e-6);
        }

        // Осевая разметка обрывается у конца закругления (переходы — осями поперечных тротуаров).
        var center = AtY(a, 0, RoadGenerator.Roles.CenterLine);
        Assert.Equal(2, center.Length);
        Near.Equal(-13.5, center[0].Path.End.X, 1e-6);
        Near.Equal(13.5, center[1].Path.Start.X, 1e-6);
    }

    [Fact]
    public void TeeKeepsFarSideOfMainRoad()
    {
        var roads = Tee();
        var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 10), roads);
        Assert.Empty(j.Warnings);
        Assert.Equal(2, j.Corners.Count(c => c.Curb is not null));
        var a = Trimmed(roads, "a", j);

        // Дальняя сторона главной — без разрывов; ближняя разрезана.
        foreach (var y in new[] { -3.5, -5.5, -7.75 })
        {
            var edge = Assert.Single(AtY(a, y));
            Near.Equal(200, edge.Path.Length, 1e-6);
        }

        Assert.Equal(2, AtY(a, 3.5).Length);

        // Второстепенная обрезана у касания и не заходит на главную.
        var b = Trimmed(roads, "b", j);
        Assert.All(b, c => Assert.True(c.Path.Bounds.MinY >= 13.5 - 1e-6, $"{c.Role} {c.Path.Bounds}"));
    }

    [Fact]
    public void RoadEndingBeyondPointIsCut()
    {
        var roads = JunctionSnapshotTests.Roads(
            ("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), SampleTemplates.TwoLane()),
            ("b", JunctionSnapshotTests.Line(0, 100, 0, -0.6), SampleTemplates.TwoLane()));
        var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 10), roads);
        Assert.Equal(2, j.Corners.Count(c => c.Curb is not null));
        var b = Trimmed(roads, "b", j);
        Assert.All(b, c => Assert.True(c.Path.Bounds.MinY >= 13.5 - 1e-6));
    }

    [Fact]
    public void TooLargeRadiusIsReported()
    {
        var roads = JunctionSnapshotTests.Roads(
            ("a", JunctionSnapshotTests.Line(-30, 0, 30, 0), SampleTemplates.TwoLane()),
            ("b", JunctionSnapshotTests.Line(0, -30, 0, 30), SampleTemplates.TwoLane()));
        var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 40), roads);
        Assert.Contains(j.Warnings, w => w.Contains("не вписывается"));
        Assert.All(j.Corners, c => Assert.Null(c.Curb));
    }

    [Fact]
    public void CornerRadiusOverride()
    {
        var junction = new Junction("j", Vec2.Zero, new[] { "a", "b" }, 10) { CornerRadii = new Dictionary<string, double> { ["0+"] = 20 } };
        var j = JunctionGenerator.Generate(junction, Cross());
        Near.Equal(20, j.Corners.Single(c => c.Key == "0+").Curb!.Radius);
        Near.Equal(new Vec2(23.5, 23.5), j.Corners.Single(c => c.Key == "0+").Curb!.Center);
        Near.Equal(10, j.Corners.Single(c => c.Key == "1+").Curb!.Radius);
    }

    [Fact]
    public void CornerIsFoundByPoint()
    {
        var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 10), Cross());
        Assert.Equal("0+", j.CornerAt(new Vec2(20, 15))!.Key);
        Assert.Equal("1+", j.CornerAt(new Vec2(-20, 15))!.Key);
        Assert.Equal("0-", j.CornerAt(new Vec2(-20, -15))!.Key);
        Assert.Equal("1-", j.CornerAt(new Vec2(20, -15))!.Key);
    }

    [Fact]
    public void MissingRoadIsReported()
    {
        var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "x" }, 10), Cross());
        Assert.Contains(j.Warnings, w => w.Contains("не найдена"));
        Assert.Empty(j.Curves);
        Assert.Empty(j.Trims);
    }

    [Fact]
    public void MedianEndsWithSemicircleFourMetresFromCrossingEdge()
    {
        var roads = JunctionSnapshotTests.Roads(
            ("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), SampleTemplates.FourLane()),
            ("b", JunctionSnapshotTests.Line(0, -100, 0, 100), SampleTemplates.TwoLane()));
        var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12), roads);
        var caps = j.Curves.Where(c => c.Role == RoadGenerator.Roles.Cap && c.Layer == OutputLayer.Median).ToArray();
        Assert.Equal(2, caps.Length);
        Assert.All(caps, c =>
        {
            // Разделительная 4 м: полукруг R 2, вершина в 4 м от кромки пересекаемой (3,5 + 4 = 7,5), начало — 9,5.
            var arc = Assert.IsType<ArcSeg>(Assert.Single(c.Path.Segments));
            Near.Equal(2, arc.Radius);
            Near.Equal(9.5, System.Math.Abs(c.Path.Start.X));
            Near.Equal(7.5, System.Math.Abs(c.Path.PointAt(c.Path.Length / 2).X));
        });

        // Кромки разделительной обрезаны до начала полукруга.
        var road = RoadGenerator.Generate(roads["a"].Axis, roads["a"].Street).Curves;
        var trimmed = JunctionGeometry.TrimRoad("a", road, new[] { j });
        Assert.DoesNotContain(trimmed, c => c.Path.Segments.Any(s => s is LineSeg && System.Math.Abs(System.Math.Abs(s.Start.Y) - 2) < 1e-6 && System.Math.Abs(s.Start.Y - s.End.Y) < 1e-9
                                                         && System.Math.Min(System.Math.Abs(s.Start.X), System.Math.Abs(s.End.X)) < 9.5 - 1e-3));
    }

    [Fact]
    public void JunctionDrawsNoCrossingsAndADrawnCrossingSurvivesTheTrim()
    {
        var roads = JunctionSnapshotTests.Roads(
            ("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), SampleTemplates.TwoLane()),
            ("b", JunctionSnapshotTests.Line(0, -100, 0, 100), SampleTemplates.TwoLane()));
        var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12), roads);
        Assert.DoesNotContain(j.Curves, c => c.Layer == OutputLayer.Crossing);

        // Переход осью поперечного тротуара 3 м за концом радиуса (15,5 м): пунктир поперёк проезжей части 7 м,
        // осевая прервана, узел его не срезает.
        var a = roads["a"];
        var street = ElementEdits.Add(a.Axis, a.Street, CrossSidewalkTests.CrossSidewalk(), new Vec2(20, -15), new Vec2(20, 15)).Street;
        var curves = JunctionGeometry.TrimRoad("a", RoadGenerator.Generate(a.Axis, street).Curves, new[] { j });
        var dashes = curves.Where(c => c.Layer == OutputLayer.Crossing).ToList();
        Assert.Equal(2, dashes.Count);
        Assert.All(dashes, d => Near.Equal(7, d.Path.Length));
        Assert.Equal(new[] { 18.5, 21.5 }, dashes.Select(d => System.Math.Round(d.Path.Start.X, 6)).OrderBy(x => x));
        Assert.DoesNotContain(curves, c => c.Role == RoadGenerator.Roles.CenterLine
                                           && System.Math.Min(c.Path.Start.X, c.Path.End.X) < 20 && System.Math.Max(c.Path.Start.X, c.Path.End.X) > 20);
        Assert.Contains(curves, c => c.Role == RoadGenerator.Roles.CenterLine && (Close(c.Path.End, new Vec2(18.5, 0)) || Close(c.Path.Start, new Vec2(18.5, 0))));
    }

    [Fact]
    public void ZebraOfACrossingInsideTheJunctionIsNotTrimmed()
    {
        // Переход в зоне закругления (12 м от узла, радиус кончается на 15,5 м) — замечание 1а: кромки и пунктир
        // оставались, а полосы зебры узел срезал. Теперь зебра цела (и метки велопереезда), предупреждение — прежнее.
        var roads = JunctionSnapshotTests.Roads(
            ("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), SampleTemplates.TwoLane()),
            ("b", JunctionSnapshotTests.Line(0, -100, 0, 100), SampleTemplates.TwoLane()));
        var a = roads["a"];
        roads["a"] = a with { Street = ElementEdits.Add(a.Axis, a.Street, CrossSidewalkTests.CrossSidewalk(), new Vec2(12, -15), new Vec2(12, 15)).Street };
        var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12), roads);
        Assert.Contains(j.Warnings, w => w.Contains("заходит в зону закругления"));

        var road = RoadGenerator.Generate(roads["a"].Axis, roads["a"].Street).Curves;
        var zebra = road.Where(c => c.Role == RoadGenerator.Roles.Zebra).ToList();
        Assert.NotEmpty(zebra);
        var trimmed = JunctionGeometry.TrimRoad("a", road, new[] { j }).Where(c => c.Role == RoadGenerator.Roles.Zebra).ToList();
        Assert.Equal(zebra.Count, trimmed.Count);
        Assert.All(zebra.Zip(trimmed), p => Near.Equal(p.First.Path.Length, p.Second.Path.Length));
    }

    private static bool Close(Vec2 a, Vec2 b) => a.DistanceTo(b) < 1e-6;

    /// <summary>
    /// Доп. полоса, доведённая до оси другой улицы, после правки оси кончается не в точке узла (за 3 м до неё или
    /// за ней): сопряжение строится по поперечнику у начала закругления — дуги касаются линий ветви, торец полосы
    /// в зоне узла срезается, висящих концов нет.
    /// </summary>
    [Theory]
    [InlineData(97)]
    [InlineData(103)]
    public void LaneEndingOffThePointStillMeetsTheCorner(double laneEnd)
    {
        var roads = Cross();
        var b = roads["b"].Street;
        roads["b"] = roads["b"] with { Street = AttachedTests.With(b, AttachedTests.ExtraLane().Create(b, Side.Right, 200, 20, laneEnd, taperFirst: true, taperSecond: false)) };
        var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 10), roads);
        Assert.Empty(j.Warnings);

        // Юго-восточный угол — от кромки полосы (3.5 + 3.5), северо-восточный — от кромки без полосы.
        var curbs = j.Corners.Select(c => Assert.IsType<ArcSeg>(c.Curb)).ToList();
        Assert.Contains(curbs, c => c.Center.AlmostEquals(new Vec2(17, -13.5), 1e-6));
        Assert.Contains(curbs, c => c.Center.AlmostEquals(new Vec2(13.5, 13.5), 1e-6));

        var all = Trimmed(roads, "a", j).Concat(Trimmed(roads, "b", j)).Concat(j.Curves)
            .Where(c => c.Role is RoadGenerator.Roles.Edge or RoadGenerator.Roles.Corner or RoadGenerator.Roles.Cap).ToList();
        var ends = all.SelectMany(c => new[] { (Curve: c, P: c.Path.Start), (Curve: c, P: c.Path.End) }).ToList();
        var dangling = ends.Where(e => e.P.DistanceTo(Vec2.Zero) < 40 && !ends.Any(o => !ReferenceEquals(o.Curve, e.Curve) && Close(o.P, e.P))).ToList();
        Assert.Empty(dangling);
    }

    [Fact]
    public void LevelsAreMatchedByElementType()
    {
        static JunctionGenerator.Level L(ElementType t) => new(0, t, null, 0);
        var a = new[] { L(ElementType.Carriageway), L(ElementType.Green), L(ElementType.Bike), L(ElementType.Sidewalk) };
        var b = new[] { L(ElementType.Carriageway), L(ElementType.Sidewalk), L(ElementType.Green) };
        var (pairs, ua, ub) = JunctionGenerator.Match(a, b);
        Assert.Equal(new[] { (0, 0), (3, 1) }, pairs);
        Assert.Equal(new[] { 1, 2 }, ua);
        Assert.Equal(new[] { 2 }, ub);
    }

    [Fact]
    public void JunctionJsonRoundTrip()
    {
        var junction = new Junction("j1", new Vec2(10.5, -3), new[] { "a", "b", "c" }, 12)
        {
            CornerRadii = new Dictionary<string, double> { ["1-"] = 15 },
            OutputBlockHandle = "2AF",
        };
        var json = JunctionSerializer.Serialize(junction);
        Assert.Contains("\"schemaVersion\":1", json);
        Assert.Equal(junction, JunctionSerializer.Deserialize(json));
    }

    [Fact]
    public void NewerJunctionSchemaIsRejected()
    {
        var ex = Assert.Throws<JsonException>(() => JunctionSerializer.Deserialize("{\"schemaVersion\":99,\"id\":\"j\"}"));
        Assert.Contains("новой версией", ex.Message);
    }
}
