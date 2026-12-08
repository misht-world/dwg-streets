using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

/// <summary>
/// Подстраховка от сбоев построения (этап 6б): построенный план сверяется с заданным поперечником. Ширина проезжей
/// части, тротуара и велодорожки по построенным кромкам не меньше заданной (допуск <see cref="WidthTolerance"/>).
/// </summary>
public static class BuildChecks
{
    /// <summary>Допуск ширины, м (значение пользователя).</summary>
    public const double WidthTolerance = 0.001;

    /// <summary>Шаг сверки вдоль оси, м.</summary>
    public const double Step = OffsetProfile.SampleStep;

    private static readonly ElementType[] Checked = { ElementType.Carriageway, ElementType.Sidewalk, ElementType.Bike };

    /// <summary>
    /// Ширины по построенным кромкам <paramref name="curves"/>: поперечный луч каждые <see cref="Step"/> м, кромки
    /// элемента — ближайшие к заданным пересечения. Узкое место элемента — одна проблема (в самом узком месте); кромка
    /// не на своём месте (не построена) — одна проблема на элемент, с участком.
    /// <paramref name="areas"/> — контуры поперечных элементов (въезды, переходы, устья проездов): под ними кромки
    /// прерываются по замыслу, участок оси под ними не сверяется. <paramref name="arcs"/> — участки явных дуг на осях
    /// элементов (FILLET): там кромки идут по дуге, а не по поперечнику. <paramref name="bends"/> — закругления
    /// изломов велодорожки и тротуара по правилу: участок ± радиус от центра не сверяется. <paramref name="corners"/> —
    /// скругления кромки у отхода и возврата боковых проездов (место на оси, радиус).
    /// </summary>
    internal static List<Issue> Widths(
        Path2 axis, CrossSection cs, IReadOnlyList<OutputCurve> curves, IEnumerable<Path2>? areas = null, IEnumerable<(double From, double To)>? arcs = null,
        IEnumerable<Roundings.Bend>? bends = null, IEnumerable<(double S, double Radius)>? corners = null)
    {
        // Отрезки кромок с участками оси под ними: луч в точке s пересекается только с «своими».
        var placed = curves.Where(Fills.IsBoundary)
            .SelectMany(c => c.Path.Segments.Select(seg => (Curve: c, Seg: seg, Points: Samples(axis, seg))))
            .ToList();
        var index = placed.Select(x => (x.Seg, From: x.Points.Min(q => q.S) - Margin, To: x.Points.Max(q => q.S) + Margin)).ToList();
        var skips = (areas ?? Enumerable.Empty<Path2>()).Select(a => Span(axis, a))
            .Concat(Special(axis, curves))
            .Concat(placed.Where(x => x.Curve.Role == RoadGenerator.Roles.Edge).SelectMany(x => Across(axis, x.Points)))
            .Concat(Kinks(axis, cs))
            .Concat((arcs ?? Enumerable.Empty<(double From, double To)>()).Select(a => (From: a.From - Margin, To: a.To + Margin)))
            .Concat((bends ?? Enumerable.Empty<Roundings.Bend>()).Select(b => Around(axis, b.Center, b.EdgeRadii.DefaultIfEmpty(0).Max())))
            .Concat((corners ?? Enumerable.Empty<(double S, double Radius)>()).Select(c => (From: c.S - c.Radius - Margin, To: c.S + c.Radius + Margin)))
            .OrderBy(k => k.From)
            .ToList();
        var breaks = cs.Left.Concat(cs.Right).SelectMany(s => s.Width.BreaksWithin(0, axis.Length).Concat(s.InnerOffset.BreaksWithin(0, axis.Length)))
            .Distinct().OrderBy(x => x).ToList();
        var worst = new Dictionary<(ElementType Type, int Group), (double S, double Built, double Expected, double Mid)>();
        var missing = new Dictionary<(ElementType Type, int Group), (double From, double To, double Offset)>();
        for (var s = Step / 2; s < axis.Length; s += Step)
        {
            if (skips.Any(k => s >= k.From && s <= k.To) || breaks.Any(b => Math.Abs(b - s) < 0.01))
            {
                continue;
            }

            var hits = Hits(axis, s, index);
            var flat = new Dictionary<Side, bool>
            {
                [Side.Left] = cs.Left.All(sl => Flat(sl.InnerOffset, s) && Flat(sl.OuterOffset, s)),
                [Side.Right] = cs.Right.All(sl => Flat(sl.InnerOffset, s) && Flat(sl.OuterOffset, s)),
            };
            foreach (var band in Bands(cs, s).Where(b => b.Sides.All(sd => flat[sd])))
            {
                // Кромка не на своём месте (не построена или сдвинута) — тоже сбой, даже если полоса от этого шире.
                foreach (var edge in new[] { band.Lo, band.Hi })
                {
                    if (!hits.Any(h => Math.Abs(h - edge) <= WidthTolerance))
                    {
                        missing[band.Key] = missing.TryGetValue(band.Key, out var m) ? (m.From, s, m.Offset) : (s, s, edge);
                    }
                }

                if (hits.Count == 0)
                {
                    continue;
                }

                var builtLo = hits.OrderBy(h => Math.Abs(h - band.Lo)).First();
                var builtHi = hits.OrderBy(h => Math.Abs(h - band.Hi)).First();
                var built = builtHi - builtLo;
                var expected = band.Hi - band.Lo;
                if (built < expected - WidthTolerance && (!worst.TryGetValue(band.Key, out var w) || expected - built > w.Expected - w.Built))
                {
                    worst[band.Key] = (s, built, expected, (band.Lo + band.Hi) / 2);
                }
            }
        }

        var issues = worst.Select(p => Issue.OnAxis(
            string.Format(CultureInfo.InvariantCulture, "{0} {1:0.###} м вместо {2:0.###} м около {3:0} м от начала оси — сбой построения.", What(p.Key.Type), Math.Max(p.Value.Built, 0), p.Value.Expected, p.Value.S),
            p.Value.S, p.Value.Mid)).ToList();
        issues.AddRange(missing.Where(p => !worst.ContainsKey(p.Key)).Select(p => Issue.OnAxis(
            string.Format(CultureInfo.InvariantCulture, "{0}: кромка не на своём месте с {1:0} до {2:0} м от начала оси — сбой построения.", What(p.Key.Type), p.Value.From, p.Value.To),
            p.Value.From, p.Value.Offset)));
        return issues;
    }

