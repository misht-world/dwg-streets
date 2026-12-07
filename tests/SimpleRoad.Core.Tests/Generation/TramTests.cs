using System.IO;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>
/// Трамвай (пользователь, 2026-12-07): только оси путей; полотно 7,5 м, между осями 3,2 м (предложено, принято);
/// пути проходят перекрёсток насквозь, у улицы, которая в узле кончается, — обрываются у узла.
/// </summary>
public class TramTests
{
    internal static RoadTemplate TramTemplate() =>
        TemplateLibrary.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "templates", "1 Магистральные улицы городского значения", "street_2x2_tram.json")));

    private static OutputCurve[] Tracks(System.Collections.Generic.IEnumerable<OutputCurve> curves) =>
        curves.Where(c => c.Role == RoadGenerator.Roles.TrackAxis).ToArray();

    [Fact]
    public void CentralBedHasTwoTracksAcrossTheAxis()
    {
        var template = TramTemplate();
        Assert.Empty(template.Validate());
        var g = RoadGenerator.Generate(JunctionSnapshotTests.Line(0, 0, 100, 0), template);
        var tracks = Tracks(g.Curves);
        Assert.Equal(new[] { -1.6, 1.6 }, tracks.Select(c => System.Math.Round(c.Path.Start.Y, 6)).OrderBy(y => y).ToArray());
        Assert.All(tracks, c => Assert.Equal(OutputLayer.Tram, c.Layer));

        // Полотно сбоку — два пути на ±1,6 м от его середины.
        var side = TemplateElement.TramBed();
        Assert.Equal((7.5, 3.2), (side.Width, side.TrackSpacing));
        Assert.Equal((3.75, 3.2), (TemplateElement.TramBed(atAxis: true).Width, TemplateElement.TramBed(atAxis: true).TrackSpacing));
    }

    [Fact]
    public void TracksRunThroughACrossButStopAtATee()
    {
        // Крест: пути главной — целые через узел.
        var cross = JunctionSnapshotTests.Roads(
            ("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), TramTemplate()),
            ("b", JunctionSnapshotTests.Line(0, -100, 0, 100), StreetSnapshotTests.DefaultTemplate()));
        var j = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12), cross);
        var trimmed = JunctionGeometry.TrimRoad("a", RoadGenerator.Generate(cross["a"].Axis, cross["a"].Street).Curves, new[] { j });
        var tracks = Tracks(trimmed);
        Assert.Equal(2, tracks.Length);
        Assert.All(tracks, c => Near.Equal(200, c.Path.Length, 1e-6));

        // Т: трамвайная улица кончается в узле — пути обрываются у узла (повороты — вручную).
        var tee = JunctionSnapshotTests.Roads(
            ("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), StreetSnapshotTests.DefaultTemplate()),
            ("b", JunctionSnapshotTests.Line(0, 100, 0, 0), TramTemplate()));
        var t = JunctionGenerator.Generate(new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12), tee);
        var stem = Tracks(JunctionGeometry.TrimRoad("b", RoadGenerator.Generate(tee["b"].Axis, tee["b"].Street).Curves, new[] { t }));
        Assert.Equal(2, stem.Length);
        Assert.All(stem, c => Assert.True(System.Math.Min(c.Path.Start.Y, c.Path.End.Y) > 7, $"{c.Path.Start} — {c.Path.End}"));
    }

    /// <summary>Т-узел: трамвайная главная запад — восток насквозь, трамвайная улица с севера кончается в узле.</summary>
    private static (System.Collections.Generic.Dictionary<string, JunctionRoad> Roads, Junction Junction) Tee(params TramTurn[] turns)
    {
        var roads = JunctionSnapshotTests.Roads(
            ("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), TramTemplate()),
            ("b", JunctionSnapshotTests.Line(0, 100, 0, 0), TramTemplate()));
        return (roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12) { TramTurns = turns });
    }

    // Пути: у «a» (ось на восток) 0 — южный (y = −1,6), 1 — северный; у «b» (ось на юг) 0 — западный (x = −1,6), 1 — восточный.
    private static readonly TrackRef StemEast = new(1, -1, 1);
    private static readonly TrackRef MainEastNorth = new(0, 1, 1);
    private static readonly TrackRef MainWestNorth = new(0, -1, 1);

    [Fact]
    public void TurnIsAnArcTangentToBothTracks()
    {
        // С восточного пути северной улицы на северный путь главной к востоку, R 30 (по умолчанию — минимальный,
        // пользователь, 2026-12-07): вершина (1,6; 1,6), касания в 30 м.
        var (roads, junction) = Tee(new TramTurn(StemEast, MainEastNorth, TramTurn.DefaultRadius));
        var g = JunctionGenerator.Generate(junction, roads);
        Assert.Empty(g.Warnings);
        var turn = Assert.Single(g.Curves, c => c.Role == RoadGenerator.Roles.TrackTurn);
        Assert.Equal(OutputLayer.Tram, turn.Layer);
        var arc = Assert.IsType<ArcSeg>(Assert.Single(turn.Path.Segments));
        Near.Equal(30, arc.Radius, 1e-9);
        Near.Equal(new Vec2(1.6, 31.6), arc.Start, 1e-9);
        Near.Equal(new Vec2(31.6, 1.6), arc.End, 1e-9);
        Assert.Equal(0, Assert.Single(g.TramTurnArcs).Index);

        // Путь улицы, которая кончается в узле, снят до касания; второй её путь — как был (у кромки узла, ~23 м); пути главной — целые.
        var stem = Tracks(JunctionGeometry.TrimRoad("b", RoadGenerator.Generate(roads["b"].Axis, roads["b"].Street).Curves, new[] { g }));
        Near.Equal(31.6, stem.Single(c => System.Math.Abs(c.Path.Start.X - 1.6) < 1e-6).Path.Bounds.MinY, 1e-6);
        var other = stem.Single(c => System.Math.Abs(c.Path.Start.X + 1.6) < 1e-6).Path.Bounds;
        Assert.True(other.MinY < 30, $"{other.MinY} {other.MaxY}");
        var main = Tracks(JunctionGeometry.TrimRoad("a", RoadGenerator.Generate(roads["a"].Axis, roads["a"].Street).Curves, new[] { g }));
        Assert.All(main, c => Near.Equal(200, c.Path.Length, 1e-6));
    }

    [Fact]
    public void TurnsBetweenTheSameArmsAreConcentric()
    {
        // Северо-восточный угол: внутренний поворот R 30 (вершина 1,6; 1,6), наружный — с западного пути северной улицы
        // на южный путь главной: его радиус в узле не задаётся — 30 + 3,2 = 33,2, центр тот же (31,6; 31,6).
        var (roads, junction) = Tee(
            new TramTurn(new TrackRef(0, 1, 0), new TrackRef(1, -1, 0), 50),
            new TramTurn(StemEast, MainEastNorth, TramTurn.DefaultRadius));
        var g = JunctionGenerator.Generate(junction, roads);
        Assert.Empty(g.Warnings);
        var arcs = g.Curves.Where(c => c.Role == RoadGenerator.Roles.TrackTurn)
            .Select(c => c.Path.Segments.OfType<ArcSeg>().Single()).OrderBy(a => a.Radius).ToList();
        Assert.Equal(2, arcs.Count);
        Near.Equal(30, arcs[0].Radius, 1e-9);
        Near.Equal(33.2, arcs[1].Radius, 1e-9);
        Near.Equal(new Vec2(31.6, 31.6), arcs[0].Center, 1e-9);
        Near.Equal(new Vec2(31.6, 31.6), arcs[1].Center, 1e-9);

        // Ручка — только у внутреннего: радиус наружного следует за ним.
        Assert.Equal(1, Assert.Single(g.TramTurnArcs).Index);
        var wider = JunctionGenerator.Generate(junction with { TramTurns = new[] { junction.TramTurns[0], junction.TramTurns[1] with { Radius = 40 } } }, roads);
        Assert.Contains(wider.Curves, c => c.Path.Segments.OfType<ArcSeg>().Any(a => System.Math.Abs(a.Radius - 43.2) < 1e-9));
    }

    [Fact]
    public void TwoTurnsFromOneTrackShareItsEnd()
    {
        // С одного пути направо R 40 и налево R 60: путь снят до дальнего касания (60 м), к ближнему — прямая вставка.
        var (roads, junction) = Tee(new TramTurn(StemEast, MainEastNorth, 40), new TramTurn(StemEast, MainWestNorth, 60));
        var g = JunctionGenerator.Generate(junction, roads);
        Assert.Empty(g.Warnings);
        var turns = g.Curves.Where(c => c.Role == RoadGenerator.Roles.TrackTurn).ToList();
        Assert.Equal(2, turns.Count);
        var east = turns.Single(c => c.Path.End.X > 0);
        Assert.Equal(2, east.Path.Segments.Count);
        Near.Equal(new Vec2(1.6, 61.6), east.Path.Start, 1e-9);
        Near.Equal(new Vec2(1.6, 41.6), east.Path.Segments[0].End, 1e-9);
        var west = turns.Single(c => c.Path.End.X < 0);
        Near.Equal(60, Assert.IsType<ArcSeg>(Assert.Single(west.Path.Segments)).Radius, 1e-9);
    }

    [Fact]
    public void TracksArePickedByClickAndStraightTurnIsRefused()
    {
        var (roads, junction) = Tee(new TramTurn(MainWestNorth, MainEastNorth, 40));
        var g = JunctionGenerator.Generate(junction, roads);
        Assert.Equal(StemEast, TramTurns.Nearest(g.Tracks, new Vec2(1.9, 30))!.Ref);
        Assert.Equal(MainEastNorth, TramTurns.Nearest(g.Tracks, new Vec2(30, 1.4))!.Ref);
        Assert.Null(TramTurns.Nearest(g.Tracks, new Vec2(30, 30)));

        // Пути одной прямой — поворот не строится, предупреждение.
        Assert.Contains(g.Warnings, w => w.Contains("Поворот трамвая 1"));
        Assert.DoesNotContain(g.Curves, c => c.Role == RoadGenerator.Roles.TrackTurn);
    }

    [Fact]
    public void TurnsAreSavedWithTheJunctionAndRadiusIsAtLeast30()
    {
        var junction = new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12) { TramTurns = new[] { new TramTurn(StemEast, MainEastNorth, 55) } };
        Assert.Equal(junction, JunctionSerializer.Deserialize(JunctionSerializer.Serialize(junction)));

        var small = JunctionSerializer.Serialize(junction with { TramTurns = new[] { new TramTurn(StemEast, MainEastNorth, 20) } });
        Near.Equal(TramTurn.MinRadius, JunctionSerializer.Deserialize(small).TramTurns.Single().Radius, 1e-9);
    }
}
