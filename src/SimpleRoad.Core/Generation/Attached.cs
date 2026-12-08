using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

/// <summary>
/// Присоединённые элементы (доп. полосы, карманы, SPEC v2 §3.2, §3.4): ширины по длине и сдвиг внешних элементов.
/// Присоединённые элементы стороны лежат друг за другом от кромки проезжей части в порядке списка элементов улицы.
/// </summary>
public static class Attached
{
    /// <summary>Ширина элемента по длине основной оси длины <paramref name="length"/>; вне участка — 0.</summary>
    public static PiecewiseLinear Width(StreetElement e, double length)
    {
        if (e.Profile.On(length) is not { } span)
        {
            return PiecewiseLinear.Zero;
        }

        var points = new List<(double X, double Y)> { (span.From, 0) };
        points.Add((span.From, Math.Max(0, span.Offset.Right(span.From))));
        points.AddRange(span.Offset.Points.Where(p => p.X > span.From + Tolerance.Eps && p.X < span.To - Tolerance.Eps).Select(p => (p.X, Math.Max(0, p.Y))));
        points.Add((span.To, Math.Max(0, span.Offset.Left(span.To))));
        points.Add((span.To, 0));
        return new PiecewiseLinear(points);
    }

    /// <summary>Суммарная ширина присоединённых элементов стороны, лежащих ближе к оси, чем <paramref name="e"/>.</summary>
    public static PiecewiseLinear Below(Street street, StreetElement e, double length) =>
        PiecewiseLinear.Sum(street.Elements.TakeWhile(x => x.Id != e.Id).Where(x => x.IsAttached && !x.IsIsland && x.Side == e.Side).Select(x => Width(x, length)));

    /// <summary>Радиус отгиба проезжей части, если в шаблоне не задан минимальный радиус, м (пользователь, 2026-12-07).</summary>
    public const double DefaultBendRadius = 40;

    /// <summary>Шаг выборки дуг отгиба, м — шаг аппроксимации (CLAUDE.md); стрелка прогиба при R 40 — меньше 1 мм.</summary>
    private const double BendStep = 0.5;

    /// <summary>Наименьший радиус кромок проезжей части на отгибе: минимальный радиус шаблона, не задан — 40 м.</summary>
    public static double BendRadius(RoadTemplate template) => template.MinAxisRadius ?? DefaultBendRadius;

    /// <summary>
    /// Отгиб основной кромки островными платформами трамвая стороны: наружная кромка проезжей части по шаблону
    /// сдвигается на него (линии за газоном у полотна — параллели его кромки, ширины поперёк те же).
    /// </summary>
    public static PiecewiseLinear Island(Street street, Side side, double length)
    {
        if (IslandBaseLine(street, side, length) is not { } line)
        {
            return PiecewiseLinear.Zero;
        }

        var (bedOuter, after, lawn) = IslandCore(street.Template, side);
        return PiecewiseLinear.Parallel(line, PiecewiseLinear.Constant(after - lawn)) - PiecewiseLinear.Constant(bedOuter + after);
    }

    /// <summary>
    /// Наружная кромка островного блока стороны от оси (без знака): кромка трамвайного полотна, газон у него по шаблону
    /// и отгибы платформ; платформ или полотна нет — <c>null</c>. От неё параллелями откладывается основная часть дальше.
    /// </summary>
    internal static PiecewiseLinear? IslandBaseLine(Street street, Side side, double length)
    {
        var islands = street.Elements.Where(x => x.IsIsland && x.Side == side).ToList();
        var (bedOuter, _, lawn) = IslandCore(street.Template, side);
        if (islands.Count == 0 || double.IsNaN(bedOuter))
        {
            return null;
        }

        return PiecewiseLinear.Constant(bedOuter + lawn) + PiecewiseLinear.Sum(islands.Select(x => IslandBend(street, x, length)));
    }

