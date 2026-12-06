using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

/// <summary>Дорога, входящая в узел: ось и модель.</summary>
public sealed record JunctionRoad(Path2 Axis, Street Street);

/// <summary>Угол узла между двумя соседними ветвями (против часовой).</summary>
/// <param name="Key">Ключ ветви, слева от которой угол (<see cref="Junction.CornerKey"/>).</param>
/// <param name="StartAngle">Направление ветви, от которой угол отсчитывается против часовой, рад.</param>
/// <param name="Angle">Угол между ветвями, рад.</param>
/// <param name="Radius">Радиус сопряжения кромок проезжей части; 0 — угол без сопряжения (прямой или внешний).</param>
/// <param name="Curb">Дуга сопряжения кромок проезжей части; <c>null</c> — не построена.</param>
public sealed record JunctionCorner(string Key, double StartAngle, double Angle, double Radius, ArcSeg? Curb)
{
    /// <summary>Лежит ли направление <paramref name="direction"/> (угол от точки узла) внутри угла.</summary>
    public bool Contains(double direction) => Angles.Normalize(direction - StartAngle) < Angle;
}

/// <summary>Результат построения узла: собственные линии узла и обрезка ветвей.</summary>
public sealed record JunctionGeometry(
    Vec2 Point,
    IReadOnlyList<OutputCurve> Curves,
    IReadOnlyDictionary<string, RoadTrim> Trims,
    IReadOnlyList<JunctionCorner> Corners,
    IReadOnlyList<string> Warnings)
{
    /// <summary>Угол узла, в котором лежит точка <paramref name="p"/>; <c>null</c> — углов нет.</summary>
    public JunctionCorner? CornerAt(Vec2 p) =>
        p.AlmostEquals(Point) ? null : Corners.FirstOrDefault(c => c.Contains((p - Point).Angle));

    /// <summary>Линии дороги <paramref name="roadId"/> после обрезки всеми узлами <paramref name="junctions"/>.</summary>
    public static IReadOnlyList<OutputCurve> TrimRoad(string roadId, IReadOnlyList<OutputCurve> curves, IEnumerable<JunctionGeometry> junctions)
    {
        var result = curves;
        foreach (var j in junctions)
        {
            if (j.Trims.TryGetValue(roadId, out var trim))
            {
                result = trim.Apply(result);
            }
        }

        return result;
    }
}

/// <summary>
/// Перекрёсток в одном уровне. Для каждой пары соседних ветвей — сопряжение кромок проезжей части радиусом R
/// и концентричные (при разных поперечниках — собственные) дуги для газонов и тротуаров за углом;
/// линии ветвей обрезаются в точках касания, разметка и разделительные — у начала закругления (разделительная закрывается торцом).
/// Поперечник в зоне узла считается постоянным (берётся у точки пересечения осей).
/// </summary>
public static class JunctionGenerator
{
    /// <summary>Ось дальше этого от точки узла — дорога в узел не входит, м.</summary>
    public const double PointTolerance = 1.0;

    /// <summary>Хвост оси за узлом короче этого — ветви нет (ось заканчивается в узле), м.</summary>
    public const double EndTolerance = 1.0;

    /// <summary>Отклонение от развёрнутого угла, при котором угол считается прямым продолжением, рад (3°).</summary>
    private const double StraightTolerance = 3 * Math.PI / 180;

    /// <summary>Самый острый угол между ветвями, для которого строится сопряжение, рад (10°).</summary>
    private const double MinAngle = 10 * Math.PI / 180;

    /// <summary>Где снимается поперечник ветви: отступ от точки узла по ветви, м.</summary>
    private const double Probe = 0.5;

    /// <summary>Дуга меньше этого радиуса не строится — линии сходятся в точке, м.</summary>
    private const double MinRadius = 0.05;

