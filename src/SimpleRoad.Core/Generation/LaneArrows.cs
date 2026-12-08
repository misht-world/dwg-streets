using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

/// <summary>Узел, в который входит улица: точка и направления ветвей от неё (единичные векторы).</summary>
public sealed record JunctionArms(Vec2 Point, IReadOnlyList<Vec2> Directions)
{
    /// <summary>
    /// Длина зоны узла по оси улицы от точки узла: +1 — к концу оси, −1 — к началу (там кончаются обрезки узла).
    /// Нет записи — ветви нет (ось кончается в узле).
    /// </summary>
    public IReadOnlyDictionary<int, double> Reach { get; init; } = new Dictionary<int, double>();

    /// <summary>Линии узла до сопряжений с велопереездами (<see cref="JunctionGeometry.CornerCurves"/>).</summary>
    public IReadOnlyList<OutputCurve> Corners { get; init; } = System.Array.Empty<OutputCurve>();

    /// <summary>Узел для улицы <paramref name="roadId"/>: ветви и длины зоны узла по её оси.</summary>
    public static JunctionArms Of(JunctionGeometry g, string roadId) =>
        new(g.Point, g.Arms)
        {
            Reach = g.Trims.TryGetValue(roadId, out var trim) ? trim.Arms.ToDictionary(p => p.Key, p => p.Value.Reach) : new Dictionary<int, double>(),
            Corners = g.CornerCurves,
        };
}

/// <summary>
/// Стрелка на полосе: сторона и номер полосы от основной оси (0 — левая по ходу), ширина полосы, манёвры
/// автоматически и вручную, хвост (середина полосы на линии стрелок) и направление движения.
/// Велодорожка — отрицательный номер (<see cref="LaneArrows.BikeIndex"/>).
/// </summary>
public sealed record LaneArrow(Side Side, int Index, double Width, Maneuver Auto, Maneuver? Manual, Vec2 Tail, Vec2 Direction)
{
    /// <summary>Что рисуется: заданное вручную, иначе автоматическое.</summary>
    public Maneuver Kinds => Manual ?? Auto;

    /// <summary>Стрелка на велодорожке (рисуется в масштабе <see cref="MarkingStyle.BikeArrowScale"/>).</summary>
    public bool Bike => Index < 0;

    /// <summary>Велодорожка в два направления: стрелка встречной половины (у основной оси).</summary>
    public bool Reverse => Bike && (-Index - 1) % 2 == 1;
}

/// <summary>
/// Стрелки манёвров (пользователь, 2026-12-07): линия поперёк полос — на каждой пересечённой полосе стрелка по ходу
/// движения, хвостом на линии, по середине полосы. Манёвры — по перекрёстку впереди: левая полоса — прямо и налево,
/// правая — прямо и направо, средние — прямо; доп. полоса у кромки — только направо; разворот сам не ставится; узла
/// впереди нет — прямо. Ветвь под углом меньше 45° к ходу — «плавно». Правка по полосам — <see cref="CrossPlacement.Maneuvers"/>.
/// Стрелка — стержень (линия с шириной) и наконечник (сужение до нуля); любое сочетание не шире 2,1 м.
/// </summary>
public static class LaneArrows
{
    /// <summary>Ветвь в пределах этого угла от хода — прямо, градусы.</summary>
    public const double StraightAngle = 20;

    /// <summary>Ветвь в пределах этого угла от хода (и не прямо) — плавный поворот, градусы.</summary>
    public const double SlightAngle = 45;

    /// <summary>Ветвь дальше этого угла от хода — та, по которой приехали, градусы.</summary>
    private const double BackAngle = 160;

    /// <summary>Шаг поиска полос по линии стрелок, м (границы уточняются делением пополам).</summary>
    private const double Sample = 0.05;

    /// <summary>Отрезок линии в полосе короче этого — полоса не пересечена (задета краем), м.</summary>
    private const double MinRun = 0.5;

    /// <summary>Зазор от стрелки до линии полосы, м: шире — предупреждение.</summary>
    private const double LaneMargin = 0.1;

    /// <summary>Поворот: радиус изгиба по оси стержня и вынос до наконечника, м.</summary>
    private const double TurnRadius = 0.3;

    private const double TurnReach = 0.05;

    /// <summary>Поворот начинается на этом расстоянии от острия прямой ветви, м.</summary>
    private const double TurnFromTip = 1.8;

    /// <summary>Плавный поворот: излом на этом расстоянии от острия, длина и угол ветви.</summary>
    private const double SlightFromTip = 2.2;

