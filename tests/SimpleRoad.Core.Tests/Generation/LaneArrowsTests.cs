using System;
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
/// Стрелки манёвров (пользователь, 2026-12-07): линия поперёк полос — стрелка на каждой полосе по ходу движения,
/// манёвры по перекрёстку впереди, правка по полосам; любая стрелка помещается в полосу 2,75 м.
/// </summary>
public class LaneArrowsTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    private static readonly MarkingStyle Style = MarkingStyle.Default;

    internal static ElementTemplate Arrows() =>
        ElementTemplate.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "elements", "lane_arrows.json")));

    /// <summary>Улица по умолчанию (по 2 полосы 3,5 м в сторону) с линией стрелок поперёк правой стороны в 150 м.</summary>
    private static (Street Street, string Id) WithArrows(double x = 150, bool bothSides = false, double to = -7.5)
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var (with, e) = ElementEdits.Add(Straight, street, Arrows(), new Vec2(x, bothSides ? 7.5 : -0.5), new Vec2(x, to));
        return (with, e.Id);
    }

    internal static readonly Maneuver[] Sets =
    {
        Maneuver.Straight, Maneuver.Left, Maneuver.Right, Maneuver.SlightLeft, Maneuver.SlightRight, Maneuver.UTurn,
        Maneuver.Straight | Maneuver.Left, Maneuver.Straight | Maneuver.Right, Maneuver.Left | Maneuver.UTurn,
        Maneuver.Straight | Maneuver.Left | Maneuver.Right, Maneuver.Left | Maneuver.Right, Maneuver.Straight | Maneuver.SlightRight,
    };

    [Fact]
    public void EveryArrowFitsTheNarrowestLane()
    {
        // Полоса 2,75 м (пользователь): любое сочетание — не шире 2,1 м, по 0,3 м до линий полосы.
        foreach (var kinds in Sets)
        {
            var (lo, hi) = LaneArrows.Extent(kinds, Style);
            Assert.True(hi - lo <= 2.1 + 1e-9, $"{kinds}: {hi - lo:0.###}");
        }

        var (l, r) = LaneArrows.Extent(Maneuver.Left | Maneuver.Right, Style);
        Near.Equal(2.1, r - l, 1e-9);

        // Отрисованная стрелка (с наконечниками) — в пределах габарита, по центру хвоста.
        foreach (var kinds in Sets)
        {
            var curves = LaneArrows.Shape(kinds, new Vec2(0, 0), new Vec2(0, 1), Style).ToList();
            var xs = curves.SelectMany(c => Outline(c)).Select(p => p.X).ToList();
            Assert.True(xs.Max() - xs.Min() <= 2.1 + 1e-6, $"{kinds}");
            Near.Equal(0, (xs.Max() + xs.Min()) / 2, 1e-6);
            Assert.True(curves.SelectMany(Outline).Max(p => p.Y) <= Style.ArrowLength + 1e-6, $"{kinds}");
        }
    }

    /// <summary>Точки контура линии с шириной (дуги — по точкам).</summary>
    private static Vec2[] Outline(OutputCurve c)
    {
        var path = c.Path;
        return Enumerable.Range(0, 41).SelectMany(i =>
        {
            var s = path.Length * i / 40;
            var w = c.EndWidth is { } end ? c.Width + ((end - c.Width) * s / path.Length) : c.Width;
            var n = path.TangentAt(s).PerpLeft * (w / 2);
            return new[] { path.PointAt(s) + n, path.PointAt(s) - n };
        }).ToArray();
    }

    [Fact]
    public void NoJunctionAheadMeansStraightOnEveryCrossedLane()
    {
        var (street, id) = WithArrows();
        var arrows = LaneArrows.Resolve(Straight, street, street.Elements.Single(e => e.Id == id), null);
        Assert.Equal(2, arrows.Count);
        Assert.All(arrows, a => Assert.Equal((Side.Right, Maneuver.Straight), (a.Side, a.Kinds)));
        Assert.Equal(new[] { 0, 1 }, arrows.Select(a => a.Index).OrderBy(i => i).ToArray());

        // Хвост — середина полосы на линии; ход — по оси (справа — вперёд).
        var first = arrows.Single(a => a.Index == 0);
        Near.Equal(new Vec2(150, -1.75), first.Tail, 1e-6);
        Near.Equal(new Vec2(1, 0), first.Direction, 1e-9);
        Near.Equal(-5.25, arrows.Single(a => a.Index == 1).Tail.Y, 1e-6);
    }

    [Fact]
    public void CrossroadAheadGivesLeftAndRightToOuterLanes()
    {
        var (street, id) = WithArrows();
        var e = street.Elements.Single(x => x.Id == id);

        // Перекрёсток в 190 м: прямо, налево (север), направо (юг) и назад.
        var cross = new JunctionArms(new Vec2(190, 0), new[] { new Vec2(1, 0), new Vec2(0, 1), new Vec2(-1, 0), new Vec2(0, -1) });
        var arrows = LaneArrows.Resolve(Straight, street, e, new[] { cross }).OrderBy(a => a.Index).ToList();
        Assert.Equal(new[] { Maneuver.Straight | Maneuver.Left, Maneuver.Straight | Maneuver.Right }, arrows.Select(a => a.Kinds).ToArray());

        // Т-образный узел, улица в нём кончается: левая полоса — налево, правая — направо.
        var tee = new JunctionArms(new Vec2(190, 0), new[] { new Vec2(-1, 0), new Vec2(0, 1), new Vec2(0, -1) });
        Assert.Equal(new[] { Maneuver.Left, Maneuver.Right }, LaneArrows.Resolve(Straight, street, e, new[] { tee }).OrderBy(a => a.Index).Select(a => a.Kinds).ToArray());

        // Узел позади линии не в счёт; ветвь под 30° — «плавно».
        var behind = new JunctionArms(new Vec2(100, 0), new[] { new Vec2(1, 0), new Vec2(0, 1), new Vec2(-1, 0) });
        Assert.All(LaneArrows.Resolve(Straight, street, e, new[] { behind }), a => Assert.Equal(Maneuver.Straight, a.Kinds));
        var fork = new JunctionArms(new Vec2(190, 0), new[] { new Vec2(1, 0), Vec2.FromAngle(-30 * Math.PI / 180), new Vec2(-1, 0) });
        Assert.Equal(Maneuver.Straight | Maneuver.SlightRight, LaneArrows.Resolve(Straight, street, e, new[] { fork }).Single(a => a.Index == 1).Kinds);
    }

    [Fact]
    public void OncomingLanesLookTheOtherWay()
    {
        // Линия через обе стороны: слева движение к началу оси, узел в 10 м — для них впереди; север для них — направо.
        var (street, id) = WithArrows(bothSides: true);
        var j = new JunctionArms(new Vec2(10, 0), new[] { new Vec2(1, 0), new Vec2(0, 1) });
        var arrows = LaneArrows.Resolve(Straight, street, street.Elements.Single(e => e.Id == id), new[] { j });
        Assert.Equal(4, arrows.Count);
        var left = arrows.Where(a => a.Side == Side.Left).OrderBy(a => a.Index).ToList();
        Assert.All(left, a => Near.Equal(new Vec2(-1, 0), a.Direction, 1e-9));
        Assert.Equal(new[] { Maneuver.Right, Maneuver.Right }, left.Select(a => a.Kinds).ToArray());
        Assert.All(arrows.Where(a => a.Side == Side.Right), a => Assert.Equal(Maneuver.Straight, a.Kinds));
    }

    [Fact]
    public void ExtraLaneAtTheCurbTurnsRightOnly()
    {
        var (street, id) = WithArrows(to: -10.5);
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        street = ElementEdits.Add(Straight, street, AttachedTests.ExtraLane(), new Vec2(100, -edge - 1), new Vec2(199.9, -edge - 1)).Street;
        var cross = new JunctionArms(new Vec2(200, 0), new[] { new Vec2(1, 0), new Vec2(0, 1), new Vec2(-1, 0), new Vec2(0, -1) });
        var arrows = LaneArrows.Resolve(Straight, street, street.Elements.Single(e => e.Id == id), new[] { cross }).OrderBy(a => a.Index).ToList();
        Assert.Equal(3, arrows.Count);
        Assert.Equal(new[] { Maneuver.Straight | Maneuver.Left, Maneuver.Straight, Maneuver.Right }, arrows.Select(a => a.Kinds).ToArray());
    }

    [Fact]
    public void ManualManeuversOverrideAndAreSaved()
    {
        var (street, id) = WithArrows();
        street = ElementEdits.SetManeuver(street, id, Side.Right, 0, Maneuver.Left | Maneuver.UTurn);
        street = ElementEdits.SetManeuver(street, id, Side.Right, 1, Maneuver.None);
        var saved = StreetSerializer.Deserialize(StreetSerializer.Serialize(street));
        Assert.Equal(street.Elements.Single(e => e.Id == id).Cross, saved.Elements.Single(e => e.Id == id).Cross);

        var arrows = LaneArrows.Resolve(Straight, saved, saved.Elements.Single(e => e.Id == id), null).OrderBy(a => a.Index).ToList();
        Assert.Equal((Maneuver.Straight, (Maneuver?)(Maneuver.Left | Maneuver.UTurn)), (arrows[0].Auto, arrows[0].Manual));
        Assert.Equal(Maneuver.None, arrows[1].Kinds);

        // Без стрелки на полосе 2 — на плане только одна стрелка: две ветви — два стержня и два наконечника.
        var g = RoadGenerator.Generate(Straight, saved);
        Assert.Empty(g.Warnings);
        var drawn = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Arrow).ToList();
        Assert.Equal(4, drawn.Count);
        Assert.All(drawn, c => Assert.Equal(OutputLayer.Marking, c.Layer));
        Assert.Equal(2, drawn.Count(c => c.EndWidth == 0));

        // «Авто» — снова автоматически.
        var back = ElementEdits.SetManeuver(saved, id, Side.Right, 0, null);
        Assert.Null(LaneArrows.Resolve(Straight, back, back.Elements.Single(e => e.Id == id), null).Single(a => a.Index == 0).Manual);
    }

    [Fact]
    public void BikePathGetsHalfSizeArrowsBothWays()
    {
        // Линия через всю правую сторону: 2 полосы и велодорожка в два направления (2,5 м, 7,75…10,25 м от оси):
        // на её половинах — по стрелке «прямо» в половину; внешняя — по ходу стороны, у оси — навстречу.
        var (street, id) = WithArrows(to: -12);
        var e = street.Elements.Single(x => x.Id == id);
        var arrows = LaneArrows.Resolve(Straight, street, e, null);
        Assert.Equal(4, arrows.Count);
        var bikes = arrows.Where(a => a.Bike).OrderBy(a => a.Tail.Y).ToList();
        Assert.Equal(2, bikes.Count);
        Assert.All(bikes, a => Assert.Equal((Maneuver.Straight, 1.25), (a.Kinds, a.Width)));
        Near.Equal(new Vec2(150, -9.625), bikes[0].Tail, 1e-6);
        Near.Equal(new Vec2(1, 0), bikes[0].Direction, 1e-9);
        Assert.False(bikes[0].Reverse);
        Near.Equal(new Vec2(150, -8.375), bikes[1].Tail, 1e-6);
        Near.Equal(new Vec2(-1, 0), bikes[1].Direction, 1e-9);
        Assert.True(bikes[1].Reverse);

        // Нарисовано: стрелка «прямо» длиной 2,5 м, стержень 0,15, наконечник 0,35 × 0,5.
        var g = RoadGenerator.Generate(Straight, street);
        Assert.Empty(g.Warnings);
        var drawn = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Arrow && c.Path.Start.Y < -7.75).ToList();
        Assert.Equal(4, drawn.Count);
        var outer = drawn.Where(c => Math.Abs(c.Path.Start.Y + 9.625) < 1e-6).ToList();
        var stem = outer.Single(c => c.EndWidth is null);
        var head = outer.Single(c => c.EndWidth == 0);
        Near.Equal(0.15, stem.Width, 1e-9);
        Near.Equal(0.5, head.Width, 1e-9);
        Near.Equal(0.35, head.Path.Length, 1e-9);
        Near.Equal(150 + (MarkingStyle.Default.ArrowLength / 2), head.Path.End.X, 1e-6);

        // Правка: встречную стрелку убрать — остаётся одна.
        var edited = ElementEdits.SetManeuver(street, id, Side.Right, LaneArrows.BikeIndex(0, reverse: true), Maneuver.None);
        var saved = StreetSerializer.Deserialize(StreetSerializer.Serialize(edited));
        Assert.Equal(2, RoadGenerator.Generate(Straight, saved).Curves.Count(c => c.Role == RoadGenerator.Roles.Arrow && c.Path.Start.Y < -7.75));
    }

    [Fact]
    public void LineOutsideTheCarriagewayWarns()
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        var (with, _) = ElementEdits.Add(Straight, street, Arrows(), new Vec2(150, -edge - 7), new Vec2(150, -edge - 9));
        Assert.Contains(RoadGenerator.Generate(Straight, with).Warnings, w => w.Contains("не пересекает полос"));
    }

    [Fact]
    public void AssignSplitsTurnsWithoutStraight()
    {
        // Три полосы, прямо нельзя: левая половина налево, правая направо.
        Assert.Equal(new[] { Maneuver.Left, Maneuver.Left, Maneuver.Right }, LaneArrows.Assign(new[] { false, false, false }, Maneuver.Left | Maneuver.Right).ToArray());

        // Одна полоса — все манёвры; разворот сам не появляется.
        Assert.Equal(Maneuver.Straight | Maneuver.Left | Maneuver.Right, LaneArrows.Assign(new[] { false }, Maneuver.Straight | Maneuver.Left | Maneuver.Right).Single());
    }
}