    public static JunctionGeometry Generate(Junction junction, IReadOnlyDictionary<string, JunctionRoad> roads)
    {
        var warnings = new List<string>();
        var curves = new List<OutputCurve>();
        var corners = new List<JunctionCorner>();
        var found = new List<(int Index, string Id, JunctionRoad Street)>();
        for (var i = 0; i < junction.RoadIds.Count; i++)
        {
            if (roads.TryGetValue(junction.RoadIds[i], out var r))
            {
                found.Add((i, junction.RoadIds[i], r));
            }
            else
            {
                warnings.Add($"Узел: дорога {i + 1} не найдена (ось удалена?).");
            }
        }

        var empty = new Dictionary<string, RoadTrim>();
        if (found.Count < 2)
        {
            warnings.Add("Узел: меньше двух дорог, не построен.");
            return new JunctionGeometry(junction.Point, curves, empty, corners, warnings);
        }

        var point = FindPoint(junction.Point, found[0].Street.Axis, found[1].Street.Axis);
        var arms = new List<Arm>();
        var trims = new Dictionary<string, RoadTrim>();
        foreach (var (index, id, road) in found)
        {
            var axis = road.Axis;
            var d0 = axis.ClosestParameter(point);
            if (axis.PointAt(d0).DistanceTo(point) > PointTolerance)
            {
                warnings.Add($"Узел: ось дороги {index + 1} не проходит через точку узла, дорога пропущена.");
                continue;
            }

            CrossSection cs;
            try
            {
                cs = CrossSection.Build(ElementAxes.Rounded(axis, road.Street, new List<string>()), axis.Length);
            }
            catch (GeometryException ex)
            {
                warnings.Add($"Узел: дорога {index + 1}: {ex.Message}");
                continue;
            }

            var trim = new RoadTrim(id, axis, d0, point);
            trims[id] = trim;
            foreach (var dir in new[] { -1, 1 })
            {
                var available = dir > 0 ? axis.Length - d0 : d0;
                if (available > EndTolerance)
                {
                    var arm = new Arm(index, road, cs, d0, dir, trim);
                    arms.Add(arm);
                    trim.Arms[dir] = arm.Trim;
                }
            }
        }

        if (arms.Count < 2)
        {
            warnings.Add("Узел: меньше двух ветвей, не построен.");
            return new JunctionGeometry(point, curves, empty, corners, warnings);
        }

        arms.Sort((a, b) => a.Angle.CompareTo(b.Angle));
        for (var i = 0; i < arms.Count; i++)
        {
            var a = arms[i];
            var b = arms[(i + 1) % arms.Count];
            var angle = Angles.Normalize(b.Angle - a.Angle);
            if (arms.Count == 1 || angle <= Tolerance.Eps)
            {
                angle = Angles.TwoPi;
            }

            corners.Add(Corner(junction, a, b, angle, curves, warnings));
        }

        foreach (var arm in arms)
        {
            Interior(arm, arms, curves);
        }

        foreach (var arm in arms)
        {
            Crossings(arm, arms, curves);
        }

        return new JunctionGeometry(point, curves, trims, corners, warnings);
    }

    // ---------------- точка узла ----------------

    /// <summary>Пересечение осей, ближайшее к сохранённой точке; если оси не пересекаются — конец одной оси у другой.</summary>
    private static Vec2 FindPoint(Vec2 stored, Path2 a, Path2 b)
    {
        var candidates = IntersectionPoints(a, b);
        return candidates.Count == 0 ? a.PointAt(a.ClosestParameter(stored)) : candidates.OrderBy(c => c.DistanceTo(stored)).First();
    }

    /// <summary>
    /// Возможные точки узла двух осей: их пересечения и концы одной оси, лежащие на другой (с допуском <see cref="PointTolerance"/>).
    /// </summary>
    public static IReadOnlyList<Vec2> IntersectionPoints(Path2 a, Path2 b)
    {
        var candidates = new List<Vec2>();
        void Add(Vec2 p)
        {
            if (!candidates.Any(c => c.DistanceTo(p) <= PointTolerance))
            {
                candidates.Add(p);
            }
        }

        foreach (var seg in a.Segments)
        {
            foreach (var s in b.IntersectionParameters(seg))
            {
                Add(b.PointAt(s));
            }
        }

        foreach (var (from, to) in new[] { (a, b), (b, a) })
        {
            foreach (var end in new[] { from.Start, from.End })
            {
                var foot = to.PointAt(to.ClosestParameter(end));
                if (foot.DistanceTo(end) <= PointTolerance)
                {
                    Add(foot);
                }
            }
        }

        return candidates;
    }

    // ---------------- углы ----------------

