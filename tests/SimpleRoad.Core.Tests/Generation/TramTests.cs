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
}