    /// <summary>
    /// Наружная кромка последнего трамвайного полотна основной части (нет — NaN), ширина основной части за ним и
    /// газона (разделительной) сразу за полотном по шаблону (нет — 0).
    /// </summary>
    internal static (double BedOuter, double After, double Lawn) IslandCore(RoadTemplate template, Side side)
    {
        var core = StreetTemplates.CoreOf(template, side);
        var bed = -1;
        for (var i = 0; i < core.Count; i++)
        {
            if (core[i].Type == ElementType.TramBed)
            {
                bed = i;
            }
        }

        if (bed < 0)
        {
            return (double.NaN, 0, 0);
        }

        var lawn = bed + 1 < core.Count && core[bed + 1].Type is ElementType.Green or ElementType.Median ? core[bed + 1].TotalWidth : 0;
        return (core.Take(bed + 1).Sum(x => x.TotalWidth), core.Skip(bed + 1).Sum(x => x.TotalWidth), lawn);
    }

    /// <summary>
    /// На сколько отгибается проезжая часть для платформы шириной <paramref name="width"/>: сначала платформа занимает
    /// газон у полотна, оставляя от него не меньше <see cref="GapFill.MinIsland"/>; отгиб — на остаток
    /// (пользователь, 2026-12-07: «на бульваре — брать место из газона»).
    /// </summary>
    public static double IslandBendWidth(RoadTemplate template, Side side, double width)
    {
        var lawn = IslandCore(template, side).Lawn;
        var room = Math.Max(0, lawn - GapFill.MinIsland);
        return Math.Max(0, width - room);
    }

    /// <summary>
    /// Длина перехода отгиба на ширину <paramref name="width"/>: обратная кривая из двух дуг — у прямой радиус
    /// <see cref="BendRadius"/> плюс ширина основной части за полотном (центр снаружи — наименьший радиус у наружной
    /// кромки проезжей части), у платформы — <see cref="BendRadius"/> (центр внутри — наименьший у кромки платформы).
    /// Не короче <paramref name="bendLength"/> (тогда между дугами — прямая). Отгиба нет — 0.
    /// </summary>
    public static double IslandTransition(Street street, Side side, double width, double bendLength)
    {
        if (width <= Tolerance.Eps)
        {
            return 0;
        }

        var (ra, rb) = BendRadii(street.Template, side);
        var sum = ra + rb;
        var cos = Math.Max(-1, 1 - (width / sum));
        return Math.Max(bendLength, sum * Math.Sqrt(1 - (cos * cos)));
    }

    private static (double Ra, double Rb) BendRadii(RoadTemplate template, Side side)
    {
        var r = BendRadius(template);
        var (_, after, lawn) = IslandCore(template, side);
        return (r + after - lawn, r);
    }

    /// <summary>
    /// Отгиб одной платформы: на её участке — ширина платформы за вычетом места в газоне у полотна
    /// (<see cref="IslandBendWidth"/>), переходы — обратные кривые (<see cref="IslandTransition"/>).
    /// </summary>
    internal static PiecewiseLinear IslandBend(Street street, StreetElement e, double length)
    {
        if (e.Profile.On(length) is not { } span)
        {
            return PiecewiseLinear.Zero;
        }

        var w = IslandBendWidth(street.Template, e.Side, Math.Max(0, span.Offset.At((span.From + span.To) / 2)));
        if (w <= Tolerance.Eps)
        {
            return PiecewiseLinear.Zero;
        }

        var l = IslandTransition(street, e.Side, w, Math.Max(0, e.BendLength));
        var (ra, rb) = BendRadii(street.Template, e.Side);
        var (y, xs) = ReverseCurve(ra, rb, w, l);
        var points = xs.Select(x => (span.From - l + x, y(x))).ToList();
        points.AddRange(xs.Reverse().Select(x => (span.To + l - x, y(x))));
        return new PiecewiseLinear(points);
    }