    private static JunctionCorner Corner(Junction junction, Arm a, Arm b, double angle, List<OutputCurve> curves, List<string> warnings)
    {
        var key = Junction.CornerKey(a.RoadIndex, a.Dir);
        var radius = junction.RadiusAt(key);
        var label = string.Format(CultureInfo.InvariantCulture, "Узел, угол {0:0}°", angle * 180 / Math.PI);

        // Прямое продолжение (ветви одной оси или стык двух осей по прямой): линии идут насквозь.
        if (Math.Abs(angle - Math.PI) <= StraightTolerance)
        {
            return new JunctionCorner(key, a.Angle, angle, 0, null);
        }

        var sideA = a.LeftSide;
        var sideB = b.RightSide;
        var levelsA = a.Levels(sideA);
        var levelsB = b.Levels(sideB);
        if (levelsA is null || levelsB is null)
        {
            warnings.Add($"{label}: у одной из ветвей нет проезжей части с этой стороны, угол пропущен.");
            return new JunctionCorner(key, a.Angle, angle, 0, null);
        }

        var (pairs, unmatchedA, unmatchedB) = Match(levelsA, levelsB);
        if (angle > Math.PI)
        {
            Outer(a, levelsA, b, levelsB, pairs, curves);
            return new JunctionCorner(key, a.Angle, angle, 0, null);
        }

        if (angle < MinAngle)
        {
            warnings.Add($"{label}: слишком острый, сопряжение не построено.");
            return new JunctionCorner(key, a.Angle, angle, 0, null);
        }

        if (!(radius > 0))
        {
            warnings.Add($"{label}: радиус не задан, сопряжение не построено.");
            return new JunctionCorner(key, a.Angle, angle, 0, null);
        }

        ArcSeg? curb = null;
        double curbA = 0, curbB = 0;
        foreach (var (ia, ib) in pairs)
        {
            var la = levelsA[ia];
            var lb = levelsB[ib];
            // Линии снаружи от кромки ближе к углу квартала: концентричная дуга меньше на их удаление от кромки.
            var r = Math.Max(0, radius - ((la.Depth + lb.Depth) / 2));
            var fillet = Fillet(a, la.Offset, b, lb.Offset, r);
            if (fillet is not { } f)
            {
                if (ia == 0)
                {
                    warnings.Add(string.Format(CultureInfo.InvariantCulture, "{0}: радиус {1:0.##} м не вписывается между ветвями, угол пропущен.", label, radius));
                    return new JunctionCorner(key, a.Angle, angle, radius, null);
                }

                warnings.Add($"{label}: не построена дуга {la.Type} — линия обрезана у кромки.");
                a.Trim.On(sideA).Add(Math.Abs(la.Offset), curbA);
                b.Trim.On(sideB).Add(Math.Abs(lb.Offset), curbB);
                continue;
            }

            if (ia == 0)
            {
                curb = f.Arc;
                curbA = f.TA;
                curbB = f.TB;
                a.Trim.On(sideA).CurbT = curbA;
                b.Trim.On(sideB).CurbT = curbB;
                CheckConstant(a, sideA, levelsA, curbA, label, warnings);
                CheckConstant(b, sideB, levelsB, curbB, label, warnings);
            }

            a.Trim.On(sideA).Add(Math.Abs(la.Offset), f.TA);
            b.Trim.On(sideB).Add(Math.Abs(lb.Offset), f.TB);
            if ((la.Layer ?? lb.Layer) is { } layer && f.Arc is { } arcPart)
            {
                curves.Add(new OutputCurve(new Path2(new[] { arcPart }), layer, RoadGenerator.Roles.Corner));
            }
        }

        // Элементы, которых нет у соседней ветви (например, газон), обрываются у начала закругления и закрываются торцом.
        Unmatched(a, sideA, levelsA, unmatchedA, curbA, curves);
        Unmatched(b, sideB, levelsB, unmatchedB, curbB, curves);
        return new JunctionCorner(key, a.Angle, angle, radius, curb);
    }

    private static void Unmatched(Arm arm, Side side, IReadOnlyList<Level> levels, IEnumerable<int> unmatched, double t, List<OutputCurve> curves)
    {
        foreach (var k in unmatched)
        {
            arm.Trim.On(side).Add(Math.Abs(levels[k].Offset), t);
            if (levels[k].Layer is { } layer && arm.Within(t))
            {
                var d = arm.D0 + (arm.Dir * t);
                curves.Add(new OutputCurve(
                    new Path2(new[] { new LineSeg(arm.Alignment.PointAt(d, levels[k - 1].Offset), arm.Alignment.PointAt(d, levels[k].Offset)) }),
                    layer,
                    RoadGenerator.Roles.Cap));
            }
        }
    }

    /// <summary>Внешний угол (больше 180°): линии продлеваются или обрезаются до взаимного пересечения.</summary>
    private static void Outer(Arm a, IReadOnlyList<Level> levelsA, Arm b, IReadOnlyList<Level> levelsB, List<(int A, int B)> pairs, List<OutputCurve> curves)
    {
        foreach (var (ia, ib) in pairs)
        {
            var pa = a.Alignment.PointAt(a.D0, levelsA[ia].Offset);
            var pb = b.Alignment.PointAt(b.D0, levelsB[ib].Offset);
            if (Intersections.LineLine(pa, a.Direction, pb, b.Direction) is not { } x)
            {
                continue;
            }

            var ta = (x - pa).Dot(a.Direction);
            var tb = (x - pb).Dot(b.Direction);
            a.Trim.On(a.LeftSide).Add(Math.Abs(levelsA[ia].Offset), Math.Max(0, ta));
            b.Trim.On(b.RightSide).Add(Math.Abs(levelsB[ib].Offset), Math.Max(0, tb));
            if (ia == 0)
            {
                a.Trim.On(a.LeftSide).CurbT = Math.Max(0, ta);
                b.Trim.On(b.RightSide).CurbT = Math.Max(0, tb);
            }

            var layer = levelsA[ia].Layer ?? levelsB[ib].Layer;
            if (layer is null)
            {
                continue;
            }

            foreach (var (p, t) in new[] { (pa, ta), (pb, tb) })
            {
                if (t < -Tolerance.Eps)
                {
                    curves.Add(new OutputCurve(new Path2(new[] { new LineSeg(p, x) }), layer.Value, RoadGenerator.Roles.Corner));
                }
            }
        }
    }