    private const double SlightLength = 1.3;

    private const double SlightDegrees = 30;

    /// <summary>Разворот: радиус, верх петли от острия (с «налево» — ниже, чтобы не задевать ветку налево).</summary>
    private const double UTurnRadius = 0.4;

    private const double UTurnFromTip = 1.6;

    private const double UTurnWithLeftFromTip = 2.4;

    private const double UTurnDrop = 0.2;

    /// <summary>Стрелки линии <paramref name="e"/> по полосам; линия вне улицы или не пересекает полос — пусто.</summary>
    public static IReadOnlyList<LaneArrow> Resolve(Path2 main, Street street, StreetElement e, IReadOnlyList<JunctionArms>? junctions, CrossSection? cs = null)
    {
        if (e.Attach != AttachKind.Arrows || e.Cross is not { } c || CrossSidewalks.Axis(main, e) is not { } line)
        {
            return Array.Empty<LaneArrow>();
        }

        cs ??= CrossSection.Build(ElementAxes.Rounded(main, street, new List<Issue>()), main.Length);
        var lanes = cs.Left.Concat(cs.Right).Where(x => x.Type == ElementType.Carriageway && !IsPocket(street, x)).ToList();
        var bikes = cs.Left.Concat(cs.Right).Where(x => x.Type == ElementType.Bike).ToList();
        var crossed = lanes.Concat(bikes).ToList();
        Slot? At(double t)
        {
            var (s, offset, _) = OffsetProfile.Project(main, line.PointAt(t), c.S);
            return crossed.FirstOrDefault(x => x.Width.At(s) > Tolerance.Eps && Between(offset, x.InnerOffset.At(s), x.OuterOffset.At(s)));
        }

        // Отрезки линии по полосам: границы — где меняется полоса.
        var runs = new List<(Slot Slot, double From, double To)>();
        var steps = Math.Max(1, (int)Math.Ceiling(line.Length / Sample));
        var (prev, from, tPrev) = (At(0), 0.0, 0.0);
        for (var i = 1; i <= steps; i++)
        {
            var t = line.Length * i / steps;
            var slot = At(t);
            if (slot == prev)
            {
                tPrev = t;
                continue;
            }

            var (a, b) = (tPrev, t);
            for (var k = 0; k < 30; k++)
            {
                var m = (a + b) / 2;
                (a, b) = At(m) == prev ? (m, b) : (a, m);
            }

            var edge = (a + b) / 2;
            if (prev is not null)
            {
                runs.Add((prev, from, edge));
            }

            (prev, from, tPrev) = (slot, edge, t);
        }

        if (prev is not null)
        {
            runs.Add((prev, from, line.Length));
        }

        var result = new List<LaneArrow>();
        foreach (var (slot, a0, b0) in runs.Where(r => r.To - r.From >= MinRun))
        {
            var (s, _, _) = OffsetProfile.Project(main, line.PointAt((a0 + b0) / 2), c.S);
            if (slot.Type == ElementType.Bike)
            {
                result.AddRange(BikeArrows(main, c, bikes, slot, s));
                continue;
            }

            var roadway = Roadway(street, lanes, slot, s);
            var index = roadway.Count == 0 ? 0 : SideIndex(lanes, slot, s);
            var dir = slot.Side == Side.Right ? 1.0 : -1.0;
            var available = Available(main, s, dir, junctions);
            var auto = Assign(roadway.Select(x => IsExtraLane(street, x)).ToList(), available);
            var position = roadway.IndexOf(slot);
            var center = (slot.InnerOffset.At(s) + slot.OuterOffset.At(s)) / 2;
            var manual = c.Maneuvers.FirstOrDefault(m => m.Side == slot.Side && m.Index == index)?.Kinds;
            result.Add(new LaneArrow(
                slot.Side,
                index,
                slot.Width.At(s),
                position >= 0 ? auto[position] : Maneuver.Straight,
                manual,
                main.PointAt(s) + (main.TangentAt(s).PerpLeft * center),
                main.TangentAt(s) * dir));
        }

        return result;
    }

    /// <summary>
    /// Номер стрелки велодорожки: <paramref name="k"/> — какая по счёту велодорожка стороны от основной оси,
    /// <paramref name="reverse"/> — встречная половина двусторонней. Отрицательный, чтобы не путать с полосами.
    /// </summary>
    public static int BikeIndex(int k, bool reverse) => -(1 + (2 * k) + (reverse ? 1 : 0));