    /// <summary>
    /// Обратная кривая от 0 до <paramref name="w"/> на длине <paramref name="l"/>: дуга <paramref name="ra"/> (поворот от
    /// оси), прямая, дуга <paramref name="rb"/> (обратно); касательные в начале и конце — вдоль оси. Отклонение по x и
    /// точки выборки (концы дуг и шаг <see cref="BendStep"/>).
    /// </summary>
    internal static (Func<double, double> Y, IReadOnlyList<double> Xs) ReverseCurve(double ra, double rb, double w, double l)
    {
        var sum = ra + rb;
        double Gap(double a) => (sum * (1 - Math.Cos(a))) + ((l - (sum * Math.Sin(a))) * Math.Tan(a)) - w;
        var (lo, hi) = (0.0, Math.Asin(Math.Min(1, l / sum)));
        if (hi >= Math.PI / 2)
        {
            hi = (Math.PI / 2) - 1e-9;
        }

        for (var k = 0; k < 100; k++)
        {
            var m = (lo + hi) / 2;
            (lo, hi) = Gap(m) < 0 ? (m, hi) : (lo, m);
        }

        var alpha = (lo + hi) / 2;
        var t = Math.Max(0, (l - (sum * Math.Sin(alpha))) / Math.Cos(alpha));
        var x1 = ra * Math.Sin(alpha);
        var y1 = ra * (1 - Math.Cos(alpha));
        var x2 = x1 + (t * Math.Cos(alpha));
        double Y(double x) =>
            x <= x1 ? ra - Math.Sqrt(Math.Max(0, (ra * ra) - (x * x)))
            : x <= x2 ? y1 + ((x - x1) * Math.Tan(alpha))
            : w - (rb - Math.Sqrt(Math.Max(0, (rb * rb) - ((l - x) * (l - x)))));

        var n = Math.Max(2, (int)Math.Ceiling(l / BendStep));
        var xs = Enumerable.Range(0, n + 1).Select(i => l * i / n).Concat(new[] { x1, x2 })
            .Select(x => Math.Min(l, Math.Max(0, x))).OrderBy(x => x)
            .Aggregate(new List<double>(), (acc, x) =>
            {
                if (acc.Count == 0 || x - acc[acc.Count - 1] > 1e-6)
                {
                    acc.Add(x);
                }

                return acc;
            });
        return (Y, xs);
    }

    /// <summary>
    /// Внутренняя кромка островной платформы от основной кромки по шаблону (без знака, внутрь — минус): наружная
    /// кромка последнего трамвайного полотна стороны плюс платформы, стоящие раньше в списке.
    /// </summary>
    public static PiecewiseLinear IslandBase(Street street, StreetElement e, double length)
    {
        var core = StreetTemplates.CoreOf(street.Template, e.Side);
        var bed = -1;
        for (var i = 0; i < core.Count; i++)
        {
            if (core[i].Type == ElementType.TramBed)
            {
                bed = i;
            }
        }

        var bedOuter = core.Take(bed + 1).Sum(x => x.TotalWidth);
        var before = PiecewiseLinear.Sum(street.Elements.TakeWhile(x => x.Id != e.Id).Where(x => x.IsIsland && x.Side == e.Side).Select(x => Width(x, length)));
        return PiecewiseLinear.Constant(bedOuter - StreetTemplates.EdgeOf(street.Template, e.Side)) + before;
    }

    /// <summary>Сдвиг элементов снаружи от основной кромки по шаблону: присоединённые и отгиб островными платформами.</summary>
    public static PiecewiseLinear Shift(Street street, Side side, double length)
    {
        var island = Island(street, side, length);
        var displacement = Displacement(street, side, length);
        return island.IsZero ? displacement : displacement + island;
    }