    /// <summary>
    /// Дуги основной оси с радиусом меньше минимального радиуса шаблона (<see cref="RoadTemplate.MinAxisRadius"/>):
    /// предупреждение в середине дуги, на оси.
    /// </summary>
    public static List<Issue> AxisRadii(Path2 axis, RoadTemplate template)
    {
        var issues = new List<Issue>();
        if (template.MinAxisRadius is not { } min)
        {
            return issues;
        }

        var at = 0.0;
        foreach (var seg in axis.Segments)
        {
            if (seg is ArcSeg arc && arc.Radius < min - WidthTolerance)
            {
                var mid = at + (arc.Length / 2);
                issues.Add(Issue.OnAxis(
                    string.Format(CultureInfo.InvariantCulture, "Радиус оси R {0:0.#} м меньше минимального R {1:0.#} м шаблона «{2}» около {3:0} м от начала оси.", arc.Radius, min, template.Name, mid),
                    mid));
            }

            at += seg.Length;
        }

        return issues;
    }

    /// <summary>
    /// Полосы элементов в точке <paramref name="s"/>: смещения границ (влево — плюс). Проезжая часть без
    /// разделительной — одна полоса через ось (линии по оси нет); соприкасающиеся части проезжей части сливаются.
    /// </summary>
    private static List<((ElementType Type, int Group) Key, double Lo, double Hi, Side[] Sides)> Bands(CrossSection cs, double s)
    {
        var bands = cs.Left.Concat(cs.Right)
            .Where(sl => Checked.Contains(sl.Type) && sl.Width.At(s) > Tolerance.Eps)
            .GroupBy(sl => (sl.Type, sl.Group))
            .Select(g => (Key: g.Key,
                Lo: g.Min(sl => Math.Min(sl.InnerOffset.At(s), sl.OuterOffset.At(s))),
                Hi: g.Max(sl => Math.Max(sl.InnerOffset.At(s), sl.OuterOffset.At(s))),
                Sides: g.Select(sl => sl.Side).Distinct().ToArray()))
            .OrderBy(b => b.Lo)
            .ToList();
        var merged = new List<((ElementType Type, int Group) Key, double Lo, double Hi, Side[] Sides)>();
        foreach (var b in bands)
        {
            var last = merged.Count - 1;
            if (last >= 0 && b.Key.Type == ElementType.Carriageway && merged[last].Key.Type == ElementType.Carriageway
                && Math.Abs(merged[last].Hi - b.Lo) <= Tolerance.Eps)
            {
                merged[last] = (merged[last].Key, merged[last].Lo, b.Hi, merged[last].Sides.Concat(b.Sides).Distinct().ToArray());
            }
            else
            {
                merged.Add(b);
            }
        }

        return merged;
    }

    /// <summary>
    /// Граница параллельна оси около <paramref name="s"/> (±<see cref="Margin"/>). Пока на стороне улицы что-то
    /// в отгоне или сдвиге, линии строятся не по поперечнику напрямую (закругления, огибание, носы островков) — эту
    /// сторону там не сверяем.
    /// </summary>
    private static bool Flat(PiecewiseLinear f, double s)
    {
        var v = f.At(s);
        return Tolerance.AreEqual(f.Left(s - Margin), v) && Tolerance.AreEqual(f.Right(s + Margin), v)
            && f.BreaksWithin(s - Margin, s + Margin).All(x => Tolerance.AreEqual(f.Left(x), v) && Tolerance.AreEqual(f.Right(x), v));
    }