    /// <summary>
    /// Велодорожка (пользователь, 2026-12-07): стрелка «прямо» той же формы в половину по ходу движения стороны; в два
    /// направления — по стрелке на каждой половине: внешняя — по ходу стороны, у основной оси — навстречу (правостороннее
    /// движение).
    /// </summary>
    private static IEnumerable<LaneArrow> BikeArrows(Path2 main, CrossPlacement c, List<Slot> bikes, Slot slot, double s)
    {
        var k = bikes.Count(x => x.Side == slot.Side && x.Width.At(s) > Tolerance.Eps && x.Order < slot.Order);
        var (inner, outer) = (slot.InnerOffset.At(s), slot.OuterOffset.At(s));
        var dir = slot.Side == Side.Right ? 1.0 : -1.0;
        var halves = slot.Attr.Element.Bidirectional
            ? new[] { (Reverse: false, Center: inner + (0.75 * (outer - inner)), Width: slot.Width.At(s) / 2), (Reverse: true, Center: inner + (0.25 * (outer - inner)), Width: slot.Width.At(s) / 2) }
            : new[] { (Reverse: false, Center: (inner + outer) / 2, Width: slot.Width.At(s)) };
        foreach (var h in halves)
        {
            var index = BikeIndex(k, h.Reverse);
            yield return new LaneArrow(
                slot.Side,
                index,
                h.Width,
                Maneuver.Straight,
                c.Maneuvers.FirstOrDefault(m => m.Side == slot.Side && m.Index == index)?.Kinds,
                main.PointAt(s) + (main.TangentAt(s).PerpLeft * h.Center),
                main.TangentAt(s) * (h.Reverse ? -dir : dir));
        }
    }

    /// <summary>Стрелки всех линий улицы на плане (слой разметки).</summary>
    internal static void Apply(Path2 main, Street street, CrossSection cs, IReadOnlyList<JunctionArms>? junctions, List<OutputCurve> output, List<Issue> warnings, MarkingStyle style)
    {
        foreach (var e in street.Elements.Where(x => x.Attach == AttachKind.Arrows))
        {
            var arrows = Resolve(main, street, e, junctions, cs);
            if (arrows.Count == 0)
            {
                warnings.Add($"Стрелки {e.Id}: линия не пересекает полос проезжей части и велодорожек — стрелок нет.");
                continue;
            }

            foreach (var a in arrows.Where(x => x.Kinds != Maneuver.None))
            {
                var scale = a.Bike ? style.BikeArrowScale : 1;
                var (lo, hi) = Extent(a.Kinds, style, scale);
                if (hi - lo > a.Width - (2 * LaneMargin) + Tolerance.Eps)
                {
                    var where = a.Bike ? "велодорожка" : FormattableString.Invariant($"полоса {a.Index + 1}");
                    warnings.Add(Issue.Near(FormattableString.Invariant($"Стрелки {e.Id}: стрелка {hi - lo:0.##} м шире полосы {a.Width:0.##} м ({(a.Side == Side.Left ? "слева" : "справа")}, {where})."), a.Tail));
                }

                output.AddRange(Shape(a.Kinds, a.Tail, a.Direction, style, scale));
            }
        }
    }

    /// <summary>
    /// Стрелка на плане: хвост в <paramref name="tail"/>, ход — <paramref name="direction"/>; габарит поперёк хода — по
    /// центру хвоста. <paramref name="scale"/> — та же форма в масштабе (велодорожка — в половину).
    /// </summary>
    public static IEnumerable<OutputCurve> Shape(Maneuver kinds, Vec2 tail, Vec2 direction, MarkingStyle style, double scale = 1)
    {
        var forward = direction.Normalized();
        var right = -forward.PerpLeft;
        var (lo, hi) = Extent(kinds, style);
        var shift = -(lo + hi) / 2;
        Vec2 World(Vec2 p) => tail + (right * ((p.X + shift) * scale)) + (forward * (p.Y * scale));

        foreach (var branch in Branches(kinds, style))
        {
            var segments = new List<Segment>();
            for (var i = 0; i + 1 < branch.Points.Count; i++)
            {
                var (p, q, bulge) = (World(branch.Points[i]), World(branch.Points[i + 1]), branch.Bulges[i]);
                segments.Add(Math.Abs(bulge) > Tolerance.Eps ? ArcSeg.FromBulge(p, q, bulge) : new LineSeg(p, q));
            }

            yield return new OutputCurve(new Path2(segments), OutputLayer.Marking, RoadGenerator.Roles.Arrow) { Width = style.ArrowStem * scale };

            var (baseLocal, toward) = (branch.Points[branch.Points.Count - 1], branch.Head);
            var b = World(baseLocal);
            var tip = World(baseLocal + (toward * style.ArrowHeadLength));
            yield return new OutputCurve(new Path2(new Segment[] { new LineSeg(b, tip) }), OutputLayer.Marking, RoadGenerator.Roles.Arrow)
            {
                Width = style.ArrowHeadWidth * scale,
                EndWidth = 0,
            };
        }
    }

