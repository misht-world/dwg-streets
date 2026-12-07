using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Debug;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Tests.Generation;
using Xunit;

namespace SimpleRoad.Core.Tests.Debug;

/// <summary>SVG-снапшоты примыканий проездов: улица по умолчанию (кромка ±7, тротуар до ±13,25), проезд 6 м + тротуары 2 м.</summary>
public class PassageSnapshotTests
{
    /// <summary>Шаблон «Проезд 6 м, тротуары 2 м» — как в <c>data/templates/4 Проезды/passage_6.json</c>.</summary>
    internal static RoadTemplate Passage() => new(
        "passage_6",
        "Проезд 6 м, тротуары 2 м",
        new[] { TemplateElement.Carriageway(new Lane(3)), TemplateElement.Of(ElementType.Sidewalk, 2) });

    internal static Street PassageStreet(string id, double radius = Street.DefaultJoinRadius) =>
        StreetTemplates.NewStreet(id, id, Passage()) with { IsPassage = true, JoinRadius = radius };

    /// <summary>Улица по оси X (0…200) и проезд по <paramref name="passage"/>.</summary>
    internal static Dictionary<string, JunctionRoad> Roads(Path2 passage, double radius = Street.DefaultJoinRadius) => new()
    {
        ["s"] = new(JunctionSnapshotTests.Line(0, 0, 200, 0), StreetTemplates.NewStreet("s", "s", StreetSnapshotTests.DefaultTemplate())),
        ["p"] = new(passage, PassageStreet("p", radius)),
    };

    [Fact]
    public void Right() =>
        Snapshot.Match("passage_90", Render("Проезд под 90° от оси улицы, R 6: бортовой камень целый, пунктир тротуара и велодорожки", Roads(JunctionSnapshotTests.Line(100, 0, 100, 60))));

    [Fact]
    public void Skew() =>
        Snapshot.Match("passage_60", Render("Проезд под 60° к улице снизу, конец у бортового камня", Roads(JunctionSnapshotTests.Line(100 - 34.64, -60, 96, -6.9))));

    [Fact]
    public void Radius10() =>
        Snapshot.Match("passage_r10", Render("Проезд R 10", Roads(JunctionSnapshotTests.Line(100, 0, 100, 60), 10)));

    [Fact]
    public void OnACurve()
    {
        var axis = FillSnapshotTests.Bend(60, 90);
        var at = axis.PointAt(60 + (60 * System.Math.PI / 4));
        var roads = new Dictionary<string, JunctionRoad>
        {
            ["s"] = new(axis, StreetTemplates.NewStreet("s", "s", StreetSnapshotTests.DefaultTemplate())),
            ["p"] = new(JunctionSnapshotTests.Line(at.X, at.Y, at.X + 45, at.Y - 45), PassageStreet("p")),
        };
        Snapshot.Match("passage_curve", Render("Проезд к внешней стороне кривой R 60", roads));
    }

    [Fact]
    public void BothEnds()
    {
        var roads = new Dictionary<string, JunctionRoad>
        {
            ["a"] = new(JunctionSnapshotTests.Line(0, 0, 200, 0), StreetTemplates.NewStreet("a", "a", StreetSnapshotTests.DefaultTemplate())),
            ["b"] = new(JunctionSnapshotTests.Line(0, 80, 200, 80), StreetTemplates.NewStreet("b", "b", SampleTemplates.TwoLane())),
            ["p"] = new(JunctionSnapshotTests.Line(100, 0, 100, 80), PassageStreet("p")),
        };
        Snapshot.Match("passage_both", Render("Проезд между двумя улицами: примыкания с обоих концов", roads));
    }

    internal static string Render(string title, Dictionary<string, JunctionRoad> roads)
    {
        var (fills, curves, warnings) = Build(roads);
        var scene = new SvgScene(title + (warnings.Count > 0 ? " — ПРЕДУПРЕЖДЕНИЯ: " + string.Join("; ", warnings) : string.Empty));
        foreach (var f in fills)
        {
            scene.AddArea(f.Outer, f.Holes, FillSnapshotTests.Colors[f.Type]);
        }

        foreach (var c in curves)
        {
            RoadSnapshotTests.AddCurve(scene, c);
        }

        return scene.ToSvg(pixelsPerMeter: 4, marginPx: 40);
    }

    /// <summary>Как в AutoCAD: примыкания → улицы с устьями → проезды с обрезкой → заливки.</summary>
    internal static (List<Fill> Fills, List<OutputCurve> Curves, List<string> Warnings) Build(Dictionary<string, JunctionRoad> roads)
    {
        var warnings = new List<string>();
        var adjoinings = Adjoinings.Generate(roads, new List<Junction>(), warnings);
        var fills = new List<Fill>();
        var curves = new List<OutputCurve>();
        foreach (var pair in roads)
        {
            var (id, road) = (pair.Key, pair.Value);
            var mouths = adjoinings.Where(a => a.Adjoining.HostId == id).ToList();
            var ends = adjoinings.Where(a => a.Adjoining.PassageId == id).ToList();
            var g = RoadGenerator.Generate(road.Axis, road.Street, mouths: mouths);
            warnings.AddRange(g.Warnings);
            IReadOnlyList<OutputCurve> trimmed = g.Curves;
            foreach (var e in ends)
            {
                trimmed = e.TrimPassage(trimmed);
            }

            fills.AddRange(Fills.Road(id, road.Axis, g, trimmed, new List<JunctionGeometry>(), ends));
            curves.AddRange(trimmed);
        }

        return (fills, curves, warnings);
    }
}