    /// <summary>Дуга сопряжения (<c>null</c> — радиус выродился, линии сходятся в точке) и длины обрезки по ветвям.</summary>
    private readonly record struct FilletResult(ArcSeg? Arc, double TA, double TB);

    /// <summary>
    /// Дуга радиуса <paramref name="r"/>, касательная к линии ветви <paramref name="a"/> на смещении <paramref name="oa"/>
    /// и к линии ветви <paramref name="b"/> на смещении <paramref name="ob"/>. Центр — пересечение эквидистант осей.
    /// </summary>
    private static FilletResult? Fillet(Arm a, double oa, Arm b, double ob, double r)
    {
        Path2 ca, cb;
        try
        {
            ca = a.Street.Axis.Offset(oa + (Math.Sign(oa) * r));
            cb = b.Street.Axis.Offset(ob + (Math.Sign(ob) * r));
        }
        catch (GeometryException)
        {
            return null;
        }

        FilletResult? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var seg in ca.Segments)
        {
            foreach (var s in cb.IntersectionParameters(seg))
            {
                var c = cb.PointAt(s);
                var pa = a.Alignment.Project(c);
                var pb = b.Alignment.Project(c);
                var ta = (pa.Station - a.D0) * a.Dir;
                var tb = (pb.Station - b.D0) * b.Dir;
                if (ta <= Tolerance.Eps || tb <= Tolerance.Eps || !a.Within(ta) || !b.Within(tb)
                    || Math.Abs(Math.Abs(pa.Offset - oa) - r) > 1e-6 || Math.Abs(Math.Abs(pb.Offset - ob) - r) > 1e-6)
                {
                    continue;
                }

                var distance = c.DistanceTo(a.Alignment.PointAt(a.D0));
                if (distance >= bestDistance)
                {
                    continue;
                }

                var t1 = a.Alignment.PointAt(pa.Station, oa);
                var t2 = b.Alignment.PointAt(pb.Station, ob);
                if (r < MinRadius)
                {
                    best = new FilletResult(null, ta, tb);
                    bestDistance = distance;
                    continue;
                }

                var toward = (((t1 + t2) / 2) - c).Normalized();
                if (ArcSeg.Through(t1, c + (toward * r), t2) is { } arc)
                {
                    best = new FilletResult(arc, ta, tb);
                    bestDistance = distance;
                }
            }
        }