    /// <summary>Габарит стрелки поперёк хода (вправо — плюс) до центровки, м; <paramref name="scale"/> — как в <see cref="Shape"/>.</summary>
    public static (double Lo, double Hi) Extent(Maneuver kinds, MarkingStyle style, double scale)
    {
        var (lo, hi) = Extent(kinds, style);
        return (lo * scale, hi * scale);
    }

    /// <summary>Габарит стрелки поперёк хода (вправо — плюс) до центровки, м.</summary>
    public static (double Lo, double Hi) Extent(Maneuver kinds, MarkingStyle style)
    {
        var xs = new List<double> { -style.ArrowStem / 2, style.ArrowStem / 2 };
        foreach (var b in Branches(kinds, style))
        {
            xs.AddRange(b.Points.SelectMany(p => new[] { p.X - (style.ArrowStem / 2), p.X + (style.ArrowStem / 2) }));
            var basePoint = b.Points[b.Points.Count - 1];
            var across = b.Head.PerpLeft * (style.ArrowHeadWidth / 2);
            xs.AddRange(new[] { (basePoint + across).X, (basePoint - across).X, (basePoint + (b.Head * style.ArrowHeadLength)).X });
        }

        return (xs.Min(), xs.Max());
    }

    /// <summary>Ветвь стрелки в своей системе (x — вправо, y — по ходу, хвост в 0): вершины, выпуклости, направление наконечника.</summary>
    private sealed record Branch(IReadOnlyList<Vec2> Points, IReadOnlyList<double> Bulges, Vec2 Head);

