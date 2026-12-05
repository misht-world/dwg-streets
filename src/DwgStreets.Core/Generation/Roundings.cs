using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using static DwgStreets.Core.Generation.RoadGenerator;

namespace DwgStreets.Core.Generation;

/// <summary>Радиусы скругления, заданные пользователем (2026-12-06); не нормы.</summary>
public static class DesignRadii
{
    /// <summary>Наименьший радиус «носа» элемента, сходящегося в ноль (разделительная, островок), м.</summary>
    public const double Nose = 1;

    /// <summary>Радиус скругления изломов велодорожки, м (желательный).</summary>
    public const double Bike = 10;

    /// <summary>Наименьший радиус скругления изломов велодорожки, м.</summary>
    public const double BikeMin = 4;

    /// <summary>Излом меньше этого угла (рад) не скругляется: стыки дуг аппроксимации на кривой.</summary>
    internal const double MinTurn = 0.5 * Math.PI / 180;
}

/// <summary>Скругления готовых линий плана: носы разделительных, изломы и тупики велодорожек.</summary>
internal static class Roundings
{
    private sealed record End(Line Line, bool AtStart)
    {
        public Path2 Path => Line.Path;

        public Vec2 Point => AtStart ? Path.Start : Path.End;

        /// <summary>Точка на расстоянии <paramref name="s"/> от этого конца.</summary>
        public Vec2 At(double s) => Path.PointAt(AtStart ? s : Path.Length - s);

        /// <summary>Направление от конца внутрь линии на расстоянии <paramref name="s"/>.</summary>
        public Vec2 Inward(double s) => AtStart ? Path.TangentAt(s) : Path.TangentAt(Path.Length - s) * -1;

        public (double From, double To) Cut(double s) => AtStart ? (0, s) : (Path.Length - s, Path.Length);
    }

    // ---------------- носы ----------------

    /// <summary>
    /// Две кромки, расходящиеся из одной точки по обе стороны разделительной (островка), не сходятся в ноль:
    /// они обрезаются там, где между ними 2R, и замыкаются полуокружностью R = <see cref="DesignRadii.Nose"/>
    /// (если элемент уже 2R — там, где он шире всего, радиусом в половину ширины).
    /// </summary>
    public static void WedgeNoses(List<Line> lines, List<OutputCurve> extra)
    {
        static bool TouchesMedian(Piece p) => p.Lower?.Type == ElementType.Median || p.Upper?.Type == ElementType.Median;

        var ends = new List<End>();
        foreach (var line in lines.Where(l => l.Role == Roles.Edge && l.Path.Length > Tolerance.Eps))
        {
            if (TouchesMedian(line.Run.Pieces[0]))
            {
                ends.Add(new End(line, true));
            }

            if (TouchesMedian(line.Run.Pieces[line.Run.Pieces.Count - 1]))
            {
                ends.Add(new End(line, false));
            }
        }

        var used = new HashSet<int>();
        for (var i = 0; i < ends.Count; i++)
        {
            for (var j = i + 1; j < ends.Count && !used.Contains(i); j++)
            {
                var (a, b) = (ends[i], ends[j]);
                if (used.Contains(j) || a.Line == b.Line || a.Point.DistanceTo(b.Point) > 1e-3 || a.Inward(0).Dot(b.Inward(0)) <= 0)
                {
                    continue;
                }

                if (Nose(a, b, DesignRadii.Nose) is { } nose)
                {
                    extra.Add(nose);
                    used.Add(i);
                    used.Add(j);
                }
            }
        }
    }