        return best;
    }

    private static void CheckConstant(Arm arm, Side side, IReadOnlyList<Level> levels, double t, string label, List<string> warnings)
    {
        var far = arm.Levels(side, arm.D0 + (arm.Dir * t));
        if (far is null || far.Count != levels.Count || far.Zip(levels, (x, y) => Math.Abs(x.Offset - y.Offset)).Any(e => e > 1e-3))
        {
            warnings.Add($"{label}: поперечник ветви меняется в зоне сопряжения — линии могут не сойтись.");
        }
    }

    /// <summary>Сопоставление уровней двух ветвей по типам элементов (наибольшая общая подпоследовательность); кромки проезжей части — всегда пара.</summary>
    internal static (List<(int A, int B)> Pairs, List<int> UnmatchedA, List<int> UnmatchedB) Match(IReadOnlyList<Level> a, IReadOnlyList<Level> b)
    {
        var n = a.Count;
        var m = b.Count;
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 1; i--)
        {
            for (var j = m - 1; j >= 1; j--)
            {
                lcs[i, j] = a[i].Type == b[j].Type ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        var pairs = new List<(int, int)> { (0, 0) };
        var ua = new List<int>();
        var ub = new List<int>();
        int x = 1, y = 1;
        while (x < n && y < m)
        {
            if (a[x].Type == b[y].Type)
            {
                pairs.Add((x++, y++));
            }
            else if (lcs[x + 1, y] >= lcs[x, y + 1])
            {
                ua.Add(x++);
            }
            else
            {
                ub.Add(y++);
            }
        }

        while (x < n)
        {
            ua.Add(x++);
        }

        while (y < m)
        {
            ub.Add(y++);
        }

        return (pairs, ua, ub);
    }

    // ---------------- середина ветви ----------------

    /// <summary>
    /// Разметка, оси путей и разделительные ветви обрезаются у начала закругления (дальнего из двух углов ветви);
    /// элементы между проезжими частями (разделительная, трамвайное полотно) закрываются торцом.
    /// </summary>
    private static void Interior(Arm arm, List<Arm> arms, List<OutputCurve> curves)
    {
        var left = arm.Trim.On(Side.Left);
        var right = arm.Trim.On(Side.Right);
        var t = Math.Max(left.CurbT ?? 0, right.CurbT ?? 0);
        var d = arm.D0 + (arm.Dir * Probe);
        d = Math.Max(0, Math.Min(arm.Cs.Length, d));

        // Границы обрезки поперёк: со стороны угла — до кромки, с «глухой» стороны — до внутренней кромки крайней проезжей части.
        double Limit(Side side, ArmSide info)
        {
            var group = arm.Cs.OutermostCarriagewayAt(side, d);
            if (group.Count == 0)
            {
                return 0;
            }

            return info.CurbT is not null ? group[group.Count - 1].OuterOffset.At(d) : group[0].InnerOffset.At(d);
        }

        // Разметка — до дальней линии пешеходного перехода (он сразу за концом радиуса).
        arm.Trim.InteriorT = t > Tolerance.Eps ? t + DesignRadii.CrossingWidth : t;
        arm.Trim.Lo = Limit(Side.Right, right);
        arm.Trim.Hi = Limit(Side.Left, left);
        if (!(t > Tolerance.Eps) || !arm.Within(t))
        {
            return;
        }

        // Торцы: непрерывные промежутки из не-проезжих элементов внутри [Lo, Hi].
        var slots = arm.Cs.Right.Reverse().Concat(arm.Cs.Left)
            .Where(s => s.Width.At(d) > Tolerance.Eps)
            .Select(s => (Slot: s, Lo: Math.Min(s.InnerOffset.At(d), s.OuterOffset.At(d)), Hi: Math.Max(s.InnerOffset.At(d), s.OuterOffset.At(d))))
            .Where(s => s.Lo >= arm.Trim.Lo - Tolerance.Eps && s.Hi <= arm.Trim.Hi + Tolerance.Eps)
            .ToList();
        var station = arm.D0 + (arm.Dir * t);
        var edge = CrossingEdge(arm, arms);
        (double Lo, double Hi, ElementType Type)? open = null;
        void Flush()
        {
            if (open is { } m && m.Hi - m.Lo > Tolerance.Eps && m.Type is ElementType.Median or ElementType.Green && edge is { } u)
            {
                // Разделительная: торец в 4 м от продолжения кромки пересекаемой проезжей части, полукругом.
                Nose(arm, u + DesignRadii.MedianEndGap, m.Lo, m.Hi, curves);
            }
            else if (open is { } o && o.Hi - o.Lo > Tolerance.Eps)
            {
                curves.Add(new OutputCurve(
                    new Path2(new[] { new LineSeg(arm.Alignment.PointAt(station, o.Lo), arm.Alignment.PointAt(station, o.Hi)) }),
                    OutputLayers.EdgeOf(o.Type),
                    RoadGenerator.Roles.Cap));
            }

            open = null;
        }

        foreach (var (slot, lo, hi) in slots)
        {
            if (slot.Type is ElementType.Carriageway or ElementType.Gap)
            {
                Flush();
                continue;
            }

            open = open is { } o && Tolerance.AreEqual(o.Hi, lo)
                ? (o.Lo, hi, OutputLayers.Priority(slot.Type) > OutputLayers.Priority(o.Type) ? slot.Type : o.Type)
                : (lo, hi, slot.Type);
        }

        Flush();
    }

    /// <summary>
    /// Расстояние по ветви от узла до продолжения кромки проезжей части пересекаемой дороги (ближней к ветви);
    /// других дорог нет — <c>null</c>.
    /// </summary>
    private static double? CrossingEdge(Arm arm, List<Arm> arms)
    {
        double? best = null;
        foreach (var other in arms.Where(b => b.RoadIndex != arm.RoadIndex))
        {
            var n = other.Direction.PerpLeft;
            var toward = arm.Direction.Dot(n);
            if (Math.Abs(toward) < 1e-6)
            {
                continue;
            }

            var side = toward > 0 ? other.LeftSide : other.RightSide;
            if (other.Levels(side) is not { Count: > 0 } levels)
            {
                continue;
            }

            var u = Math.Abs(levels[0].Offset) / Math.Abs(toward);
            best = best is null ? u : Math.Max(best.Value, u);
        }

        return best;
    }

    /// <summary>
    /// Торец разделительной [<paramref name="lo"/>, <paramref name="hi"/>] (смещения) с вершиной на расстоянии
    /// <paramref name="tip"/> от узла: полукруг R = ½ ширины; шире 8 м — прямой торец со скруглениями R 4 (SPEC v2 §4).
    /// Кромки разделительной обрезаются до начала закругления.
    /// </summary>
    private static void Nose(Arm arm, double tip, double lo, double hi, List<OutputCurve> curves)
    {
        var w = hi - lo;
        var r = Math.Min(w / 2, DesignRadii.MedianNoseMax);
        var start = tip + r;
        if (!arm.Within(start))
        {
            return;
        }

        arm.Trim.Medians.Add((lo, hi, start));
        Vec2 P(double u, double o) => arm.Alignment.PointAt(arm.D0 + (arm.Dir * u), o);
        var c45 = Math.Sqrt(0.5);
        var segments = new List<Segment>();
        if (w <= (2 * DesignRadii.MedianNoseMax) + Tolerance.Eps)
        {
            if (ArcSeg.Through(P(start, lo), P(tip, (lo + hi) / 2), P(start, hi)) is { } arc)
            {
                segments.Add(arc);
            }
        }
        else
        {
            var a1 = ArcSeg.Through(P(start, lo), P(start - (r * c45), lo + r - (r * c45)), P(tip, lo + r));
            var a2 = ArcSeg.Through(P(tip, hi - r), P(start - (r * c45), hi - r + (r * c45)), P(start, hi));
            if (a1 is not null && a2 is not null)
            {
                segments.Add(a1);
                segments.Add(new LineSeg(P(tip, lo + r), P(tip, hi - r)));
                segments.Add(a2);
            }
        }

        if (segments.Count > 0)
        {
            curves.Add(new OutputCurve(new Path2(segments), OutputLayer.Median, RoadGenerator.Roles.Cap));
        }
    }

    // ---------------- переходы ----------------

    /// <summary>
    /// Пешеходный переход 4 м сразу за концом радиуса поворота (дальнего из двух углов ветви), контур пунктиром
    /// поперёк проезжих частей ветви; велопереезд — вплотную к нему со стороны узла, если у пересекаемой дороги есть
    /// велодорожка (SPEC v2 §4, §5). Поперечные линии доходят до кромок, в том числе до дуг закруглений узла.
    /// </summary>
    private static void Crossings(Arm arm, List<Arm> arms, List<OutputCurve> curves)
    {
        var radiusEnd = new[] { arm.Trim.On(Side.Left).CurbT, arm.Trim.On(Side.Right).CurbT }.OfType<double>().DefaultIfEmpty(-1).Max();
        if (radiusEnd <= Tolerance.Eps)
        {
            return;
        }

        var corners = curves.Where(c => c.Layer == OutputLayer.Carriageway && c.Role == RoadGenerator.Roles.Corner).ToList();
        var marks = new List<double> { radiusEnd, radiusEnd + DesignRadii.CrossingWidth };
        var bike = arms.Where(b => b.RoadIndex != arm.RoadIndex)
            .SelectMany(b => b.Street.Street.Elements)
            .Where(e => e.Type == ElementType.Bike && !e.IsAttached && !e.IsCross && e.Width > Tolerance.Eps)
            .Select(e => e.Width)
            .DefaultIfEmpty(0)
            .Max();
        if (bike > Tolerance.Eps && radiusEnd - bike > Tolerance.Eps)
        {
            marks.Add(radiusEnd - bike);
        }

        foreach (var u in marks.Where(arm.Within))
        {
            var d = arm.D0 + (arm.Dir * u);
            var spans = new List<(double Lo, double Hi)>();
            foreach (var s in arm.Cs.Right.Reverse().Concat(arm.Cs.Left).Where(s => s.Type == ElementType.Carriageway && s.Width.At(d) > Tolerance.Eps))
            {
                var (lo, hi) = (Math.Min(s.InnerOffset.At(d), s.OuterOffset.At(d)), Math.Max(s.InnerOffset.At(d), s.OuterOffset.At(d)));
                if (spans.Count > 0 && Math.Abs(spans[spans.Count - 1].Hi - lo) <= Tolerance.Eps)
                {
                    spans[spans.Count - 1] = (spans[spans.Count - 1].Lo, hi);
                }
                else
                {
                    spans.Add((lo, hi));
                }
            }

            if (spans.Count == 0)
            {
                continue;
            }

            // Крайние — до дуг закруглений узла, если поперечная линия их пересекает (внутри зоны радиуса).
            var axisPoint = arm.Alignment.PointAt(d);
            var normal = arm.Alignment.PointAt(d, 1) - axisPoint;
            var probe = new LineSeg(axisPoint - (normal * 200), axisPoint + (normal * 200));
            foreach (var c in corners)
            {
                foreach (var h in c.Path.Segments.SelectMany(seg => Intersections.Of(seg, probe)))
                {
                    var o = (h - axisPoint).Dot(normal);
                    if (o > spans[spans.Count - 1].Hi)
                    {
                        spans[spans.Count - 1] = (spans[spans.Count - 1].Lo, o);
                    }
                    else if (o < spans[0].Lo)
                    {
                        spans[0] = (o, spans[0].Hi);
                    }
                }
            }

            foreach (var (lo, hi) in spans)
            {
                curves.Add(new OutputCurve(
                    new Path2(new Segment[] { new LineSeg(arm.Alignment.PointAt(d, lo), arm.Alignment.PointAt(d, hi)) }),
                    OutputLayer.Crossing,
                    RoadGenerator.Roles.Crossing));
            }
        }
    }

    // ---------------- ветви ----------------

    /// <summary>Граница элемента за крайней проезжей частью: смещение (знаковое), тип элемента внутри неё, слой линии.</summary>
    internal sealed record Level(double Offset, ElementType Type, OutputLayer? Layer, double Depth);

    private sealed class Arm
    {
        public Arm(int roadIndex, JunctionRoad road, CrossSection cs, double d0, int dir, RoadTrim trim)
        {
            RoadIndex = roadIndex;
            Street = road;
            Cs = cs;
            D0 = d0;
            Dir = dir;
            Alignment = new Alignment(road.Axis);
            Direction = road.Axis.TangentAt(d0) * dir;
            Angle = Angles.Normalize(Direction.Angle);
            Trim = new ArmTrim();
        }

        public int RoadIndex { get; }

        public JunctionRoad Street { get; }

        public CrossSection Cs { get; }

        public double D0 { get; }

        public int Dir { get; }

        public Alignment Alignment { get; }

        public Vec2 Direction { get; }

        public double Angle { get; }

        public ArmTrim Trim { get; }

        /// <summary>Сторона дороги слева от ветви (по ходу от узла).</summary>
        public Side LeftSide => Dir > 0 ? Side.Left : Side.Right;

        public Side RightSide => Dir > 0 ? Side.Right : Side.Left;

        public bool Within(double t)
        {
            var d = D0 + (Dir * t);
            return d >= -Tolerance.Eps && d <= Cs.Length + Tolerance.Eps;
        }

        public IReadOnlyList<Level>? Levels(Side side) => Levels(side, D0 + (Dir * Probe));

        /// <summary>Кромка крайней проезжей части и границы элементов снаружи от неё.</summary>
        public IReadOnlyList<Level>? Levels(Side side, double d)
        {
            d = Math.Max(0, Math.Min(Cs.Length, d));
            var group = Cs.OutermostCarriagewayAt(side, d);
            if (group.Count == 0)
            {
                return null;
            }

            var slots = Cs.On(side);
            var outer = group[group.Count - 1];
            var curbOffset = outer.OuterOffset.At(d);
            var rest = slots.Skip(slots.ToList().IndexOf(outer) + 1).Where(s => s.Width.At(d) > Tolerance.Eps).ToList();
            var result = new List<Level>();
            var types = new List<ElementType> { ElementType.Carriageway };
            types.AddRange(rest.Select(s => s.Type));
            var offsets = new List<double> { curbOffset };
            offsets.AddRange(rest.Select(s => s.OuterOffset.At(d)));
            for (var k = 0; k < types.Count; k++)
            {
                var inner = types[k];
                ElementType? next = k + 1 < types.Count ? types[k + 1] : null;
                var candidates = new[] { (ElementType?)inner, next }.Where(t => t is not null && t != ElementType.Gap).Select(t => t!.Value).ToList();
                OutputLayer? layer = candidates.Count == 0 ? null : OutputLayers.EdgeOf(candidates.OrderByDescending(OutputLayers.Priority).First());
                result.Add(new Level(offsets[k], inner, layer, Math.Abs(offsets[k]) - Math.Abs(curbOffset)));
            }

            return result;
        }
    }
}

