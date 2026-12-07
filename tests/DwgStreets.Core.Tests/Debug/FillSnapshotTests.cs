using System.Collections.Generic;
using System.Linq;
using DwgStreets.Core.Debug;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Tests.Generation;
using Xunit;

namespace DwgStreets.Core.Tests.Debug;

/// <summary>SVG-снапшоты заливок: цвета — как в образце (ACI 252 / 41 / 144 / 83), полупрозрачные, кроме велодорожки.</summary>
public class FillSnapshotTests
{
    private static readonly Path2 Straight = JunctionSnapshotTests.Line(0, 0, 200, 0);

    internal static readonly Dictionary<ElementType, SvgStyle> Colors = new()
    {
        [ElementType.Carriageway] = new("none", 0, null, "#666666cc"),
        [ElementType.Sidewalk] = new("none", 0, null, "#ffdf7fcc"),
        [ElementType.Bike] = new("none", 0, null, "#005f7f"),
        [ElementType.Green] = new("none", 0, null, "#67a552cc"),
    };

    [Fact]
    public void Street()
    {
        var street = StreetTemplates.NewStreet("s", "s", StreetSnapshotTests.DefaultTemplate());
        street = AttachedTests.With(street, SideRoadTests.SideRoad().Create(street, Side.Right, 200, 20, 100));
        street = AttachedTests.With(street, DrivewayTests.Driveway().CreateCross(street, Side.Left, 60, 15));
        street = AttachedTests.With(street, PlatformTests.Platform().Create(street, Side.Left, 200, 110));
        street = ElementEdits.Add(Straight, street, CrossSidewalkTests.CrossSidewalk(), new Vec2(175, -20), new Vec2(175, 20)).Street;
        var roads = new Dictionary<string, JunctionRoad> { ["s"] = new(Straight, street) };
        Snapshot.Match("fills_street", Render("Заливки улицы: боковой проезд с островком, въезд, площадка, поперечный тротуар", roads, null));
    }

    [Fact]
    public void Cross90()
    {
        var t = StreetSnapshotTests.DefaultTemplate();
        var roads = JunctionSnapshotTests.Roads(("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), t), ("b", JunctionSnapshotTests.Line(0, -90, 0, 90), t));
        Snapshot.Match("fills_junction_x90", Render("Заливки перекрёстка 90°, R 12: узел и улицы стыкуются по невидимым разрезам", roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    [Fact]
    public void TeeAndSkew()
    {
        var t = StreetSnapshotTests.DefaultTemplate();
        var roads = JunctionSnapshotTests.Roads(("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), t), ("b", JunctionSnapshotTests.Line(0, 0, 50, 80), t));
        Snapshot.Match("fills_junction_tee", Render("Заливки примыкания под 58°: глухая сторона — улица насквозь", roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    [Fact]
    public void Turn()
    {
        var t = SampleTemplates.TwoLane();
        var roads = JunctionSnapshotTests.Roads(("a", JunctionSnapshotTests.Line(-90, 0, 0, 0), t), ("b", JunctionSnapshotTests.Line(0, 0, 0, 80), t));
        Snapshot.Match("fills_junction_l", Render("Заливки поворота (L): внутренний угол R 10, внешний — продление линий", roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 10)));
    }

    [Fact]
    public void MedianAndTurnLane()
    {
        var roads = JunctionSnapshotTests.Roads(
            ("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), SampleTemplates.FourLane()),
            ("b", JunctionSnapshotTests.Line(0, -80, 0, 80), StreetSnapshotTests.DefaultTemplate()));
        var a = roads["a"].Street;
        roads["a"] = roads["a"] with { Street = AttachedTests.With(a, AttachedTests.ExtraLane().Create(a, Side.Right, 200, 30, 100, taperFirst: true, taperSecond: false)) };
        Snapshot.Match("fills_junction_median", Render("Заливки: разделительная с торцом, доп. полоса до узла", roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    /// <summary>Заливки улиц и узла (если есть) под линиями.</summary>
    internal static string Render(string title, Dictionary<string, JunctionRoad> roads, Junction? junction)
    {
        var (fills, curves, warnings) = Build(roads, junction);
        var scene = new SvgScene(title + (warnings.Count > 0 ? " — ПРЕДУПРЕЖДЕНИЯ: " + string.Join("; ", warnings) : string.Empty));
        foreach (var f in fills)
        {
            scene.AddArea(f.Outer, f.Holes, Colors[f.Type]);
        }

        foreach (var c in curves)
        {
            scene.Add(c.Path, RoadSnapshotTests.Styles[c.Layer]);
        }

        return scene.ToSvg(pixelsPerMeter: 4, marginPx: 40);
    }

    internal static (List<Fill> Fills, List<OutputCurve> Curves, List<string> Warnings) Build(Dictionary<string, JunctionRoad> roads, Junction? junction)
    {
        var j = junction is null ? null : JunctionGenerator.Generate(junction, roads);
        var js = j is null ? new List<JunctionGeometry>() : new List<JunctionGeometry> { j };
        var warnings = new List<string>(j?.Warnings ?? new List<string>());
        var fills = new List<Fill>();
        var curves = new List<OutputCurve>();
        var forJunction = new Dictionary<string, FillRoad>();
        foreach (var (id, road) in roads)
        {
            var g = RoadGenerator.Generate(road.Axis, road.Street);
            warnings.AddRange(g.Warnings);
            var trimmed = JunctionGeometry.TrimRoad(id, g.Curves, js);
            fills.AddRange(Fills.Road(id, road.Axis, g, trimmed, js));
            forJunction[id] = new FillRoad(g, trimmed);
            curves.AddRange(trimmed);
        }

        if (j is not null)
        {
            fills.AddRange(Fills.Junction(j, forJunction));
            curves.AddRange(j.Curves);
        }

        return (fills, curves, warnings);
    }
}