    private static OutputCurve? Nose(End a, End b, double radius)
    {
        double Gap(double s)
        {
            var p = a.At(s);
            return p.DistanceTo(b.Path.PointAt(b.Path.ClosestParameter(p)));
        }

        // Идём от вершины, пока расстояние между кромками растёт.
        const double step = 0.25;
        var target = 2 * radius;
        double? hit = null;
        var (best, bestGap) = (0.0, 0.0);
        for (var s = step; s <= a.Path.Length + Tolerance.Eps && s - best <= 2; s += step)
        {
            var g = Gap(Math.Min(s, a.Path.Length));
            if (g >= target)
            {
                hit = Math.Min(s, a.Path.Length);
                break;
            }

            if (g > bestGap + 1e-9)
            {
                (best, bestGap) = (Math.Min(s, a.Path.Length), g);
            }
        }

        var at = best;
        if (hit is { } h)
        {
            var (lo, hi) = (Math.Max(0, h - step), h);
            for (var k = 0; k < 50; k++)
            {
                var mid = (lo + hi) / 2;
                (lo, hi) = Gap(mid) >= target ? (lo, mid) : (mid, hi);
            }

            at = hi;
        }

        var p1 = a.At(at);
        var t2 = b.Path.ClosestParameter(p1);
        var p2 = b.Path.PointAt(t2);
        var r = p1.DistanceTo(p2) / 2;
        if (r <= Tolerance.Eps)
        {
            return null;
        }

        var tip = ((p1 + p2) * 0.5) - (a.Inward(at) * r);
        var arc = ArcSeg.Through(p1, tip, p2) ?? (Segment)new LineSeg(p1, p2);
        a.Line.Cuts.Add(a.Cut(at));
        b.Line.Cuts.Add(b.AtStart ? (0, t2) : (t2, b.Path.Length));
        return new OutputCurve(new Path2(new[] { arc }), a.Line.Layer, Roles.Cap);
    }

    // ---------------- велодорожки ----------------

    /// <summary>
    /// Изломы кромок и оси велодорожки скругляются радиусом <see cref="DesignRadii.Bike"/>, если не помещается —
    /// наибольшим до <see cref="DesignRadii.BikeMin"/>, иначе предупреждение. Переходы у остановок
    /// (<paramref name="skip"/>, расстояния от начала оси) скругляются при построении.
    /// </summary>
    public static void BikeCorners(Path2 axis, Road road, List<Line> lines, IReadOnlyList<(double A, double B)> skip, List<string> warnings)
    {
        foreach (var line in lines.Where(l => (l.Layer == OutputLayer.Bike && l.Role == Roles.Edge) || l.Role == Roles.BikeCenter))
        {
            var path = line.Path;
            var j = 1;
            while (j < path.Segments.Count)
            {
                var (a, b) = (path.Segments[j - 1], path.Segments[j]);
                var turn = Math.Abs(Math.Atan2(a.EndTangent.Cross(b.StartTangent), a.EndTangent.Dot(b.StartTangent)));
                var x = axis.ClosestParameter(b.Start);
                if (turn < DesignRadii.MinTurn || !a.End.AlmostEquals(b.Start) || skip.Any(r => x > r.A - 0.01 && x < r.B + 0.01))
                {
                    j++;
                    continue;
                }

                if (Round(path, j, DesignRadii.Bike, DesignRadii.BikeMin) is { } rounded)
                {
                    path = rounded;
                    j += 2;
                    continue;
                }

                Warn(warnings, string.Format(CultureInfo.InvariantCulture, "Велодорожка: излом у {0} не скругляется радиусом {1:0.#} м и больше.", StationFormat.Format(road.StationStart + x), DesignRadii.BikeMin));
                j++;
            }

            line.Path = path;
        }
    }

    /// <summary>Скругление стыка радиусом <paramref name="radius"/>, если не помещается — наибольшим не меньше <paramref name="min"/>.</summary>
    private static Path2? Round(Path2 path, int joint, double radius, double min)
    {
        if (Fillets.Round(path, joint, radius) is { } full)
        {
            return full;
        }

        if (Fillets.Round(path, joint, min) is not { } best)
        {
            return null;
        }

        var (lo, hi) = (min, radius);
        for (var k = 0; k < 20; k++)
        {
            var mid = (lo + hi) / 2;
            if (Fillets.Round(path, joint, mid) is { } ok)
            {
                (lo, best) = (mid, ok);
            }
            else
            {
                hi = mid;
            }
        }

        return best;
    }

