using System;
using System.Collections.Generic;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

/// <summary>
/// Поперечный тротуар (SPEC v2 §5): ось — прямая поперёк улицы; режет газон и разделительную (кромки тротуара там
/// рисуются), через проезжую часть и велодорожку — переход, контур пунктиром; с продольным тротуаром сливается,
/// внутренние углы — фаски (§4: 1 м). Кромки проезжей части и велодорожки не прерываются.
/// </summary>
public static class CrossSidewalks
{
    /// <summary>
    /// Положение по двум точкам оси: место — где прямая через точки пересекает основную ось, угол — к её направлению
    /// (против часовой, 90° — перпендикулярно), начало и конец — расстояния от этого места вдоль оси тротуара.
    /// Прямая не пересекает основную ось или почти параллельна ей — <see cref="GeometryException"/>.
    /// </summary>
    public static (double S, double Angle, double Start, double End) Place(Path2 main, Vec2 p0, Vec2 p1, double? hint = null)
    {
        var v = p1 - p0;
        if (v.Length <= Tolerance.Eps)
        {
            throw new GeometryException("точки оси поперечного тротуара совпадают");
        }

        var dir = v / v.Length;
        var reach = main.Length + v.Length + p0.DistanceTo(main.PointAt(0)) + p0.DistanceTo(main.End);
        var hits = main.IntersectionParameters(new LineSeg(p0 - (dir * reach), p0 + (dir * reach)));
        if (hits.Count == 0)
        {
            throw new GeometryException("ось поперечного тротуара должна пересекать основную ось улицы (продолжением)");
        }

        var mid = (p0 + p1) / 2;
        var s = hint is { } h ? hits.OrderBy(x => Math.Abs(x - h)).First() : hits.OrderBy(x => main.PointAt(x).DistanceTo(mid)).First();
        var t = main.TangentAt(s);
        if (dir.Dot(t.PerpLeft) < 0)
        {
            dir = -dir;
        }

        var angle = Math.Atan2(dir.Dot(t.PerpLeft), dir.Dot(t)) * 180 / Math.PI;
        if (angle < Crossings.MinAngle - Tolerance.Eps || angle > Crossings.MaxAngle + Tolerance.Eps)
        {
            throw new GeometryException($"угол поперечного тротуара к оси улицы меньше {Crossings.MinAngle:0}°");
        }

        var origin = main.PointAt(s);
        var (a, b) = ((p0 - origin).Dot(dir), (p1 - origin).Dot(dir));
        return (s, angle, Math.Min(a, b), Math.Max(a, b));
    }

    private static (Vec2 Origin, Vec2 Dir)? Frame(Path2 main, CrossPlacement c)
    {
        if (c.S < -Tolerance.Eps || c.S > main.Length + Tolerance.Eps)
        {
            return null;
        }

        var s = Math.Min(Math.Max(c.S, 0), main.Length);
        var t = main.TangentAt(s);
        var a = Math.Min(Math.Max(c.Angle, Crossings.MinAngle), Crossings.MaxAngle) * Math.PI / 180;
        return (main.PointAt(s), (t * Math.Cos(a)) + (t.PerpLeft * Math.Sin(a)));
    }

    /// <summary>Ось на плане: от начала до конца; <c>null</c> — вне основной оси или нулевой длины.</summary>
    public static Path2? Axis(Path2 main, StreetElement e)
    {
        if (e.Cross is not { } c || c.Length - c.Start <= Tolerance.Eps || Frame(main, c) is not { } f)
        {
            return null;
        }

        return new Path2(new Segment[] { new LineSeg(f.Origin + (f.Dir * c.Start), f.Origin + (f.Dir * c.Length)) });
    }

