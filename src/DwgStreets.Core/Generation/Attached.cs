using System;
using System.Collections.Generic;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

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
        PiecewiseLinear.Sum(street.Elements.TakeWhile(x => x.Id != e.Id).Where(x => x.IsAttached && x.Side == e.Side).Select(x => Width(x, length)));

    /// <summary>
    /// Сдвиг внешних элементов стороны: суммарная ширина присоединённых элементов с соседями «сдвигать» плюс отход
    /// для огибания («огибать»): на участке элемента — ровно до его внешней кромки, переходы — по <see cref="StreetElement.BendLength"/>.
    /// </summary>
    public static PiecewiseLinear Displacement(Street street, Side side, double length)
    {
        var push = PiecewiseLinear.Sum(street.Elements.Where(x => x.IsAttached && x.Side == side && x.Neighbors == NeighborMode.Displace).Select(x => Width(x, length)));
        var wrap = PiecewiseLinear.Zero;
        foreach (var e in street.Elements.Where(x => x.IsAttached && x.Side == side && x.Neighbors == NeighborMode.Wrap))
        {
            if (e.Profile.On(length) is not { } span)
            {
                continue;
            }

            // Сколько не хватает внешним элементам на участке элемента (наибольшее — переход не должен «проседать»).
            var outer = Below(street, e, length) + Width(e, length);
            var need = Samples(span.From, span.To, outer)
                .Select(s => outer.Left(s) - (InnermostOuter(street, side, length, s) + push.At(s)))
                .Concat(Samples(span.From, span.To, outer).Select(s => outer.Right(s) - (InnermostOuter(street, side, length, s) + push.At(s))))
                .DefaultIfEmpty(0)
                .Max();
            if (need > Tolerance.Eps)
            {
                // Площадка на кармане (или другом присоединённом под ней) — обход всей остановки: от начала заезда
                // до конца выезда, за остановкой — ровно.
                var (from, to) = (span.From, span.To);
                foreach (var x in street.Elements.TakeWhile(x => x.Id != e.Id).Where(x => x.IsAttached && x.Side == side))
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
    private static double InnermostOuter(Street street, Side side, double length, double s)
    {
        var best = double.PositiveInfinity;
        foreach (var e in street.Elements.Where(x => x.Side == side && !x.IsAttached && !StreetTemplates.IsFill(x.Type)))
        {
            if (e.Profile.On(length) is { } span && s >= span.From - Tolerance.Eps && s <= span.To + Tolerance.Eps)
            {
                best = Math.Min(best, span.Offset.At(s) + e.Extent(0).Inner);
            }
        }

        return best;
    }
}
