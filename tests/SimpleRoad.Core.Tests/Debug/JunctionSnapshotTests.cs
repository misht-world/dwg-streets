using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Debug;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Tests.Generation;
using Xunit;

namespace SimpleRoad.Core.Tests.Debug;

/// <summary>SVG-снапшоты узлов (этап 4). Ширины и радиусы условные, это не нормы.</summary>
public class JunctionSnapshotTests
{
    [Fact]
    public void Cross90DifferentSections()
    {
        var roads = Roads(
            ("a", Line(-90, 0, 90, 0), SampleTemplates.FourLane()),
            ("b", Line(0, -80, 0, 80), SampleTemplates.TwoLane()));
        Snapshot.Match("junction_x90", Render("Крест 90°: 4 полосы × 2 полосы, R=12", roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    [Fact]
    public void Cross60()
    {
        var b = Vec2.FromAngle(System.Math.PI / 3) * 80;
        var roads = Roads(
            ("a", Line(-90, 0, 90, 0), SampleTemplates.TwoLane()),
            ("b", new Path2(new Segment[] { new LineSeg(-b, b) }), SampleTemplates.TwoLane()));
        Snapshot.Match("junction_x60", Render("Косой крест 60°, R=10", roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 10)));
    }

    [Fact]
    public void Tee()
    {
        var roads = Roads(
            ("a", Line(-90, 0, 90, 0), SampleTemplates.FourLane()),
            ("b", Line(0, 80, 0, 0), SampleTemplates.TwoLane()));
        Snapshot.Match("junction_t", Render("Примыкание (T): второстепенная заканчивается на оси главной, R=12", roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    [Fact]
    public void TeeOnArc()
    {
        var main = new PiPolyline(new[] { new Vec2(-100, 0), new Vec2(0, 0), new Vec2(90, 60) }, new double[] { 0, 120, 0 }).ToPath();
        var s = main.Length / 2;
        var p = main.PointAt(s);
        var n = main.TangentAt(s).PerpLeft;
        var roads = Roads(
            ("a", main, SampleTemplates.TwoLane()),
            ("b", new Path2(new Segment[] { new LineSeg(p - (n * 70), p) }), SampleTemplates.TwoLane()));
        Snapshot.Match("junction_t_arc", Render("Примыкание к кривой R=120 с внешней стороны, R=10", roads, new Junction("j", p, new[] { "a", "b" }, 10)));
    }

    [Fact]
    public void Corner()
    {
        var roads = Roads(
            ("a", Line(-90, 0, 0, 0), SampleTemplates.TwoLane()),
            ("b", Line(0, 0, 0, 80), SampleTemplates.TwoLane()));
        Snapshot.Match("junction_l", Render("Поворот (L) двух улиц: внутренний угол R=10, внешний — продление", roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 10)));
    }

    [Fact]
    public void CrossWithTurnLane()
    {
        // Доп. полоса справа на подходе к перекрёстку: отгон 30 м, полная ширина до узла.
        var roads = Roads(
            ("a", Line(-90, 0, 90, 0), SampleTemplates.FourLane()),
            ("b", Line(0, -80, 0, 80), SampleTemplates.TwoLane()));
        var a = roads["a"].Street;
        var lane = Generation.AttachedTests.ExtraLane().Create(a, Side.Right, 180, 20, 179.5);
        roads["a"] = roads["a"] with { Street = Generation.AttachedTests.With(a, lane) };
        Snapshot.Match("junction_turn_lane", Render("Крест 90°, доп. полоса справа на подходе (20 м → узел), R=12", roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    [Fact]
    public void TurnLaneAfterAxisRotation()
    {
        // Доп. полоса доведена до оси «a» (без отгона), потом ось «b» повёрнута на 10° вокруг нижнего конца:
        // точка узла ушла на 2,3 м дальше конца полосы. Углы — от кромок у начала закругления.
        var bAxis = Line(0, -100, 0, 100);
        var b = StreetTemplates.NewStreet("b", "b", StreetSnapshotTests.DefaultTemplate());
        b = Generation.AttachedTests.With(b, Generation.AttachedTests.ExtraLane().Create(b, Side.Right, 200, 30, 100, taperFirst: true, taperSecond: false));
        var turned = new Vec2(0, -100) + (Vec2.FromAngle(80 * System.Math.PI / 180) * 200);
        var roads = Roads(("a", Line(-90, 0, 90, 0), StreetSnapshotTests.DefaultTemplate()));
        roads["b"] = new JunctionRoad(new Path2(new Segment[] { new LineSeg(bAxis.Start, turned) }), b);
        var point = JunctionGenerator.IntersectionPoints(roads["a"].Axis, roads["b"].Axis).Single();
        Snapshot.Match("junction_lane_after_rotation", Render("Ось «b» повёрнута на 10°: доп. полоса кончается за 2,3 м до точки узла, углы сходятся", roads, new Junction("j", point, new[] { "a", "b" }, 12)));
    }

    [Fact]
    public void CrossWithSideRoad()
    {
        // Улица по умолчанию с боковым проездом справа через перекрёсток: угол — от кромки проезда R 12,
        // островок закрыт торцом в 4 м от кромки пересекаемой; переходы и велопереезды за радиусом.
        var roads = Roads(
            ("a", Line(-100, 0, 100, 0), StreetSnapshotTests.DefaultTemplate()),
            ("b", Line(0, -90, 0, 90), StreetSnapshotTests.DefaultTemplate()));
        var a = roads["a"].Street;
        var road = Generation.SideRoadTests.SideRoad().Create(a, Side.Right, 200, 20, 180);
        roads["a"] = roads["a"] with { Street = Generation.AttachedTests.With(a, road) };
        Snapshot.Match("junction_side_road", Render("Крест 90° по умолчанию, справа боковой проезд через узел: R 12 от проезда, торцы островков, переходы и велопереезды", roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    /// <summary>
    /// Переходы нарисованы осями (SPEC v2 §5): на ветвях улицы «a» — велопереезд сразу за концом радиуса и переход 4 м
    /// вплотную к нему, на ветви «b» сверху — только переход, снизу — ничего.
    /// </summary>
    [Fact]
    public void CrossWithDrawnCrossings()
    {
        var template = StreetSnapshotTests.DefaultTemplate();
        var roads = Roads(("a", Line(-90, 0, 90, 0), template), ("b", Line(0, -90, 0, 90), template));
        var edge = StreetTemplates.EdgeOf(template, Side.Left);
        var reach = (template.TotalWidth / 2) + 3;
        var walk = CrossSidewalkTests.CrossSidewalk() with { Width = 4 };
        var bike = CrossSidewalkTests.BikeCrossing();
        var radiusEnd = edge + 12;
        var a = roads["a"];
        var street = a.Street;
        foreach (var x in new[] { radiusEnd + 4.5, -(radiusEnd + 4.5) })
        {
            street = ElementEdits.Add(a.Axis, street, walk, new Vec2(x, -reach), new Vec2(x, reach)).Street;
        }

        foreach (var x in new[] { radiusEnd + 1.25, -(radiusEnd + 1.25) })
        {
            street = ElementEdits.Add(a.Axis, street, bike, new Vec2(x, -reach), new Vec2(x, reach)).Street;
        }

        roads["a"] = a with { Street = street };
        var b = roads["b"];
        roads["b"] = b with { Street = ElementEdits.Add(b.Axis, b.Street, walk, new Vec2(-reach, radiusEnd + 2), new Vec2(reach, radiusEnd + 2)).Street };
        Snapshot.Match("junction_drawn_crossings", Render(
            "Переходы осями: слева и справа — велопереезд за концом радиуса и переход 4 м за ним, сверху — только переход, снизу — нет",
            roads,
            new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    /// <summary>
    /// Замечание 1а: переход и велопереезд в зоне закругления — кромки, пунктир, зебра и метки велопереезда не
    /// срезаются узлом (предупреждение сдвинуть ось за конец радиуса остаётся).
    /// </summary>
    [Fact]
    public void CrossingsInsideTheJunction()
    {
        var roads = Roads(("a", Line(-90, 0, 90, 0), SampleTemplates.TwoLane()), ("b", Line(0, -90, 0, 90), SampleTemplates.TwoLane()));
        var a = roads["a"];
        var street = ElementEdits.Add(a.Axis, a.Street, CrossSidewalkTests.CrossSidewalk(), new Vec2(12, -15), new Vec2(12, 15)).Street;
        street = ElementEdits.Add(a.Axis, street, CrossSidewalkTests.BikeCrossing(), new Vec2(-12, -15), new Vec2(-12, 15)).Street;
        roads["a"] = a with { Street = street };
        Snapshot.Match("junction_crossings_inside", Render(
            "Переход (справа) и велопереезд (слева) в зоне закругления R=12: зебра и метки не срезаются",
            roads,
            new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    [Fact]
    public void LaneArrowsAtTee()
    {
        // Т-образный узел: главная запад — восток, второстепенная подходит с севера и кончается на оси главной.
        // Линии стрелок поперёк полос: с запада — прямо и налево / прямо; с востока — прямо / прямо и направо
        // (у левой полосы вручную добавлен разворот); с севера — налево / направо. Линия с запада продлена через
        // велодорожку: на её половинах — стрелки в половину, по ходу и навстречу.
        var roads = Roads(
            ("a", Line(-100, 0, 100, 0), StreetSnapshotTests.DefaultTemplate()),
            ("b", Line(0, 100, 0, 0), StreetSnapshotTests.DefaultTemplate()));
        var arrows = LaneArrowsTests.Arrows();
        var a = roads["a"].Street;
        a = ElementEdits.Add(roads["a"].Axis, a, arrows, new Vec2(-45, -0.5), new Vec2(-45, -11)).Street;
        var (withEast, east) = ElementEdits.Add(roads["a"].Axis, a, arrows, new Vec2(45, 0.5), new Vec2(45, 7.5));
        a = ElementEdits.SetManeuver(withEast, east.Id, Side.Left, 0, Maneuver.Straight | Maneuver.UTurn);
        var b = ElementEdits.Add(roads["b"].Axis, roads["b"].Street, arrows, new Vec2(-0.5, 45), new Vec2(-7.5, 45)).Street;
        roads["a"] = roads["a"] with { Street = a };
        roads["b"] = roads["b"] with { Street = b };
        Snapshot.Match("junction_lane_arrows", Render("Стрелки манёвров у Т-узла: по полосам автоматически, у одной полосы — разворот вручную; на велодорожке — в половину", roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    [Fact]
    public void BusLaneThroughCross()
    {
        // Крест: на главной справа полоса ОТ 3,75 м участком через узел; буквы «А» — в начале участка (после отгона)
        // и за зоной перекрёстка.
        var roads = Roads(
            ("a", Line(-100, 0, 100, 0), StreetSnapshotTests.DefaultTemplate()),
            ("b", Line(0, -100, 0, 100), StreetSnapshotTests.DefaultTemplate()));
        var a = roads["a"].Street;
        var edge = StreetTemplates.EdgeOf(a.Template, Side.Right);
        a = ElementEdits.Add(roads["a"].Axis, a, BusLanesTests.BusLane(), new Vec2(-99.5, -edge - 1), new Vec2(99.5, -edge - 1)).Street;
        roads["a"] = roads["a"] with { Street = a };
        Snapshot.Match("junction_bus_lane", Render("Полоса ОТ 3,75 м через перекрёсток: буква «А» в начале и после узла", roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    [Fact]
    public void TramThroughCrossAndTee()
    {
        // Главная с трамваем по центру (полотно 7,5 м, пути через 3,2 м) пересекает улицу по умолчанию: пути — насквозь
        // через узел; дальше вторая улица с трамваем примыкает Т-образно — её пути обрываются у узла.
        var roads = Roads(
            ("a", Line(-100, 0, 100, 0), TramTests.TramTemplate()),
            ("b", Line(0, -100, 0, 100), StreetSnapshotTests.DefaultTemplate()));
        Snapshot.Match("junction_tram_cross", Render("Трамвай по центру: пути проходят перекрёсток насквозь", roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));

        var tee = Roads(
            ("a", Line(-100, 0, 100, 0), StreetSnapshotTests.DefaultTemplate()),
            ("b", Line(0, 100, 0, 0), TramTests.TramTemplate()));
        Snapshot.Match("junction_tram_tee", Render("Трамвайная улица примыкает: пути обрываются у узла (повороты — вручную)", tee, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)));
    }

    [Fact]
    public void TramTurnsAtTee()
    {
        // Обе улицы с трамваем по центру, северная кончается в узле. Повороты вручную, R 40: с западного пути северной
        // (на юг) — направо, на северный путь главной к западу; с южного пути главной (с запада на восток) — налево, на
        // восточный путь северной. Пути северной сняты до касания.
        var roads = Roads(
            ("a", Line(-100, 0, 100, 0), TramTests.TramTemplate()),
            ("b", Line(0, 100, 0, 0), TramTests.TramTemplate()));
        var junction = new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12)
        {
            TramTurns = new[]
            {
                new TramTurn(new TrackRef(1, -1, 0), new TrackRef(0, -1, 1), TramTurn.DefaultRadius),
                new TramTurn(new TrackRef(0, -1, 0), new TrackRef(1, -1, 1), TramTurn.DefaultRadius),
            },
        };
        Snapshot.Match("junction_tram_turns", Render("Повороты трамвая у Т-узла: внутренний R 30, наружный концентрично; пути примыкающей улицы — до касания", roads, junction));
    }

    internal static Path2 Line(double x1, double y1, double x2, double y2) => new(new Segment[] { new LineSeg(new Vec2(x1, y1), new Vec2(x2, y2)) });

    internal static Dictionary<string, JunctionRoad> Roads(params (string Id, Path2 Axis, RoadTemplate Template)[] roads) =>
        roads.ToDictionary(r => r.Id, r => new JunctionRoad(r.Axis, StreetTemplates.NewStreet(r.Id, r.Id, r.Template)));

    internal static string Render(string title, Dictionary<string, JunctionRoad> roads, Junction junction)
    {
        var j = JunctionGenerator.Generate(junction, roads);
        var warnings = new List<string>(j.Warnings);
        var drawn = new List<OutputCurve>();
        foreach (var pair in roads)
        {
            var g = RoadGenerator.Generate(pair.Value.Axis, pair.Value.Street, junctions: new[] { JunctionArms.Of(j, pair.Key) });
            warnings.AddRange(g.Warnings);
            drawn.AddRange(JunctionGeometry.TrimRoad(pair.Key, g.Curves, new[] { j }));
        }

        var scene = new SvgScene(title + (warnings.Count > 0 ? " — ПРЕДУПРЕЖДЕНИЯ: " + string.Join("; ", warnings) : string.Empty));
        foreach (var c in drawn.Concat(j.Curves))
        {
            RoadSnapshotTests.AddCurve(scene, c);
        }

        foreach (var road in roads.Values)
        {
            scene.Add(road.Axis, SvgStyle.Axis);
        }

        scene.AddPoint(j.Point, SvgStyle.Marker);
        return scene.ToSvg(pixelsPerMeter: 5, marginPx: 40);
    }
}