    /// <summary>Поперечный тротуар по оси, отредактированной на чертеже.</summary>
    public static StreetElement FromAxis(Path2 main, StreetElement e, Path2 drawn)
    {
        var c = e.Cross ?? throw new GeometryException($"Элемент {e.Id} — не поперечный.");
        var (s, angle, start, end) = Place(main, drawn.Start, drawn.End, c.S);
        return e with { Cross = c with { S = s, Angle = angle, Start = start, Length = end } };
    }

    // ---------------- план ----------------

    private enum Look
    {
        /// <summary>Кромка тротуара (в газоне, разделительной, за улицей).</summary>
        Edge,

        /// <summary>Контур перехода пунктиром (через проезжую часть и велодорожку).</summary>
        Dash,

        /// <summary>Не рисуется (внутри продольного тротуара — сливаются).</summary>
        None,
    }

    private static Look LookIn(Slot? slot) => slot?.Type switch
    {
        ElementType.Carriageway or ElementType.Bike or ElementType.TramBed => Look.Dash,
        ElementType.Sidewalk => Look.None,
        _ => Look.Edge,
    };

    /// <summary>Линия улицы, которую тротуар режет: не кромка проезжей части, велодорожки, трамвая.</summary>
    private static bool IsCut(RoadGenerator.Piece p) => LookIn(p.Lower) != Look.Dash && LookIn(p.Upper) != Look.Dash;

    /// <summary>Внутренний угол с фаской: граница продольного тротуара с газоном (разделительной).</summary>
    private static bool IsChamfered(RoadGenerator.Piece p) =>
        (LookIn(p.Lower), LookIn(p.Upper)) is (Look.None, Look.Edge) or (Look.Edge, Look.None) && p.Lower is not null && p.Upper is not null;

    /// <summary>Поперечные тротуары улицы на плане.</summary>
    internal static void Apply(Path2 main, Street street, CrossSection cs, List<RoadGenerator.Line> lines, List<OutputCurve> output, List<string> warnings)
    {
        foreach (var e in street.Elements.Where(x => x.Attach == AttachKind.CrossSidewalk))
        {
            var c = e.Cross!;
            if (Frame(main, c) is not { } f || c.Length - c.Start <= Tolerance.Eps)
            {
                warnings.Add($"Поперечный тротуар {e.Id}: вне основной оси — не построен.");
                continue;
            }

            var width = e.Element.TotalWidth;
            var across = f.Dir.PerpLeft;
            var a = f.Origin + (f.Dir * c.Start);
            var b = f.Origin + (f.Dir * c.Length);
            var axis = new LineSeg(a, b);
            var sides = new[] { 1.0, -1.0 }
                .Select(k => new Path2(new Segment[] { new LineSeg(a + (across * (k * width / 2)), b + (across * (k * width / 2))) }))
                .ToArray();
            var removed = new[] { new List<(double From, double To)>(), new List<(double From, double To)>() };
            var edges = lines.Where(l => l.Role == RoadGenerator.Roles.Edge).ToList();

            // Линии улицы, пересечённые тротуаром: вырез (с фасками у продольного тротуара).
            foreach (var line in edges)
            {
                var onAxis = line.Path.IntersectionParameters(axis);
                if (onAxis.Count == 0)
                {
                    continue;
                }

                var reference = onAxis[0];
                var hits = sides.Select(sd => Hits(line.Path, sd).OrderBy(h => Math.Abs(h - reference)).Cast<double?>().FirstOrDefault()).ToArray();
                var at = OffsetProfile.Project(main, line.Path.PointAt(reference), c.S).S;
                if (hits[0] is not { } h0 || hits[1] is not { } h1 || line.Run.PieceAt(at) is not { } piece || !IsCut(piece))
                {
                    continue;
                }

                var (lo, hi) = (Math.Min(h0, h1), Math.Max(h0, h1));
                if (IsChamfered(piece) && c.Cut > Tolerance.Eps)
                {
                    for (var k = 0; k < 2; k++)
                    {
                        var h = hits[k]!.Value;
                        var corner = line.Path.PointAt(h);
                        var t = sides[k].ClosestParameter(corner);
                        var toward = LookIn(SlotAt(main, cs, c.S, sides[k].PointAt(Math.Min(t + 0.25, sides[k].Length)))) == Look.Edge ? 1.0 : -1.0;
                        var tA = t + (toward * c.Cut);
                        if (tA < 0 || tA > sides[k].Length)
                        {
                            continue;
                        }

                        var hB = Math.Abs(h - lo) <= Math.Abs(h - hi) ? h - c.Cut : h + c.Cut;
                        if (hB < 0 || hB > line.Path.Length)
                        {
                            continue;
                        }

                        removed[k].Add((Math.Min(t, tA), Math.Max(t, tA)));
                        output.Add(new OutputCurve(new Path2(new Segment[] { new LineSeg(sides[k].PointAt(tA), line.Path.PointAt(hB)) }), OutputLayer.Sidewalk, RoadGenerator.Roles.Chamfer));
                        (lo, hi) = (Math.Min(lo, hB), Math.Max(hi, hB));
                    }
                }

                line.Cuts.Add((lo, hi));
            }

            // Кромки тротуара: в газоне — линия тротуара, через проезжую часть и велодорожку — пунктир, в тротуаре — нет.
            for (var k = 0; k < 2; k++)
            {
                var path = sides[k];
                var xs = new List<double> { 0, path.Length };
                foreach (var line in edges)
                {
                    xs.AddRange(Hits(path, line.Path));
                }

                xs = xs.Distinct().OrderBy(x => x).ToList();
                for (var i = 1; i < xs.Count; i++)
                {
                    if (xs[i] - xs[i - 1] <= Tolerance.Eps)
                    {
                        continue;
                    }

                    var look = LookIn(SlotAt(main, cs, c.S, path.PointAt((xs[i] + xs[i - 1]) / 2)));
                    if (look == Look.None)
                    {
                        continue;
                    }

                    foreach (var part in Subtract(xs[i - 1], xs[i], removed[k]).Select(r => path.Sub(r.From, r.To)))
                    {
                        output.Add(look == Look.Dash
                            ? new OutputCurve(part, OutputLayer.Crossing, RoadGenerator.Roles.Crossing)
                            : new OutputCurve(part, OutputLayer.Sidewalk, RoadGenerator.Roles.CrossSidewalk));
                    }
                }
            }
        }
    }