/// <summary>Обрезка одной ветви (направления) дороги в узле.</summary>
public sealed class ArmTrim
{
    private readonly Dictionary<Side, ArmSide> _sides = new() { [Side.Left] = new ArmSide(), [Side.Right] = new ArmSide() };

    /// <summary>Разметка и элементы внутри [<see cref="Lo"/>, <see cref="Hi"/>] удаляются на этой длине от узла, м.</summary>
    public double InteriorT { get; internal set; }

    public double Lo { get; internal set; }

    public double Hi { get; internal set; }

    /// <summary>Разделительные (смещения) и длина их обрезки от узла — до начала полукруглого торца.</summary>
    public List<(double Lo, double Hi, double T)> Medians { get; } = new();

    public ArmSide On(Side side) => _sides[side];
}

/// <summary>Сторона ветви, обращённая к углу: длины обрезки кромки и линий снаружи от неё.</summary>
public sealed class ArmSide
{
    private readonly List<(double AbsOffset, double T)> _levels = new();

    /// <summary>Длина обрезки кромки проезжей части от узла; <c>null</c> — угла с этой стороны нет.</summary>
    public double? CurbT { get; internal set; }

    public IReadOnlyList<(double AbsOffset, double T)> Levels => _levels;

    internal void Add(double absOffset, double t) => _levels.Add((absOffset, t));

