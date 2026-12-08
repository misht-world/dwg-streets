using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using static SimpleRoad.Core.Generation.RoadGenerator;

namespace SimpleRoad.Core.Generation;

/// <summary>Радиусы скругления, заданные пользователем (2026-12-06); не нормы.</summary>
public static class DesignRadii
{
    /// <summary>Наименьший радиус «носа» элемента, сходящегося в ноль (разделительная, островок), м.</summary>
    public const double Nose = 1;

    /// <summary>Радиус скругления изломов велодорожки, м (желательный).</summary>
    public const double Bike = 10;

    /// <summary>Наименьший радиус скругления изломов велодорожки, м.</summary>
    public const double BikeMin = 4;

    /// <summary>Радиус тупого угла кромки на съезде / въезде бокового проезда, м (SPEC v2 §4).</summary>
    public const double SideRoadCorner = 12;

    /// <summary>Торец разделительной — от продолжения кромки пересекаемой проезжей части, м (SPEC v2 §4).</summary>
    public const double MedianEndGap = 4;

    /// <summary>Наибольший радиус полукруглого торца разделительной (шире 8 м — прямой торец со скруглениями R 4), м.</summary>
    public const double MedianNoseMax = 4;

    /// <summary>Излом меньше этого угла (рад) не скругляется: стыки дуг аппроксимации на кривой.</summary>
    internal const double MinTurn = 0.5 * Math.PI / 180;
}

