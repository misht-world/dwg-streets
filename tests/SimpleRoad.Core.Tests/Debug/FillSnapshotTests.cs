using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Debug;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Tests.Generation;
using Xunit;

namespace SimpleRoad.Core.Tests.Debug;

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

    [Fact]
    public void CrossingsSideBySide() =>
        Snapshot.Match("fills_crossings_side_by_side", Render("Переходы рядом: внахлёст на 1 м, с велопереездом через 0,3 м и вплотную — заливки не пропадают", SideBySide(), null));

    [Fact]
    public void CrossingsOnACurve() =>
        Snapshot.Match("fills_crossings_curve", Render("Кривая R 60: переход и велопереезд сходятся на внутренней стороне — велопереезд поверх перехода", OnACurve(), null));

    [Fact]
    public void CrossingsAtTheRadius()
    {
        var (roads, junction) = AtTheRadius();
        Snapshot.Match("fills_crossings_radius", Render("Т-узел R 12: велопереезды на 1 м в зоне закругления — ветви залиты", roads, junction));
    }

    [Fact]
    public void BikeCrossingsNearTheRadius()
    {
        var t = StreetSnapshotTests.DefaultTemplate();
        var roads = JunctionSnapshotTests.Roads(("a", JunctionSnapshotTests.Line(-90, 0, 90, 0), t), ("b", JunctionSnapshotTests.Line(0, -90, 0, 90), t));
        var bike = CrossSidewalkTests.BikeCrossing();
        var end = StreetTemplates.EdgeOf(t, Side.Left) + 12;
        var a = roads["a"];
        roads["a"] = a with { Street = Across(a.Axis, Across(a.Axis, a.Street, bike, 90 + end + 1.25), bike, 90 - end - 6) };
        var b = roads["b"];
        roads["b"] = b with { Street = Across(b.Axis, b.Street, bike, 90 + end + 3) };
        Snapshot.Match("fills_bike_crossings_near_radius", Render(
            "Перекрёсток R 12: велопереезды за концом радиуса на 1,25 м (восток), 3 м (север), 6 м (запад) — фаски к проезжей части, сопряжения по дуге узла",
            roads,
            new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    [Fact]
    public void BikeCrossingsOnTheBlindSideOfATee()
    {
        var t = StreetSnapshotTests.DefaultTemplate();
        var roads = JunctionSnapshotTests.Roads(("a", JunctionSnapshotTests.Line(-90, 0, 90, 0), t), ("b", JunctionSnapshotTests.Line(0, -90, 0, 0), t));
        var bike = CrossSidewalkTests.BikeCrossing();
        var end = StreetTemplates.EdgeOf(t, Side.Left) + 12;
        var a = roads["a"];
        roads["a"] = a with { Street = Across(a.Axis, Across(a.Axis, a.Street, bike, 90 + end - 1), bike, 90 - 10) };
        Snapshot.Match("fills_bike_crossings_tee_blind_side", Render(
            "Т-узел R 12: велопереезды напротив примыкания и на 1 м в зоне закругления — с глухой стороны фаски и заливки",
            roads,
            new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    /// <summary>
    /// Прямая улица по умолчанию: переходы 3 м на 30 и 32 м (внахлёст), переход 4 м на 70 м и велопереезд через 0,3 м,
    /// переход 4 м на 110 м и велопереезд вплотную.
    /// </summary>
    internal static Dictionary<string, JunctionRoad> SideBySide()
    {
        var walk = CrossSidewalkTests.CrossSidewalk();
        var wide = walk with { Width = 4 };
        var bike = CrossSidewalkTests.BikeCrossing();
        var s = StreetTemplates.NewStreet("s", "s", StreetSnapshotTests.DefaultTemplate());
        s = Across(Straight, s, walk, 30);
        s = Across(Straight, s, walk, 32);
        s = Across(Straight, s, wide, 70);
        s = Across(Straight, s, bike, 73.55);
        s = Across(Straight, s, wide, 110);
        s = Across(Straight, s, bike, 113.25);
        return new() { ["s"] = new(Straight, s) };
    }

    /// <summary>Кривая R 60 влево на 90°: переход 4 м посередине дуги, велопереезд на 4,5 м дальше.</summary>
    internal static Dictionary<string, JunctionRoad> OnACurve()
    {
        var axis = Bend(60, 90);
        var mid = 60 + (60 * System.Math.PI / 4);
        var s = StreetTemplates.NewStreet("c", "c", StreetSnapshotTests.DefaultTemplate());
        s = Across(axis, s, CrossSidewalkTests.CrossSidewalk() with { Width = 4 }, mid);
        s = Across(axis, s, CrossSidewalkTests.BikeCrossing(), mid + 4.5);
        return new() { ["c"] = new(axis, s) };
    }

    /// <summary>Т-узел R 12 (кромка ±7, радиус кончается в 19 м): на каждой ветви велопереезд 18–20,5 м, переход вплотную за ним.</summary>
    internal static (Dictionary<string, JunctionRoad> Roads, Junction Junction) AtTheRadius()
    {
        var t = StreetSnapshotTests.DefaultTemplate();
        var roads = JunctionSnapshotTests.Roads(("a", JunctionSnapshotTests.Line(-90, 0, 90, 0), t), ("b", JunctionSnapshotTests.Line(0, -90, 0, 0), t));
        var walk = CrossSidewalkTests.CrossSidewalk() with { Width = 4 };
        var bike = CrossSidewalkTests.BikeCrossing();
        var a = roads["a"];
        var s = a.Street;
        foreach (var k in new[] { 1, -1 })
        {
            s = Across(a.Axis, s, bike, 90 + (k * 19.25));
            s = Across(a.Axis, s, walk, 90 + (k * 22.5));
        }

        roads["a"] = a with { Street = s };
        var b = roads["b"];
        roads["b"] = b with { Street = Across(b.Axis, Across(b.Axis, b.Street, bike, 90 - 19.25), walk, 90 - 22.5) };
        return (roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12));
    }

    /// <summary>Поперечная полоса поперёк оси в точке <paramref name="s"/>, по 22 м в стороны.</summary>
    internal static Street Across(Path2 axis, Street street, ElementTemplate template, double s)
    {
        var at = axis.PointAt(s);
        var dir = axis.TangentAt(s).PerpLeft;
        return ElementEdits.Add(axis, street, template, at - (dir * 22), at + (dir * 22)).Street;
    }

    /// <summary>Прямая 60 м → дуга R <paramref name="radius"/> влево на <paramref name="degrees"/>° → прямая 60 м.</summary>
    internal static Path2 Bend(double radius, double degrees)
    {
        var arc = new ArcSeg(new Vec2(60, radius), radius, -System.Math.PI / 2, degrees * System.Math.PI / 180);
        return new Path2(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(60, 0)), arc, new LineSeg(arc.End, arc.End + (arc.EndTangent * 60)) });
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
            RoadSnapshotTests.AddCurve(scene, c);
        }

        return scene.ToSvg(pixelsPerMeter: 4, marginPx: 40);
    }

    internal static (List<Fill> Fills, List<OutputCurve> Curves, List<Issue> Warnings) Build(Dictionary<string, JunctionRoad> roads, Junction? junction)
    {
        var j = junction is null ? null : JunctionGenerator.Generate(junction, roads);
        var js = j is null ? new List<JunctionGeometry>() : new List<JunctionGeometry> { j };
        var warnings = new List<Issue>(j?.Warnings ?? new List<Issue>());
        var fills = new List<Fill>();
        var curves = new List<OutputCurve>();
        var forJunction = new Dictionary<string, FillRoad>();
        foreach (var (id, road) in roads)
        {
            var g = RoadGenerator.Generate(road.Axis, road.Street, junctions: j is null ? null : new[] { JunctionArms.Of(j, id) });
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