    /// <summary>Слот (любой стороны), в который попадает точка; снаружи улицы — <c>null</c>.</summary>
    private static Slot? SlotAt(Path2 main, CrossSection cs, double hint, Vec2 p)
    {
        var (s, offset, _) = OffsetProfile.Project(main, p, hint);
        return cs.Left.Concat(cs.Right).Where(x => x.Width.At(s) > Tolerance.Eps)
            .FirstOrDefault(x =>
            {
                var (lo, hi) = (Math.Min(x.InnerOffset.At(s), x.OuterOffset.At(s)), Math.Max(x.InnerOffset.At(s), x.OuterOffset.At(s)));
                return offset >= lo - Tolerance.Eps && offset <= hi + Tolerance.Eps;
            });
    }

    /// <summary>Интервал [a, b] без интервалов <paramref name="removed"/>.</summary>
    private static IEnumerable<(double From, double To)> Subtract(double a, double b, IEnumerable<(double From, double To)> removed)
    {
        var pieces = new List<(double From, double To)> { (a, b) };
        foreach (var (ra, rb) in removed)
        {
            pieces = pieces.SelectMany(p => new[] { (p.From, Math.Min(p.To, ra)), (Math.Max(p.From, rb), p.To) })
                .Where(p => p.Item2 - p.Item1 > Tolerance.Eps)
                .ToList();
        }

        return pieces;
    }

    private static IEnumerable<double> Hits(Path2 path, Path2 other) =>
        other.Segments.SelectMany(path.IntersectionParameters).Distinct().OrderBy(h => h);
}