    /// <summary>
    /// Сдвиг внешних элементов стороны: суммарная ширина присоединённых элементов с соседями «сдвигать» плюс отход
    /// для огибания («огибать»): на участке элемента — ровно до его внешней кромки, переходы — по <see cref="StreetElement.BendLength"/>.
    /// </summary>
    public static PiecewiseLinear Displacement(Street street, Side side, double length)
    {
        var push = PiecewiseLinear.Sum(street.Elements.Where(x => x.IsAttached && !x.IsIsland && x.Side == side && x.Neighbors == NeighborMode.Displace).Select(x => Width(x, length)));
        var wrap = PiecewiseLinear.Zero;
        foreach (var e in street.Elements.Where(x => x.IsAttached && !x.IsIsland && x.Side == side && x.Neighbors == NeighborMode.Wrap))
        {
            if (e.Profile.On(length) is not { } span)
            {
                continue;
            }

            var outer = Below(street, e, length) + Width(e, length);
            if (e.Attach == AttachKind.SideRoad)
            {
                // Боковой проезд: соседи идут по его форме (съезд, въезд); тротуар прижимается, велодорожка — с отступом.
                wrap = PiecewiseLinear.Max(wrap, Follow(street, side, length, span, outer, push));
                continue;
            }

            // Сколько не хватает внешним элементам на участке элемента (наибольшее — переход не должен «проседать»).
            var need = Samples(span.From, span.To, outer)
                .Select(s => outer.Left(s) - (InnermostOuter(street, side, length, s).Inner + push.At(s)))
                .Concat(Samples(span.From, span.To, outer).Select(s => outer.Right(s) - (InnermostOuter(street, side, length, s).Inner + push.At(s))))
                .DefaultIfEmpty(0)
                .Max();
            if (need > Tolerance.Eps)
            {
                // Площадка на кармане (или другом присоединённом под ней) — обход всей остановки: от начала заезда
                // до конца выезда, за остановкой — ровно.
                var (from, to) = (span.From, span.To);
                foreach (var x in street.Elements.TakeWhile(x => x.Id != e.Id).Where(x => x.IsAttached && !x.IsIsland && x.Side == side))
                {
                    if (x.Profile.On(length) is { } under && under.From < span.To - Tolerance.Eps && under.To > span.From + Tolerance.Eps)
                    {
                        (from, to) = (Math.Min(from, under.From), Math.Max(to, under.To));
                    }
                }

                var bend = Math.Max(0, e.BendLength);
                var (a, b, c, d) = NearJunctions(street.JunctionZones, from, to, bend);
                wrap = PiecewiseLinear.Max(wrap, PiecewiseLinear.Trapezoid(a, b, c, d, need));
            }
        }

        return wrap.IsZero ? push : push + wrap;
    }

    /// <summary>
    /// Изгибы обхода [<paramref name="from"/> − изгиб, <paramref name="from"/>] и [<paramref name="to"/>, <paramref name="to"/> + изгиб]
    /// с учётом перекрёстков (пользователь, 2026-12-08): если между концом зоны узла (закруглений угла) и началом изгиба
    /// прямой участок короче изгиба, изгиба нет — обход идёт ровно до точки узла, радиусы угла смыкаются с ним.
    /// </summary>
    internal static (double A, double B, double C, double D) NearJunctions(IReadOnlyList<JunctionZone> zones, double from, double to, double bend)
    {
        // Ближайший узел с каждой стороны остановки.
        var before = zones.Where(z => z.To <= from + Tolerance.Eps && from - bend - z.To < bend).Select(z => (double?)z.At).Max();
        var after = zones.Where(z => z.From >= to - Tolerance.Eps && z.From - (to + bend) < bend).Select(z => (double?)z.At).Min();
        return (before ?? from - bend, before ?? from, after ?? to, after ?? to + bend);
    }

