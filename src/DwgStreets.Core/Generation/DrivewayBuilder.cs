using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

/// <summary>
/// Примыкание проезда с прилегающей территории: кромки проезда, закругления радиусом R к кромке крайней
/// проезжей части, вырезы в пересекаемых линиях, бортовой камень в створе (отдельная линия на своём слое). При «сквозном тротуаре» линии тротуара не прерываются,
/// а кромки проезда обрываются на его границах.
/// </summary>
internal static class DrivewayBuilder
{
    /// <summary>Длина вспомогательной прямой кромки проезда наружу, м.</summary>
    private const double Reach = 500;

    public static void Apply(
        CrossSection cs,
        Path2 axis,
        DrivewayAt at,
        List<RoadGenerator.Line> lines,
        List<OutputCurve> output,
        List<string> warnings)
    {
        var dw = at.Event;
        var d = at.Distance;
        var label = string.Format(CultureInfo.InvariantCulture, "Примыкание {0} ({1})", StationFormat.Format(dw.Station), dw.Side == Side.Left ? "слева" : "справа");
        if (d < 0 || d > axis.Length || !(dw.Width > 0))
        {
            warnings.Add($"{label}: вне оси или нулевая ширина, пропущено.");
            return;
        }

        var group = cs.OutermostCarriagewayAt(dw.Side, d);
        if (group.Count == 0)
        {
            warnings.Add($"{label}: на этой стороне нет проезжей части, пропущено.");
            return;
        }

        var groupId = group[0].Group;
        var lastOrder = group.Max(s => s.Order);
        var edge = lines.FirstOrDefault(l => l.Role == RoadGenerator.Roles.Edge && l.Run.PieceAt(d) is { } p
                                             && p.Side == dw.Side && p.Inner?.Group == groupId && p.Outer?.Group != groupId);
        if (edge is null)
        {
            warnings.Add($"{label}: не найдена кромка проезжей части, пропущено.");
            return;
        }

        var sign = dw.Side == Side.Left ? 1.0 : -1.0;
        var t = axis.TangentAt(d);
        var normal = t.PerpLeft * sign;
        var edgeOffset = edge.Run.PieceAt(d)!.Offset.At(d);
        var k0 = axis.PointAt(d) + (t.PerpLeft * edgeOffset);

        var angle = Math.Max(15, Math.Min(165, dw.Angle)) * Math.PI / 180;
        var dir = (t * Math.Cos(angle)) + (normal * Math.Sin(angle));
        var across = dir.PerpLeft;

        // Пересекаемый тротуар (первый снаружи от проезжей части).
        var sidewalk = dw.ThroughSidewalk
            ? cs.On(dw.Side).FirstOrDefault(s => s.Order > lastOrder && s.Type == ElementType.Sidewalk && s.Width.At(d) > Tolerance.Eps)
            : null;
        var outer = lines.FirstOrDefault(l => l.Role == RoadGenerator.Roles.Edge && l.Run.PieceAt(d) is { } p && p.Side == dw.Side && p.Outer is null);
        var sidewalkInner = sidewalk is null ? null : lines.FirstOrDefault(l => l.Run.PieceAt(d) is { } p && p.Side == dw.Side && p.Outer == sidewalk && p.Inner != sidewalk);
        var sidewalkOuter = sidewalk is null ? null : lines.FirstOrDefault(l => l.Run.PieceAt(d) is { } p && p.Side == dw.Side && p.Inner == sidewalk && p.Outer != sidewalk);

        var edgeCuts = new List<double>();
        var curbs = new List<Path2>();
        foreach (var e in new[] { 1.0, -1.0 })
        {
            var basePoint = k0 + (across * (e * dw.Width / 2));
            var guide = new LineSeg(basePoint - (dir * Reach), basePoint + (dir * Reach));
            var hits = edge.Path.IntersectionParameters(guide);
            if (hits.Count == 0)
            {
                warnings.Add($"{label}: кромка проезда не пересекает кромку проезжей части, пропущено.");
                return;
            }

            var cornerParam = hits.OrderBy(h => edge.Path.PointAt(h).DistanceTo(basePoint)).First();
            var corner = edge.Path.PointAt(cornerParam);

            var parts = new List<Segment>();
            var start = corner;
            var cut = cornerParam;
            if (dw.Radius > Tolerance.Eps && Fillet(edge.Path, cornerParam, guide, basePoint, across * e, sign, dw.Radius) is { } fillet)
            {
                parts.Add(fillet);
                start = fillet.End;
                cut = edge.Path.ClosestParameter(fillet.Start);
            }
            else if (dw.Radius > Tolerance.Eps)
            {
                warnings.Add($"{label}: радиус {dw.Radius:0.##} м не вписывается, кромка без закругления.");
            }

            edgeCuts.Add(cut);

            // Кромка проезда целиком: закругление + прямая до внешней границы улицы и дальше на Extension.
            // Внешняя граница ищется по прямой кромке проезда (касание закругления может оказаться уже за ней).
            var outerHit = outer is null || outer == edge ? (Vec2?)null : Hit(outer.Path, basePoint, dir);
            var end = (outerHit ?? start) + (dir * Math.Max(0, dw.Extension));
            if ((end - start).Dot(dir) > Tolerance.Eps)
            {
                AddLine(parts, start, end);
            }

            if (parts.Count == 0)
            {
                continue;
            }

            var curb = new Path2(parts);
            curbs.Add(curb);

            // Сквозной тротуар: кромка прерывается на его границах.
            var pieces = (IReadOnlyList<Path2>)new[] { curb };
            if (sidewalkInner is not null && sidewalkOuter is not null
                && FirstHit(curb, sidewalkInner.Path) is { } swIn && FirstHit(curb, sidewalkOuter.Path, swIn) is { } swOut)
            {
                pieces = curb.Without(new[] { (swIn, swOut) });
            }

            output.AddRange(pieces.Select(piece => new OutputCurve(piece, OutputLayer.Driveway, RoadGenerator.Roles.Driveway)));
        }

        var mouth = (From: edgeCuts.Min(), To: edgeCuts.Max());
        edge.Cuts.Add(mouth);

        // Бортовой камень в створе примыкания: та же кромка проезжей части, отдельным элементом на своём слое.
        if (dw.Curb && mouth.To - mouth.From > Tolerance.Eps)
        {
            output.Add(new OutputCurve(edge.Path.Sub(mouth.From, mouth.To), OutputLayer.DrivewayCurb, RoadGenerator.Roles.DrivewayCurb));
        }
        if (curbs.Count < 2)
        {
            return;
        }

        // Вырезы в линиях снаружи от проезжей части между кромками проезда (кроме сквозного тротуара).
        foreach (var line in lines)
        {
            if (line == edge || line.Run.PieceAt(d) is not { } p || p.Side != dw.Side || p.Inner is null || p.Inner.Order <= lastOrder)
            {
                continue;
            }

            if (sidewalk is not null && (p.Inner == sidewalk || p.Outer == sidewalk))
            {
                continue;
            }

            var reference = line.Path.ClosestParameter(k0);
            var cuts = curbs.Select(c => Hits(line.Path, c).OrderBy(h => Math.Abs(h - reference)).Cast<double?>().FirstOrDefault()).ToList();
            if (cuts[0] is { } c0 && cuts[1] is { } c1)
            {
                line.Cuts.Add((Math.Min(c0, c1), Math.Max(c0, c1)));
            }
        }
    }