/// <summary>Скругления готовых линий плана: носы разделительных, изломы велодорожек.</summary>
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

                if ((TangentNose(a, b, false) ?? TangentNose(b, a, false) ?? TangentNose(a, b, true) ?? Nose(a, b, DesignRadii.Nose)) is { } nose)
                {
                    extra.Add(nose);
                    used.Add(i);
                    used.Add(j);
                }
            }
        }
    }

    /// <summary>
    /// Нос между прямыми кромками: R <see cref="DesignRadii.Nose"/> в остром углу касается обеих. Если вторая кромка
    /// (<paramref name="b"/>, островок бокового проезда) за короткой диагональю поворачивает тупым углом, тот угол —
    /// R <see cref="DesignRadii.SideRoadCorner"/>; не хватает диагонали на обе дуги — R 1 касается изнутри R 12
    /// (диагональ «съедается»). Без угла — только R 1, если <paramref name="plain"/>. Кромки не прямые или дуги не
    /// помещаются — <c>null</c>.
    /// </summary>
    private static OutputCurve? TangentNose(End a, End b, bool plain)
    {
        static Segment? First(End e, int k) =>
            e.Path.Segments.Count <= k ? null : e.AtStart ? e.Path.Segments[k] : e.Path.Segments[e.Path.Segments.Count - 1 - k];

        if (First(a, 0) is not LineSeg la || First(b, 0) is not LineSeg lb)
        {
            return null;
        }

        var tip = a.Point;
        var (da, db) = (a.Inward(0), b.Inward(0));
        var alpha = Math.Acos(Math.Max(-1, Math.Min(1, da.Dot(db))));
        if (alpha < DesignRadii.MinTurn || alpha > Math.PI / 2)
        {
            return null;
        }

        var r1 = DesignRadii.Nose;
        var t1 = r1 / Math.Tan(alpha / 2);

        // Тупой угол второй кромки за диагональю — к прямой, параллельной первой кромке (островок бокового проезда).
        var corner = b.AtStart ? lb.End : lb.Start;
        var dc = First(b, 1) is LineSeg lc ? (b.AtStart ? lc.StartTangent : lc.EndTangent * -1) : (Vec2?)null;
        var hasCorner = dc is { } d && Math.Abs(d.Cross(da)) < Math.Sin(1 * Math.PI / 180) && d.Dot(da) > 0;
        if (!hasCorner)
        {
            if (!plain || t1 > la.Length - Tolerance.Eps || t1 > lb.Length - Tolerance.Eps)
            {
                return null;
            }

            var c = tip + ((da + db).Normalized() * (r1 / Math.Sin(alpha / 2)));
            var arc = ArcThrough(c, r1, tip + (da * t1), tip + (db * t1), tip);
            if (arc is null)
            {
                return null;
            }

            a.Line.Cuts.Add(a.Cut(t1));
            b.Line.Cuts.Add(b.Cut(t1));
            return new OutputCurve(new Path2(new Segment[] { arc }), a.Line.Layer, Roles.Cap);
        }

        var dC = dc!.Value;
        var next = First(b, 1)!;
        var beta = Math.Acos(Math.Max(-1, Math.Min(1, db.Dot(dC))));
        var r12 = DesignRadii.SideRoadCorner;
        var t12 = r12 * Math.Tan(beta / 2);
        if (t12 > next.Length - Tolerance.Eps)
        {
            return null;
        }

        var tc = corner + (dC * t12);
        var nc = dC.PerpLeft.Dot(tip - corner) > 0 ? dC.PerpLeft : dC.PerpLeft * -1;
        var c12 = tc + (nc * r12);
        var segments = new List<Segment>();
        Vec2 ta;
        double cutA;
        if (t1 + t12 <= lb.Length + Tolerance.Eps)
        {
            // Обе дуги помещаются: R 1 — диагональ — R 12.
            var c1 = tip + ((da + db).Normalized() * (r1 / Math.Sin(alpha / 2)));
            (ta, cutA) = (tip + (da * t1), t1);
            var tb = tip + (db * t1);
            var tb12 = corner - (db * t12);
            if (ArcThrough(c1, r1, ta, tb, tip) is not { } nose || ArcThrough(c12, r12, tb12, tc, corner) is not { } bend)
            {
                return null;
            }

            segments.Add(nose);
            if (tb.DistanceTo(tb12) > Tolerance.Eps)
            {
                segments.Add(new LineSeg(tb, tb12));
            }

            segments.Add(bend);
        }
        else
        {
            // Диагональ короче суммы касательных: центр R 1 — в 1 м от первой кромки и в 11 м от центра R 12.
            var na = da.PerpLeft.Dot(corner - tip) > 0 ? da.PerpLeft : da.PerpLeft * -1;
            var w = tip + (na * r1) - c12;
            var (p, q) = (w.Dot(da), w.LengthSquared - ((r12 - r1) * (r12 - r1)));
            var disc = (p * p) - q;
            if (disc < 0)
            {
                return null;
            }

            var u = -p - Math.Sqrt(disc);
            if (u < Tolerance.Eps || u > la.Length - Tolerance.Eps)
            {
                return null;
            }

            var c1 = tip + (na * r1) + (da * u);
            var touch = c12 + ((c1 - c12).Normalized() * r12);
            (ta, cutA) = (tip + (da * u), u);
            if (ArcThrough(c1, r1, ta, touch, tip) is not { } nose || ArcThrough(c12, r12, touch, tc, corner) is not { } bend)
            {
                return null;
            }

            segments.Add(nose);
            segments.Add(bend);
        }

        a.Line.Cuts.Add(a.Cut(cutA));
        b.Line.Cuts.Add(b.Cut(lb.Length + t12));
        return new OutputCurve(new Path2(segments), a.Line.Layer, Roles.Cap);
    }

    /// <summary>Дуга окружности (<paramref name="center"/>, <paramref name="radius"/>) от одной точки до другой, выпуклая в сторону <paramref name="toward"/>.</summary>
    private static ArcSeg? ArcThrough(Vec2 center, double radius, Vec2 from, Vec2 to, Vec2 toward)
    {
        var sum = (from - center) + (to - center);
        var dir = sum.Length > 1e-9 ? sum.Normalized() : (toward - center).Normalized();
        if (dir.Dot(toward - center) < 0)
        {
            dir = dir * -1;
        }

        return ArcSeg.Through(from, center + (dir * radius), to);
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
    /// наибольшим до <see cref="DesignRadii.BikeMin"/>, иначе предупреждение. На участках под явными дугами осей
    /// (<paramref name="explicitArcs"/>, FILLET пользователя) правило не действует — дуга главнее.
    /// </summary>
    public static IReadOnlyList<Bend> BikeCorners(Path2 axis, List<Line> lines, List<Issue> warnings, IReadOnlyList<(double From, double To)>? explicitArcs = null)
    {
        var bikeLines = lines.Where(l => (l.Layer == OutputLayer.Bike && l.Role == Roles.Edge) || l.Role == Roles.BikeCenter).ToList();
        var bends = ConcentricBikeBends(axis, bikeLines, explicitArcs);

        // Остальные изломы (не между прямыми, без соседних линий ленты) — каждый своим радиусом.
        foreach (var line in bikeLines)
        {
            var path = line.Path;
            var j = 1;
            while (j < path.Segments.Count)
            {
                var (a, b) = (path.Segments[j - 1], path.Segments[j]);
                var turn = Math.Abs(Math.Atan2(a.EndTangent.Cross(b.StartTangent), a.EndTangent.Dot(b.StartTangent)));
                var x = axis.ClosestParameter(b.Start);
                if (turn < DesignRadii.MinTurn || !a.End.AlmostEquals(b.Start)
                    || (explicitArcs?.Any(r => x >= r.From - ArcMargin && x <= r.To + ArcMargin) ?? false))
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

                Warn(warnings, Issue.Near(string.Format(CultureInfo.InvariantCulture, "Велодорожка: излом в {0:0.#} м от начала оси не скругляется радиусом {1:0.#} м и больше.", x, DesignRadii.BikeMin), b.Start));
                j++;
            }

            line.Path = path;
        }

        return bends;
    }

    /// <summary>
    /// Поворот ленты велодорожки: общий центр дуг всех её линий, направления до и после и радиусы кромок.
    /// </summary>
    public sealed record Bend(Vec2 Center, Vec2 In, Vec2 Out, IReadOnlyList<double> EdgeRadii);

    private sealed record BikeCorner(Line Line, Vec2 Point, Vec2 In, Vec2 Out);

    private static bool SameDirection(Vec2 a, Vec2 b) => Math.Abs(a.Cross(b)) < 1e-6 && a.Dot(b) > 0;

    /// <summary>Соседние изломы линий одной ленты (кромки, осевая) — в пределах, м.</summary>
    private const double BendCluster = 8;

    /// <summary>
    /// Изломы между прямыми у линий одной ленты велодорожки (кромки и осевая параллельны) скругляются концентрично:
    /// ближайшая к центру линия — <see cref="DesignRadii.Bike"/> (не помещается — меньше, до <see cref="DesignRadii.BikeMin"/>),
    /// остальные — тем же центром, так ширина ленты на повороте та же.
    /// </summary>
    private static List<Bend> ConcentricBikeBends(Path2 axis, List<Line> bikeLines, IReadOnlyList<(double From, double To)>? explicitArcs)
    {
        var corners = new List<BikeCorner>();
        foreach (var line in bikeLines)
        {
            var segs = line.Path.Segments;
            for (var j = 1; j < segs.Count; j++)
            {
                if (segs[j - 1] is not LineSeg a || segs[j] is not LineSeg b || !a.End.AlmostEquals(b.Start))
                {
                    continue;
                }

                var turn = Math.Abs(Math.Atan2(a.EndTangent.Cross(b.StartTangent), a.EndTangent.Dot(b.StartTangent)));
                var x = axis.ClosestParameter(b.Start);
                if (turn < DesignRadii.MinTurn || (explicitArcs?.Any(r => x >= r.From - ArcMargin && x <= r.To + ArcMargin) ?? false))
                {
                    continue;
                }

                corners.Add(new BikeCorner(line, a.End, a.EndTangent, b.StartTangent));
            }
        }

        var bends = new List<Bend>();
        var taken = new bool[corners.Count];
        for (var i = 0; i < corners.Count; i++)
        {
            if (taken[i])
            {
                continue;
            }

            var cluster = new List<BikeCorner> { corners[i] };
            taken[i] = true;
            for (var k = i + 1; k < corners.Count; k++)
            {
                var c = corners[k];
                if (!taken[k] && cluster.All(x => x.Line != c.Line) && SameDirection(c.In, corners[i].In) && SameDirection(c.Out, corners[i].Out)
                    && c.Point.DistanceTo(corners[i].Point) <= BendCluster)
                {
                    cluster.Add(c);
                    taken[k] = true;
                }
            }

            var first = cluster[0];
            var side = Math.Sign(first.In.Cross(first.Out));
            var (nIn, nOut) = (first.In.PerpLeft * side, first.Out.PerpLeft * side);
            var toCenter = (nIn + nOut) / (1 + nIn.Dot(nOut));
            var inner = cluster.OrderByDescending(c => (c.Point - first.Point).Dot(nIn)).First();

            (Path2[] Paths, Vec2 Center, double[] Radii)? Try(double r)
            {
                var center = inner.Point + (toCenter * r);
                var paths = new Path2[cluster.Count];
                var radii = new double[cluster.Count];
                for (var n = 0; n < cluster.Count; n++)
                {
                    var c = cluster[n];
                    radii[n] = (center - c.Point).Dot(nIn);
                    var joint = Fillets.JointAt(c.Line.Path, c.Point, 1e-6);
                    if (radii[n] <= Tolerance.Eps || joint < 1 || Fillets.Round(c.Line.Path, joint, radii[n]) is not { } rounded)
                    {
                        return null;
                    }

                    paths[n] = rounded;
                }

                return (paths, center, radii);
            }

            var best = Try(DesignRadii.Bike);
            if (best is null && Try(DesignRadii.BikeMin) is { } low)
            {
                best = low;
                var (lo, hi) = (DesignRadii.BikeMin, DesignRadii.Bike);
                for (var k = 0; k < 20; k++)
                {
                    var mid = (lo + hi) / 2;
                    if (Try(mid) is { } ok)
                    {
                        (lo, best) = (mid, ok);
                    }
                    else
                    {
                        hi = mid;
                    }
                }
            }

            if (best is not { } done)
            {
                continue; // скругляется по одной линии (ниже) или предупреждение
            }

            for (var n = 0; n < cluster.Count; n++)
            {
                cluster[n].Line.Path = done.Paths[n];
            }

            var edgeRadii = cluster.Select((c, n) => (c, n)).Where(t => t.c.Line.Role == Roles.Edge).Select(t => done.Radii[t.n]).ToList();
            bends.Add(new Bend(done.Center, first.In, first.Out, edgeRadii));
        }

        return bends;
    }

    /// <summary>Наибольший промежуток между кромкой проезжей части и велодорожкой, при котором кромка следует ей, м.</summary>
    private const double CurbBikeGap = 3;

    /// <summary>Линия — кромка тротуара (с одной из сторон линии — тротуар).</summary>
    private static bool BordersSidewalk(Line line) =>
        line.Run.Pieces.Any(p => p.Lower?.Type == ElementType.Sidewalk || p.Upper?.Type == ElementType.Sidewalk);

    /// <summary>
    /// Углы линий у поворота велодорожки скругляются концентрично ей (тем же центром, с тем же отступом). Острый угол
    /// кромки тротуара — всегда, с обеих сторон поворота: ширина тротуара на обходе та же поперёк (на любом удалении).
    /// Прочие линии — если угол (или его скругление) подходит к велодорожке ближе, чем на прямых участках (внутренняя
    /// сторона поворота): кромка проезжей части сохраняет отступ (SPEC §4: 0,75 м; не дальше <see cref="CurbBikeGap"/>).
    /// </summary>
    public static void AlongBike(List<Line> lines, IReadOnlyList<Bend> bends, List<Issue> warnings)
    {
        if (bends.Count == 0)
        {
            return;
        }

        foreach (var line in lines.Where(l => l.Role == Roles.Edge && (l.Layer == OutputLayer.Carriageway || (l.Layer != OutputLayer.Bike && BordersSidewalk(l)))))
        {
            var sidewalk = BordersSidewalk(line);
            foreach (var bend in bends)
            {
                var path = line.Path;
                var segs = path.Segments;
                for (var j = 1; j < segs.Count; j++)
                {
                    // Острый угол между прямыми или дуга между ними.
                    LineSeg? a = segs[j - 1] as LineSeg;
                    LineSeg? b = segs[j] as LineSeg;
                    var arc = -1;
                    if (b is null && segs[j] is ArcSeg && j + 1 < segs.Count)
                    {
                        (b, arc) = (segs[j + 1] as LineSeg, j);
                    }

                    if (a is null || b is null || !SameDirection(a.EndTangent, bend.In) || !SameDirection(b.StartTangent, bend.Out))
                    {
                        continue;
                    }

                    var side = Math.Sign(bend.In.Cross(bend.Out));
                    var (nIn, nOut) = (bend.In.PerpLeft * side, bend.Out.PerpLeft * side);
                    var radius = (bend.Center - a.End).Dot(nIn);
                    if (radius <= Tolerance.Eps || Math.Abs(radius - (bend.Center - b.Start).Dot(nOut)) > 1e-6)
                    {
                        continue;
                    }

                    var near = bend.EdgeRadii.OrderBy(r => Math.Abs(r - radius)).FirstOrDefault();
                    var gap = Math.Abs(near - radius);
                    if (bend.EdgeRadii.Count == 0 || (!sidewalk && gap > CurbBikeGap))
                    {
                        continue;
                    }

                    // Где сейчас кромка ближе всего к дуге велодорожки.
                    double Clearance(Vec2 p) => Math.Abs(p.DistanceTo(bend.Center) - near);
                    var corner = a.End + (a.EndTangent * ((b.Start - a.End).Cross(b.StartTangent) / a.EndTangent.Cross(b.StartTangent)));
                    var clearance = arc < 0
                        ? Clearance(a.End)
                        : Enumerable.Range(0, 21).Select(k => Clearance(segs[arc].PointAt(segs[arc].Length * k / 20))).Min();

                    // Острый угол кромки тротуара — всегда концентрично (и с внешней стороны поворота: ширина та же
                    // поперёк на всём обходе); остальные — если подходят к велодорожке ближе, чем на прямых.
                    if ((!sidewalk || arc >= 0) && clearance >= gap - 1e-3)
                    {
                        continue;
                    }

                    var sharp = arc < 0
                        ? path
                        : new Path2(segs.Take(j - 1).Append(new LineSeg(a.Start, corner)).Append(new LineSeg(corner, b.End)).Concat(segs.Skip(j + 2)));
                    if (Fillets.Round(sharp, j, radius) is { } rounded)
                    {
                        line.Path = rounded;
                    }
                    else
                    {
                        Warn(warnings, Issue.Near(
                            string.Format(
                                CultureInfo.InvariantCulture,
                                sidewalk ? "Тротуар у поворота велодорожки: скругление R {0:0.##} м (в {1:0.##} м от велодорожки) не помещается — тротуар там уже."
                                    : "Кромка у поворота велодорожки: скругление R {0:0.##} м (отступ {1:0.##} м) не помещается.",
                                radius,
                                gap),
                            corner));
                    }

                    break;
                }
            }
        }
    }

    /// <summary>
    /// Тупые углы кромки проезжей части там, где от неё отходит (или возвращается) боковой проезд:
    /// скругление <see cref="DesignRadii.SideRoadCorner"/>, не помещается — наибольшим возможным, иначе предупреждение.
    /// </summary>
    public static void SideRoadCorners(Path2 axis, List<Line> lines, IReadOnlyList<(Side Side, double S)> positions, List<Issue> warnings)
    {
        if (positions.Count == 0)
        {
            return;
        }

        foreach (var line in lines.Where(l => l.Layer == OutputLayer.Carriageway && l.Role == Roles.Edge))
        {
            var first = line.Run.Pieces[0];
            var side = first.Lower?.Side ?? first.Upper?.Side;
            var here = positions.Where(p => p.Side == side).Select(p => p.S).ToList();
            if (here.Count == 0)
            {
                continue;
            }

            var path = line.Path;
            for (var j = 1; j < path.Segments.Count; j++)
            {
                var (a, b) = (path.Segments[j - 1], path.Segments[j]);
                var turn = Math.Abs(Math.Atan2(a.EndTangent.Cross(b.StartTangent), a.EndTangent.Dot(b.StartTangent)));
                var x = axis.ClosestParameter(b.Start);
                if (turn < DesignRadii.MinTurn || !a.End.AlmostEquals(b.Start) || !here.Any(p => Math.Abs(p - x) <= 1))
                {
                    continue;
                }

                if (Round(path, j, DesignRadii.SideRoadCorner, 1) is { } rounded)
                {
                    path = rounded;
                    j++;
                }
                else
                {
                    Warn(warnings, Issue.Near(string.Format(CultureInfo.InvariantCulture, "Боковой проезд: угол кромки в {0:0.#} м от начала оси не скругляется.", x), b.Start));
                }
            }

            line.Path = path;
        }
    }

    /// <summary>Запас вокруг явной дуги, в котором правило скругления велодорожки не действует, м.</summary>
    private const double ArcMargin = 1;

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

    /// <summary>Одно сообщение — один раз (одинаковый текст с другим местом не повторяется).</summary>
    private static void Warn(List<Issue> warnings, Issue issue)
    {
        if (!warnings.Any(w => w.Message == issue.Message))
        {
            warnings.Add(issue);
        }
    }
}