    /// <summary>
    /// Отход внешних элементов вдоль бокового проезда по точкам: до его внешней кромки плюс отступ (велодорожка —
    /// <see cref="GapFill.MinBikeOffset"/> от проезжей части, тротуар — вплотную).
    /// </summary>
    private static PiecewiseLinear Follow(Street street, Side side, double length, ProfileSpan span, PiecewiseLinear outer, PiecewiseLinear push)
    {
        // Внешние элементы откладываются по нормали к сдвигу (CrossSection): сдвиг — параллель внешней границы
        // присоединённых (проезд, вне его — полосы: стык съезда с полосой без разрыва) на (отступ − внутренняя кромка
        // элемента), так отступ на съезде тот же поперёк. Участки — по ближайшему внешнему элементу.
        var combined = PiecewiseLinear.Max(outer, push);
        var runs = new List<(double From, double To, double By)>();
        double? previous = null;
        foreach (var s in Samples(span.From, span.To, outer).Distinct().OrderBy(x => x))
        {
            var (inner, type) = InnermostOuter(street, side, length, s);
            if (double.IsPositiveInfinity(inner))
            {
                previous = null;
                continue;
            }

            var by = (type == ElementType.Bike ? GapFill.MinBikeOffset : 0) - inner;
            if (previous is not null && runs.Count > 0 && Math.Abs(runs[runs.Count - 1].By - by) < 1e-9)
            {
                runs[runs.Count - 1] = (runs[runs.Count - 1].From, s, by);
            }
            else
            {
                runs.Add((previous ?? s, s, by));
            }

            previous = s;
        }

        var result = PiecewiseLinear.Zero;
        foreach (var (from, to, by) in runs.Where(r => r.To - r.From > Tolerance.Eps))
        {
            var f = PiecewiseLinear.Max(PiecewiseLinear.Parallel(combined, PiecewiseLinear.Constant(by)) - push, PiecewiseLinear.Zero);
            var window = new List<(double X, double Y)> { (from, 0), (from, f.Right(from)) };
            window.AddRange(f.Points.Where(p => p.X > from + Tolerance.Eps && p.X < to - Tolerance.Eps));
            window.Add((to, f.Left(to)));
            window.Add((to, 0));
            result = PiecewiseLinear.Max(result, new PiecewiseLinear(window));
        }

        return result;
    }

    /// <summary>Точки проверки на участке: концы, изломы и шаг аппроксимации.</summary>
    private static IEnumerable<double> Samples(double from, double to, PiecewiseLinear f)
    {
        var n = Math.Max(1, (int)Math.Ceiling((to - from) / OffsetProfile.SampleStep));
        return Enumerable.Range(0, n + 1).Select(i => from + ((to - from) * i / n))
            .Concat(f.BreaksWithin(from, to))
            .Where(s => s >= from - Tolerance.Eps && s <= to + Tolerance.Eps);
    }

    /// <summary>
    /// Внутренняя кромка ближайшего к оси обычного (не заполняющего) элемента стороны в точке <paramref name="s"/>,
    /// от основной кромки наружу, без сдвигов; нет элементов — +∞. Смещение оси — номинальное (по шаблону), не по
    /// профилю: сдвиг не зависит от правки осей элементов, и ось, нарисованная на обходе, ложится точно.
    /// </summary>
    private static (double Inner, ElementType? Type) InnermostOuter(Street street, Side side, double length, double s)
    {
        var best = double.PositiveInfinity;
        ElementType? type = null;
        var nominal = StreetTemplates.NominalOffsets(street);
        foreach (var e in street.Elements.Where(x => x.Side == side && !x.IsAttached && !x.IsCross && !StreetTemplates.IsFill(x.Type)))
        {
            if (e.Profile.On(length) is { } span && s >= span.From - Tolerance.Eps && s <= span.To + Tolerance.Eps)
            {
                var inner = (nominal.TryGetValue(e.Id, out var n) ? n : span.Offset.At(s)) + e.Extent(0).Inner;
                if (inner < best)
                {
                    (best, type) = (inner, e.Type);
                }
            }
        }

        return (best, type);
    }
}