    private static IEnumerable<Branch> Branches(Maneuver kinds, MarkingStyle st)
    {
        var length = st.ArrowLength;
        var quarter = Math.Tan(Math.PI / 8);
        foreach (var m in Maneuvers.All.Where(m => (kinds & m) != 0))
        {
            switch (m)
            {
                case Maneuver.Straight:
                    yield return new Branch(new[] { new Vec2(0, 0), new Vec2(0, length - st.ArrowHeadLength) }, new[] { 0.0 }, new Vec2(0, 1));
                    break;
                case Maneuver.Left or Maneuver.Right:
                {
                    var k = m == Maneuver.Left ? -1.0 : 1.0;
                    var y = length - TurnFromTip;
                    yield return new Branch(
                        new[] { new Vec2(0, 0), new Vec2(0, y), new Vec2(k * TurnRadius, y + TurnRadius), new Vec2(k * (TurnRadius + TurnReach), y + TurnRadius) },
                        new[] { 0.0, -k * quarter, 0.0 },
                        new Vec2(k, 0));
                    break;
                }

                case Maneuver.SlightLeft or Maneuver.SlightRight:
                {
                    var k = m == Maneuver.SlightLeft ? -1.0 : 1.0;
                    var y = length - SlightFromTip;
                    var a = SlightDegrees * Math.PI / 180;
                    var head = new Vec2(k * Math.Sin(a), Math.Cos(a));
                    yield return new Branch(new[] { new Vec2(0, 0), new Vec2(0, y), new Vec2(0, y) + (head * SlightLength) }, new[] { 0.0, 0.0 }, head);
                    break;
                }

                case Maneuver.UTurn:
                {
                    var y = length - ((kinds & Maneuver.Left) != 0 ? UTurnWithLeftFromTip : UTurnFromTip) - UTurnRadius;
                    var x = -2 * UTurnRadius;
                    yield return new Branch(
                        new[] { new Vec2(0, 0), new Vec2(0, y), new Vec2(x, y), new Vec2(x, y - UTurnDrop) },
                        new[] { 0.0, 1.0, 0.0 },
                        new Vec2(0, -1));
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Манёвры по полосам одной проезжей части (слева направо по ходу): доп. полосы у кромки — направо; левая из
    /// остальных — прямо и налево, правая — прямо и направо (если нет доп. полосы направо), средние — прямо. Прямо
    /// нельзя — левая половина налево, правая направо. Разворот сам не ставится.
    /// </summary>
    public static IReadOnlyList<Maneuver> Assign(IReadOnlyList<bool> extraLane, Maneuver available)
    {
        var count = extraLane.Count;
        var result = new Maneuver[count];
        var straight = available & Maneuver.Straight;
        var left = available & (Maneuver.Left | Maneuver.SlightLeft);
        var right = available & (Maneuver.Right | Maneuver.SlightRight);
        if (straight == 0 && left == 0 && right == 0)
        {
            return Enumerable.Repeat(Maneuver.Straight, count).ToList();
        }

        // Доп. полосы у правой кромки — только направо (если направо есть куда).
        var dedicated = new bool[count];
        for (var i = count - 1; i >= 0 && extraLane[i] && right != 0; i--)
        {
            dedicated[i] = true;
            result[i] = right;
        }

        var main = Enumerable.Range(0, count).Where(i => !dedicated[i]).ToList();
        var hasDedicated = main.Count < count;
        for (var j = 0; j < main.Count; j++)
        {
            var k = straight;
            if (j == 0)
            {
                k |= left;
            }

            if (j == main.Count - 1 && !hasDedicated)
            {
                k |= right;
            }

            if (k == 0)
            {
                k = j < main.Count / 2.0 ? (left != 0 ? left : right) : (right != 0 ? right : left);
            }

            result[main[j]] = k;
        }

        return result;
    }

    /// <summary>Куда можно поехать на ближайшем узле впереди (по ходу <paramref name="dir"/>); узла нет — прямо.</summary>
    public static Maneuver Available(Path2 main, double s, double dir, IReadOnlyList<JunctionArms>? junctions)
    {
        (double S, JunctionArms J)? best = null;
        foreach (var j in junctions ?? Array.Empty<JunctionArms>())
        {
            var (sj, offset, _) = OffsetProfile.Project(main, j.Point);
            var ahead = (sj - s) * dir;
            if (Math.Abs(offset) <= JunctionGenerator.PointTolerance && ahead > Tolerance.Eps && (best is null || ahead < (best.Value.S - s) * dir))
            {
                best = (sj, j);
            }
        }

        if (best is not { } found)
        {
            return Maneuver.Straight;
        }

        var travel = main.TangentAt(found.S) * dir;
        var result = Maneuver.None;
        foreach (var d in found.J.Directions)
        {
            var angle = Math.Atan2(travel.Cross(d), travel.Dot(d)) * 180 / Math.PI;
            var abs = Math.Abs(angle);
            if (abs >= BackAngle)
            {
                continue;
            }

            result |= abs <= StraightAngle ? Maneuver.Straight
                : angle > 0 ? (abs < SlightAngle ? Maneuver.SlightLeft : Maneuver.Left)
                : (abs < SlightAngle ? Maneuver.SlightRight : Maneuver.Right);
        }

        return result == Maneuver.None ? Maneuver.Straight : result;
    }

    /// <summary>Полосы проезжей части, где <paramref name="slot"/>, в месте <paramref name="s"/> слева направо по ходу.</summary>
    private static List<Slot> Roadway(Street street, List<Slot> lanes, Slot slot, double s)
    {
        var sideRoad = SideRoadOf(street, slot);
        return lanes
            .Where(x => x.Side == slot.Side && x.Width.At(s) > Tolerance.Eps && SideRoadOf(street, x) == sideRoad)
            .OrderBy(x => x.Order)
            .ToList();
    }

    /// <summary>Номер полосы на своей стороне от основной оси (0 — у оси).</summary>
    private static int SideIndex(List<Slot> lanes, Slot slot, double s) =>
        lanes.Count(x => x.Side == slot.Side && x.Width.At(s) > Tolerance.Eps && x.Order < slot.Order);

    private static StreetElement? OwnerOf(Street street, Slot slot) =>
        slot.Attr.ElementId is { } id ? street.Elements.FirstOrDefault(x => x.Id == id) : null;

    private static string? SideRoadOf(Street street, Slot slot) =>
        OwnerOf(street, slot) is { Attach: AttachKind.SideRoad } e ? e.Id : null;

    private static bool IsExtraLane(Street street, Slot slot) => OwnerOf(street, slot)?.Attach == AttachKind.ExtraLane;

    private static bool IsPocket(Street street, Slot slot) => OwnerOf(street, slot)?.Attach is AttachKind.Pocket;

    private static bool Between(double x, double a, double b) =>
        x >= Math.Min(a, b) - Tolerance.Eps && x <= Math.Max(a, b) + Tolerance.Eps;
}
