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

    /// <summary>Сдвиг внешних элементов стороны: суммарная ширина присоединённых элементов с соседями «сдвигать».</summary>
    public static PiecewiseLinear Displacement(Street street, Side side, double length) =>
        PiecewiseLinear.Sum(street.Elements.Where(x => x.IsAttached && x.Side == side && x.Neighbors == NeighborMode.Displace).Select(x => Width(x, length)));
}