    /// <summary>Длина обрезки линии на смещении |o|: ближайший уровень; <c>null</c> — не обрезается.</summary>
    internal double? TAt(double absOffset)
    {
        if (_levels.Count == 0)
        {
            return null;
        }

        return _levels.OrderBy(l => Math.Abs(l.AbsOffset - absOffset)).First().T;
    }
}

/// <summary>
/// Обрезка линий одной дороги в узле: что попадает в зону узла (по пикету и смещению от оси дороги), удаляется.
/// </summary>
public sealed class RoadTrim
{
    /// <summary>Шаг проверки линии, м (места обрезки уточняются делением пополам).</summary>
    private const double Step = 0.5;

    private readonly Alignment _alignment;

    internal RoadTrim(string roadId, Path2 axis, double d0, Vec2 point)
    {
        RoadId = roadId;
        _alignment = new Alignment(axis);
        D0 = d0;
        Point = point;
    }

    public string RoadId { get; }

    /// <summary>Расстояние по оси до точки узла.</summary>
    public double D0 { get; }

    public Vec2 Point { get; }

    /// <summary>Ветви по направлению: +1 — к концу оси, −1 — к началу. Нет ветви — ось кончается в узле, всё за ним удаляется.</summary>
    public Dictionary<int, ArmTrim> Arms { get; } = new();