    /// <summary>
    /// Участки оси под поперечными элементами и углами (въезды, переходы, примыкания, торцы, закругления): кромки
    /// там прерываются по замыслу.
    /// </summary>
    private static IEnumerable<(double From, double To)> Special(Path2 axis, IReadOnlyList<OutputCurve> curves)
    {
        foreach (var c in curves.Where(c => c.Role is not (RoadGenerator.Roles.Edge or RoadGenerator.Roles.CenterLine or RoadGenerator.Roles.LaneDivider
                     or RoadGenerator.Roles.TrackAxis or RoadGenerator.Roles.BikeCenter or RoadGenerator.Roles.Arrow or RoadGenerator.Roles.BusLetter
                     or RoadGenerator.Roles.Zebra or RoadGenerator.Roles.BikeCrossingMark)))
        {
            yield return Span(axis, c.Path);
        }
    }

    /// <summary>
    /// Изломы оси без дуги: кромки у излома сходятся или расходятся по правилу шаблона — участок
    /// ± (наибольшее смещение × tg половины угла + <see cref="Margin"/>) не сверяется.
    /// </summary>
    private static IEnumerable<(double From, double To)> Kinks(Path2 axis, CrossSection cs)
    {
        var reach = cs.Left.Concat(cs.Right).SelectMany(sl => sl.OuterOffset.Points.Select(p => Math.Abs(p.Y))).DefaultIfEmpty(0).Max();
        var at = 0.0;
        for (var i = 0; i < axis.Segments.Count - 1; i++)
        {
            at += axis.Segments[i].Length;
            var (a, b) = (axis.Segments[i].TangentAt(axis.Segments[i].Length), axis.Segments[i + 1].TangentAt(0));
            var angle = Math.Acos(Math.Max(-1, Math.Min(1, a.Dot(b))));
            if (angle > 1e-6)
            {
                var half = (reach * Math.Tan(Math.Min(angle, Math.PI * 0.9) / 2)) + Margin;
                yield return (at - half, at + half);
            }
        }
    }

    /// <summary>Участок оси вокруг точки <paramref name="center"/> на <paramref name="radius"/> + <see cref="Margin"/>.</summary>
    private static (double From, double To) Around(Path2 axis, Vec2 center, double radius)
    {
        var at = OffsetProfile.Project(axis, center).S;
        return (at - radius - Margin, at + radius + Margin);
    }

    /// <summary>Участок оси под путём <paramref name="path"/> с запасом <see cref="Margin"/>.</summary>
    private static (double From, double To) Span(Path2 axis, Path2 path)
    {
        var ss = path.Segments.SelectMany(seg => Samples(axis, seg)).Select(q => q.S).ToList();
        return (ss.Min() - Margin, ss.Max() + Margin);
    }

    /// <summary>
    /// Точки отрезка для сверки с осью: концы, у дуги — ещё через <see cref="ArcStep"/> м; место на оси и
    /// направление отрезка в точке.
    /// </summary>
    private static List<(double S, Vec2 Tangent)> Samples(Path2 axis, Segment seg)
    {
        var n = seg is ArcSeg ? Math.Max(1, (int)Math.Ceiling(seg.Length / ArcStep)) : 1;
        var result = new List<(double S, Vec2 Tangent)>(n + 1);
        double? hint = null;
        for (var i = 0; i <= n; i++)
        {
            var u = seg.Length * i / n;
            var at = OffsetProfile.Project(axis, seg.PointAt(u), hint).S;
            hint = at;
            result.Add((at, seg.TangentAt(u)));
        }

        return result;
    }

    /// <summary>
    /// Кромки поперёк улицы (въезды, переходы, поперечные тротуары, проезды) — угол с осью больше 45°: продольные
    /// линии там прерываются.
    /// </summary>
    private static IEnumerable<(double From, double To)> Across(Path2 axis, List<(double S, Vec2 Tangent)> points) =>
        points.Where(q => Math.Abs(q.Tangent.Dot(axis.TangentAt(Math.Max(0, Math.Min(axis.Length, q.S))))) < AcrossCos)
            .Select(q => (q.S - Margin, q.S + Margin));

    private static readonly double AcrossCos = Math.Cos(Math.PI / 4);

    /// <summary>Шаг точек на дугах кромок, м.</summary>
    private const double ArcStep = 2.0;

    /// <summary>Запас вокруг особых мест, м.</summary>
    private const double Margin = 1.0;

    private static string What(ElementType type) => type switch
    {
        ElementType.Carriageway => "Проезжая часть",
        ElementType.Sidewalk => "Тротуар",
        _ => "Велодорожка",
    };

    /// <summary>Смещения (влево — плюс) пересечений поперечного луча в точке <paramref name="s"/> с кромками.</summary>
    private static List<double> Hits(Path2 axis, double s, IReadOnlyList<(Segment Seg, double From, double To)> index)
    {
        const double reach = 200;
        var p = axis.PointAt(s);
        var n = axis.TangentAt(s).PerpLeft;
        var ray = new LineSeg(p - (n * reach), p + (n * reach));
        var result = new List<double>();
        foreach (var e in index)
        {
            if (s < e.From || s > e.To)
            {
                continue;
            }

            foreach (var q in Intersections.Of(ray, e.Seg))
            {
                result.Add((q - p).Dot(n));
            }
        }

        return result;
    }
}