    /// <summary>
    /// Тупик велодорожки у тротуара: вместо поперечного торца свободная кромка (не со стороны тротуара) уходит дугой
    /// к кромке тротуара; радиус <see cref="DesignRadii.Bike"/>, если не хватает длины — меньше (не меньше <see cref="DesignRadii.BikeMin"/>).
    /// </summary>
    public static void BikeEnds(CrossSection cs, Path2 axis, Road road, List<Line> lines, List<OutputCurve> extra, List<string> warnings)
    {
        foreach (var e in cs.BikeEnds)
        {
            var bike = e.Bike;
            var sidewalkOuter = e.Sidewalk.Order > bike.Order;
            var free = sidewalkOuter ? bike.InnerOffset : bike.OuterOffset;
            var shared = sidewalkOuter ? bike.OuterOffset : bike.InnerOffset;
            double V(PiecewiseLinear f) => e.Ahead ? f.Left(e.X) : f.Right(e.X);
            var (oFree, oShared) = (V(free), V(shared));
            var w = Math.Abs(oShared - oFree);
            if (w <= Tolerance.Eps)
            {
                continue;
            }

            // Длина велодорожки полной ширины до тупика.
            var dir = e.Ahead ? 1.0 : -1.0;
            var xs = bike.Width.Points.Select(p => p.X).Concat(new[] { 0.0, cs.Length })
                .Where(x => (e.X - x) * dir > Tolerance.Eps).ToList();
            var available = xs.Count == 0 ? 0 : xs.Min(x => Math.Abs(e.X - x));
            var radius = Math.Max(w, Math.Min(DesignRadii.Bike, ((available * available) + (w * w)) / (2 * w)));
            if (radius < DesignRadii.BikeMin - Tolerance.Eps)
            {
                Warn(warnings, string.Format(CultureInfo.InvariantCulture, "Тупик велодорожки у {0}: радиус {1:0.##} м меньше {2:0.#} м.", StationFormat.Format(road.StationStart + e.X), radius, DesignRadii.BikeMin));
            }

            var dx = Math.Min(available, Math.Sqrt(Math.Max(0, (2 * radius * w) - (w * w))));
            var start = e.X - (dir * dx);
            var s = PointAt(axis, start, oFree);
            var end = PointAt(axis, e.X, oShared);
            var t = axis.TangentAt(Math.Max(0, Math.Min(axis.Length, start))) * dir;
            var n = axis.TangentAt(Math.Max(0, Math.Min(axis.Length, start))).PerpLeft * Math.Sign(oShared - oFree);
            var half = Math.Asin(Math.Min(1, dx / radius)) / 2;
            var mid = s + (t * (radius * Math.Sin(half))) + (n * (radius * (1 - Math.Cos(half))));
            extra.Add(new OutputCurve(new Path2(new[] { ArcSeg.Through(s, mid, end) ?? (Segment)new LineSeg(s, end) }), OutputLayers.EdgeOf(ElementType.Bike), Roles.Edge));

            // Поперечный торец (скачок смещения) убирается.
            var capA = PointAt(axis, e.X, oFree);
            foreach (var line in lines)
            {
                for (var i = 0; i < line.Path.Segments.Count; i++)
                {
                    var seg = line.Path.Segments[i];
                    var isCap = (seg.Start.DistanceTo(capA) < 1e-3 && seg.End.DistanceTo(end) < 1e-3)
                                || (seg.Start.DistanceTo(end) < 1e-3 && seg.End.DistanceTo(capA) < 1e-3);
                    if (isCap)
                    {
                        line.Cuts.Add((line.Path.SegmentStart(i), line.Path.SegmentStart(i) + seg.Length));
                    }
                }
            }
        }
    }

    private static Vec2 PointAt(Path2 axis, double x, double offset)
    {
        var s = Math.Max(0, Math.Min(axis.Length, x));
        return axis.PointAt(s) + (axis.TangentAt(s).PerpLeft * offset);
    }

    private static void Warn(List<string> warnings, string message)
    {
        if (!warnings.Contains(message))
        {
            warnings.Add(message);
        }
    }
}