    /// <summary>Удаляется ли точка с расстоянием по оси <paramref name="d"/> и смещением <paramref name="o"/>.</summary>
    public bool Removes(double d, double o)
    {
        var dir = d >= D0 ? 1 : -1;
        if (!Arms.TryGetValue(dir, out var arm))
        {
            return true;
        }

        var u = Math.Abs(d - D0);
        var side = arm.On(o >= 0 ? Side.Left : Side.Right);
        var curb = side.Levels.Count > 0 ? side.Levels.Min(l => l.AbsOffset) : double.PositiveInfinity;
        if (Math.Abs(o) < curb - 1e-4)
        {
            foreach (var (lo, hi, end) in arm.Medians)
            {
                if (o >= lo - 1e-4 && o <= hi + 1e-4)
                {
                    return u < end;
                }
            }

            return o >= arm.Lo - 1e-4 && o <= arm.Hi + 1e-4 && u < arm.InteriorT;
        }

        return side.TAt(Math.Abs(o)) is { } t && u < t;
    }

    public IReadOnlyList<OutputCurve> Apply(IReadOnlyList<OutputCurve> curves)
    {
        var reach = Arms.Values.SelectMany(a => new[] { a.InteriorT }.Concat(new[] { Side.Left, Side.Right }.SelectMany(s => a.On(s).Levels.Select(l => l.T + l.AbsOffset))))
            .DefaultIfEmpty(0).Max() + 10;
        var result = new List<OutputCurve>(curves.Count);
        foreach (var curve in curves)
        {
            var b = curve.Path.Bounds;
            var far = Point.X < b.MinX - reach || Point.X > b.MaxX + reach || Point.Y < b.MinY - reach || Point.Y > b.MaxY + reach;
            var removed = far ? new List<(double, double)>() : Removed(curve.Path);
            if (removed.Count == 0)
            {
                result.Add(curve);
                continue;
            }

            foreach (var piece in curve.Path.Without(removed))
            {
                if (piece.Length > 1e-3)
                {
                    result.Add(curve with { Path = piece });
                }
            }
        }

        return result;
    }

    private bool RemovesPoint(Vec2 p)
    {
        var so = _alignment.Project(p);
        return Removes(so.Station - _alignment.StationStart, so.Offset);
    }

    private List<(double From, double To)> Removed(Path2 path)
    {
        var samples = new List<double>();
        for (var i = 0; i < path.Segments.Count; i++)
        {
            var start = path.SegmentStart(i);
            var length = path.Segments[i].Length;
            var n = Math.Max(1, (int)Math.Ceiling(length / Step));
            for (var k = 0; k < n; k++)
            {
                samples.Add(start + (length * k / n));
            }
        }

        samples.Add(path.Length);
        var result = new List<(double, double)>();
        var state = RemovesPoint(path.PointAt(samples[0]));
        double? from = state ? 0 : null;
        for (var k = 1; k < samples.Count; k++)
        {
            var next = RemovesPoint(path.PointAt(samples[k]));
            if (next == state)
            {
                continue;
            }

            // Граница между samples[k-1] и samples[k] — делением пополам.
            double lo = samples[k - 1], hi = samples[k];
            for (var it = 0; it < 60 && hi - lo > 1e-10; it++)
            {
                var mid = (lo + hi) / 2;
                if (RemovesPoint(path.PointAt(mid)) == state)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            var x = (lo + hi) / 2;
            if (next)
            {
                from = x;
            }
            else if (from is { } f)
            {
                result.Add((f, x));
                from = null;
            }

            state = next;
        }

        if (from is { } open)
        {
            result.Add((open, path.Length));
        }

        return result;
    }
}