    /// <summary>Параметры на <paramref name="path"/> всех пересечений с путём <paramref name="other"/>.</summary>
    private static IEnumerable<double> Hits(Path2 path, Path2 other) =>
        other.Segments.SelectMany(path.IntersectionParameters).Distinct().OrderBy(h => h);

    /// <summary>Первое пересечение <paramref name="path"/> с <paramref name="other"/> после параметра <paramref name="after"/>.</summary>
    private static double? FirstHit(Path2 path, Path2 other, double after = -1) =>
        Hits(path, other).Where(h => h > after + Tolerance.Eps).Cast<double?>().FirstOrDefault();

    /// <summary>
    /// Закругление радиусом <paramref name="radius"/> между кромкой проезжей части (путь <paramref name="edge"/>)
    /// и прямой кромкой проезда (<paramref name="guide"/>); центр — снаружи проезжей части и снаружи проезда.
    /// Дуга идёт от кромки проезжей части к кромке проезда.
    /// </summary>
    private static ArcSeg? Fillet(Path2 edge, double cornerParam, LineSeg guide, Vec2 basePoint, Vec2 away, double sign, double radius)
    {
        var corner = edge.PointAt(cornerParam);
        var (index, _) = edge.Locate(cornerParam);
        var shifted = basePoint + (away * radius);
        ArcSeg? best = null;
        var bestDist = double.PositiveInfinity;
        for (var i = Math.Max(0, index - 2); i <= Math.Min(edge.Segments.Count - 1, index + 2); i++)
        {
            var seg = edge.Segments[i];
            var offset = seg.Offset(sign * radius);
            if (offset is null)
            {
                continue;
            }

            IReadOnlyList<Vec2> centers = offset switch
            {
                LineSeg l => Intersections.LineLine(l.Start, l.Direction, shifted, guide.Direction) is { } x ? new[] { x } : Array.Empty<Vec2>(),
                ArcSeg a => Intersections.LineCircle(shifted, guide.Direction, a.Center, a.Radius),
                _ => Array.Empty<Vec2>(),
            };

            foreach (var c in centers)
            {
                // Касание кромки проезжей части — в пределах элемента.
                var foot = seg.PointAt(seg.ClosestParameter(c));
                if (!Tolerance.AreEqual(foot.DistanceTo(c), radius) || c.DistanceTo(corner) > (radius * 4) + guide.Length)
                {
                    continue;
                }

                var tangent = basePoint + (guide.Direction * (c - basePoint).Dot(guide.Direction));
                var a1 = (foot - c).Angle;
                var sweep = Angles.NormalizeSigned((tangent - c).Angle - a1);
                if (Math.Abs(sweep) < 1e-9)
                {
                    continue;
                }

                var dist = c.DistanceTo(corner);
                if (dist < bestDist)
                {
                    best = new ArcSeg(c, radius, a1, sweep);
                    bestDist = dist;
                }
            }
        }

        return best;
    }

    /// <summary>Первая точка пересечения луча (<paramref name="from"/>, <paramref name="dir"/>) с путём.</summary>
    private static Vec2? Hit(Path2 path, Vec2 from, Vec2 dir)
    {
        var ray = new LineSeg(from - (dir * 1e-4), from + (dir * Reach));
        Vec2? best = null;
        var bestT = double.PositiveInfinity;
        foreach (var s in path.IntersectionParameters(ray))
        {
            var p = path.PointAt(s);
            var tt = (p - from).Dot(dir);
            if (tt > -1e-4 && tt < bestT)
            {
                best = p;
                bestT = tt;
            }
        }

        return best;
    }

    private static void AddLine(List<Segment> parts, Vec2 a, Vec2 b)
    {
        if (a.DistanceTo(b) > Tolerance.Eps)
        {
            parts.Add(new LineSeg(a, b));
        }
    }
}
