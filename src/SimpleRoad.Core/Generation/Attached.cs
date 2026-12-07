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

    /// <summary>
    /// Отгиб основной кромки островными платформами трамвая стороны: на участке платформы — её ширина, переходы — по
    /// <see cref="StreetElement.BendLength"/>. Кромка проезжей части и всё снаружи сдвигаются на него.
    /// </summary>
    public static PiecewiseLinear Island(Street street, Side side, double length) =>
        PiecewiseLinear.Sum(street.Elements.Where(x => x.IsIsland && x.Side == side).Select(x => IslandBend(x, length)));

    /// <summary>Отгиб одной платформы: трапеция с переходами <see cref="StreetElement.BendLength"/>.</summary>
    internal static PiecewiseLinear IslandBend(StreetElement e, double length)
    {
        if (e.Profile.On(length) is not { } span)
        {
            return PiecewiseLinear.Zero;
        }

        var bend = Math.Max(0, e.BendLength);
        var w = Math.Max(0, span.Offset.At((span.From + span.To) / 2));
        return PiecewiseLinear.Trapezoid(span.From - bend, span.From, span.To, span.To + bend, w);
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
                wrap = PiecewiseLinear.Max(wrap, PiecewiseLinear.Trapezoid(from - bend, from, to, to + bend, need));
            }
        }

        return wrap.IsZero ? push : push + wrap;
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
    /// от основной кромки наружу, без сдвигов; нет элементов — +∞.
    /// </summary>
    private static (double Inner, ElementType? Type) InnermostOuter(Street street, Side side, double length, double s)
    {
        var best = double.PositiveInfinity;
        ElementType? type = null;
        foreach (var e in street.Elements.Where(x => x.Side == side && !x.IsAttached && !x.IsCross && !StreetTemplates.IsFill(x.Type)))
        {
            if (e.Profile.On(length) is { } span && s >= span.From - Tolerance.Eps && s <= span.To + Tolerance.Eps)
            {
                var inner = span.Offset.At(s) + e.Extent(0).Inner;
                if (inner < best)
                {
                    (best, type) = (inner, e.Type);
                }
            }
        }

        return (best, type);
    }
}
