using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

/// <summary>
/// Поперечные элементы (въезд с территории, SPEC v2 §3.6, §4, §5): ось от крайней кромки проезжей части под углом,
/// кромки въезда с закруглениями или срезами, вырезы в газоне, пунктир тротуара и велодорожки через въезд.
/// Линия бортового камня вдоль кромки не прерывается.
/// </summary>
public static class Crossings
{
    /// <summary>Пределы угла оси въезда к направлению основной оси, градусы (почти вдоль кромки въезд не строится).</summary>
    public const double MinAngle = 15;

    public const double MaxAngle = 165;

    /// <summary>Знаковое смещение крайней кромки проезжей части стороны от основной оси в точке <paramref name="s"/>.</summary>
    public static double? EdgeOffset(CrossSection cs, Side side, double s)
    {
        double? best = null;
        foreach (var slot in cs.On(side).Where(x => x.Type == ElementType.Carriageway && x.Width.At(s) > Tolerance.Eps))
        {
            var o = slot.OuterOffset.At(s);
            if (best is null || Math.Abs(o) > Math.Abs(best.Value))
            {
                best = o;
            }
        }

        return best;
    }

    /// <summary>Точка примыкания на кромке, направление оси, касательная основной оси и нормаль наружу.</summary>
    internal readonly record struct Frame(Vec2 Origin, Vec2 Dir, Vec2 Along, Vec2 Out, double S);

    internal static Frame? FrameOf(Path2 main, CrossSection cs, Side side, double s, double angle)
    {
        if (s < -Tolerance.Eps || s > main.Length + Tolerance.Eps)
        {
            return null;
        }

        s = Math.Min(Math.Max(s, 0), main.Length);
        if (EdgeOffset(cs, side, s) is not { } edge)
        {
            return null;
        }

        var t = main.TangentAt(s);
        var n = t.PerpLeft;
        var outward = side == Side.Left ? n : -n;
        var a = Math.Min(Math.Max(angle, MinAngle), MaxAngle) * Math.PI / 180;
        return new Frame(main.PointAt(s) + (n * edge), (t * Math.Cos(a)) + (outward * Math.Sin(a)), t, outward, s);
    }

    private static Frame? FrameOf(Path2 main, CrossSection cs, StreetElement e) =>
        e.Cross is { } c ? FrameOf(main, cs, e.Side, c.S, c.Angle) : null;

    /// <summary>Ось въезда на плане: от кромки на длину; <c>null</c> — вне основной оси или нет проезжей части.</summary>
    public static Path2? Axis(Path2 main, Street street, StreetElement e)
    {
        if (e.IsCrossLine)
        {
            return CrossSidewalks.Axis(main, e);
        }

        if (e.Cross is not { } c || c.Length <= Tolerance.Eps || FrameOf(main, CrossSection.Build(street, main.Length), e) is not { } f)
        {
            return null;
        }

        return new Path2(new Segment[] { new LineSeg(f.Origin, f.Origin + (f.Dir * c.Length)) });
    }

    /// <summary>
    /// Въезд по оси, отредактированной на чертеже: начало проецируется на основную ось (место), направление на конец —
    /// угол, расстояние — длина. Начало всегда возвращается на кромку. Ось внутрь улицы — <see cref="GeometryException"/>.
    /// </summary>
    public static StreetElement FromAxis(Path2 main, Street street, StreetElement e, Path2 drawn)
    {
        var c = e.Cross ?? throw new GeometryException($"Элемент {e.Id} — не поперечный.");
        if (e.IsCrossLine)
        {
            return CrossSidewalks.FromAxis(main, e, drawn);
        }

        var (s, _, _) = OffsetProfile.Project(main, drawn.Start, c.S);
        if (FrameOf(main, CrossSection.Build(street, main.Length), e.Side, s, 90) is not { } f)
        {
            throw new GeometryException("в этом месте нет проезжей части");
        }

        var v = drawn.End - f.Origin;
        var across = v.Dot(f.Out);
        if (v.Length <= Tolerance.Eps || across <= Tolerance.Eps)
        {
            throw new GeometryException("конец оси въезда должен быть снаружи от кромки проезжей части");
        }

        var angle = Math.Atan2(across, v.Dot(f.Along)) * 180 / Math.PI;
        if (angle < MinAngle - Tolerance.Eps || angle > MaxAngle + Tolerance.Eps)
        {
            throw new GeometryException($"угол въезда к кромке меньше {MinAngle:0}°");
        }

        return e with { Cross = c with { S = f.S, Angle = angle, Length = v.Length } };
    }

    /// <summary>
    /// Ось въезда по двум точкам в любом порядке (пользователь, 2026-12-06): ближняя к улице — со стороны дороги, дальняя —
    /// конец. Прямая через точки продлевается до крайней кромки проезжей части стороны дальней точки — там начало
    /// (место и угол); длина — до дальней точки. Возвращает путь «кромка → конец» для <see cref="FromAxis"/>.
    /// </summary>
    public static Path2 AxisFromPoints(Path2 main, Street street, Vec2 p0, Vec2 p1)
    {
        if (p0.DistanceTo(p1) <= Tolerance.Eps)
        {
            throw new GeometryException("точки оси въезда совпадают");
        }

        var cs = CrossSection.Build(street, main.Length);
        var (o0, o1) = (OffsetProfile.Project(main, p0).Offset, OffsetProfile.Project(main, p1).Offset);
        var (inner, outer) = Math.Abs(o0) <= Math.Abs(o1) ? (p0, p1) : (p1, p0);
        var side = (Math.Abs(o0) <= Math.Abs(o1) ? o1 : o0) > 0 ? Side.Left : Side.Right;
        var dir = (outer - inner) / outer.DistanceTo(inner);

        // Снаружи от кромки (> 0) или внутри (< 0); нет проезжей части — null.
        double? Beyond(double u)
        {
            var p = outer - (dir * u);
            var (s, offset, _) = OffsetProfile.Project(main, p);
            return EdgeOffset(cs, side, s) is { } edge ? (offset * (side == Side.Left ? 1 : -1)) - Math.Abs(edge) : null;
        }

        // От дальней точки к дороге: первая смена знака — кромка.
        const double Step = 0.25;
        var limit = outer.DistanceTo(inner) + 100;
        if (Beyond(0) is not { } start || start <= Tolerance.Eps)
        {
            throw new GeometryException("дальняя точка оси въезда должна быть снаружи от кромки проезжей части");
        }

        for (var u = Step; u <= limit; u += Step)
        {
            if (Beyond(u) is not { } b || b > 0)
            {
                continue;
            }

            double lo = u - Step, hi = u;
            for (var i = 0; i < 60 && hi - lo > 1e-9; i++)
            {
                var mid = (lo + hi) / 2;
                if (Beyond(mid) is { } m && m > 0)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            var edgePoint = outer - (dir * ((lo + hi) / 2));
            return new Path2(new Segment[] { new LineSeg(edgePoint, outer) });
        }

        throw new GeometryException("ось въезда не доходит до кромки проезжей части — направьте её к дороге");
    }

    /// <summary>Длина въезда до границы <paramref name="boundary"/> по его оси; граница не пересечена — <c>null</c>.</summary>
    public static double? LengthTo(Path2 main, Street street, StreetElement e, Path2 boundary)
    {
        if (FrameOf(main, CrossSection.Build(street, main.Length), e) is not { } f)
        {
            return null;
        }

        return Ray(boundary, f.Origin, f.Dir, Reach(boundary, f.Origin)) is { } hit ? hit.DistanceTo(f.Origin) : null;
    }

    /// <summary>Въезд, дотянутый до границы; не пересекает — без изменений, сообщение в <paramref name="warnings"/>.</summary>
    public static StreetElement FitToBoundary(Path2 main, Street street, StreetElement e, Path2 boundary, ICollection<Issue> warnings)
    {
        if (e.Cross is not { } c)
        {
            return e;
        }

        if (LengthTo(main, street, e, boundary) is { } length && length > Tolerance.Eps)
        {
            return e with { Cross = c with { Length = length } };
        }

        warnings.Add($"Въезд {e.Id}: ось не пересекает границу — длина прежняя.");
        return e;
    }

    // ---------------- план ----------------

    /// <summary>
    /// Въезды улицы на плане: кромки (<see cref="OutputLayer.Driveway"/>), вырезы в линиях за кромкой проезжей части,
    /// пунктир границ тротуара и велодорожки через въезд (<see cref="OutputLayer.Crossing"/>), покрытие въезда —
    /// в <paramref name="strips"/>. Границы участков — handle → путь (<paramref name="boundaries"/>); кромки въезда
    /// обрываются на границе. Торец въезда на территории (кромки там висят) — невидимый, в <paramref name="closures"/>.
    /// </summary>
    internal static void Apply(
        Path2 main,
        Street street,
        CrossSection cs,
        List<RoadGenerator.Line> lines,
        List<OutputCurve> output,
        List<Issue> warnings,
        IReadOnlyDictionary<string, Path2>? boundaries,
        List<Strip>? strips = null,
        List<Path2>? closures = null)
    {
        foreach (var e in street.Elements.Where(x => x.Attach == AttachKind.Driveway))
        {
            var c = e.Cross!;
            var label = $"Въезд {e.Id}";
            if (FrameOf(main, cs, e) is not { } f)
            {
                warnings.Add($"{label}: вне основной оси или на этой стороне нет проезжей части — не построен.");
                continue;
            }

            var edge = EdgeLine(lines, e.Side, f.S);
            if (edge is null)
            {
                warnings.Add(Issue.Near($"{label}: не найдена кромка проезжей части — не построен.", f.Origin));
                continue;
            }

            Path2? boundary = null;
            if (c.Boundary is { } handle && !(boundaries?.TryGetValue(handle, out boundary) ?? false))
            {
                warnings.Add(Issue.Near($"{label}: граница не найдена — въезд по длине.", f.Origin));
            }

            var width = e.Element.TotalWidth;
            var across = f.Dir.PerpLeft;
            var reach = c.Length + width + 50 + (boundary is null ? 0 : Reach(boundary, f.Origin));
            var sign = e.Side == Side.Left ? 1.0 : -1.0;
            var sides = new List<Path2>();
            var ends = new List<Vec2>();
            foreach (var k in new[] { 1.0, -1.0 })
            {
                var basePoint = f.Origin + (across * (k * width / 2));
                var guide = new LineSeg(basePoint - (f.Dir * reach), basePoint + (f.Dir * reach));
                var hits = edge.Path.IntersectionParameters(guide);
                if (hits.Count == 0)
                {
                    break;
                }

                var cornerParam = hits.OrderBy(h => edge.Path.PointAt(h).DistanceTo(basePoint)).First();
                var corner = edge.Path.PointAt(cornerParam);
                var end = boundary is not null && Ray(boundary, corner, f.Dir, reach) is { } b ? b : basePoint + (f.Dir * c.Length);
                if ((end - corner).Dot(f.Dir) <= Tolerance.Eps)
                {
                    break;
                }

                var parts = new List<Segment>();
                var start = corner;
                var away = across * k;
                if (c.Corners == CornerKind.Radius && c.Radius > Tolerance.Eps)
                {
                    if (Fillet(edge.Path, cornerParam, guide, basePoint, away, sign, c.Radius) is { } arc && (end - arc.End).Dot(f.Dir) > -Tolerance.Eps)
                    {
                        parts.Add(arc);
                        start = arc.End;
                    }
                    else
                    {
                        warnings.Add(Issue.Near(FormattableString.Invariant($"{label}: радиус {c.Radius:0.##} м не вписывается — кромка без закругления."), corner));
                    }
                }
                else if (c.Corners == CornerKind.Cut && c.Cut > Tolerance.Eps)
                {
                    var forward = edge.Path.TangentAt(cornerParam).Dot(away) >= 0 ? 1.0 : -1.0;
                    var a = Math.Min(Math.Max(cornerParam + (forward * c.Cut), 0), edge.Path.Length);
                    var tip = corner + (f.Dir * Math.Min(c.Cut, (end - corner).Dot(f.Dir)));
                    Add(parts, edge.Path.PointAt(a), tip);
                    start = tip;
                }

                Add(parts, start, end);
                if (parts.Count == 0)
                {
                    break;
                }

                sides.Add(new Path2(parts));
                ends.Add(end);
            }

            if (sides.Count < 2)
            {
                warnings.Add(Issue.Near($"{label}: кромки въезда не пересекают кромку проезжей части или въезд слишком короткий — не построен.", f.Origin));
                continue;
            }

            // Въезд режет газон, велодорожку и тротуар: его кромки идут сплошными до конца, линии улицы за кромкой
            // проезжей части прерываются (осевая велодорожки — тоже).
            var crossed = lines.Where(l => l != edge && (l.Role == RoadGenerator.Roles.Edge || l.Role == RoadGenerator.Roles.BikeCenter)
                                           && l.Run.PieceAt(f.S) is { } p && p.Side == e.Side).ToList();
            foreach (var side in sides)
            {
                output.Add(new OutputCurve(side, OutputLayer.Driveway, RoadGenerator.Roles.Driveway));
            }

            if (Surface(edge.Path, sides[0], sides[1]) is { } surface)
            {
                strips?.Add(new Strip(ElementType.Carriageway, e.Side, -1, 0, 0, edge.Path, surface, surface));
            }

            // Вырезы: газон и осевая велодорожки — просто разрыв; границы тротуара и велодорожки — пунктир через въезд.
            foreach (var line in crossed)
            {
                var reference = line.Path.ClosestParameter(f.Origin);
                var cuts = sides.Select(sd => Hits(line.Path, sd).OrderBy(h => Math.Abs(h - reference)).Cast<double?>().FirstOrDefault()).ToList();
                if (cuts[0] is not { } c0 || cuts[1] is not { } c1 || Math.Abs(c1 - c0) <= Tolerance.Eps)
                {
                    continue;
                }

                var cut = (Math.Min(c0, c1), Math.Max(c0, c1));
                line.Cuts.Add(cut);
                var piece = line.Run.PieceAt(f.S)!;
                if (line.Role == RoadGenerator.Roles.Edge && (IsPassable(piece.Lower) || IsPassable(piece.Upper)))
                {
                    output.Add(new OutputCurve(line.Path.Sub(cut.Item1, cut.Item2), OutputLayer.Crossing, RoadGenerator.Roles.Crossing));
                }
            }

            // Конец въезда внутри улицы (не дошёл до территории) — прямой торец; на территории — невидимый.
            var cap = new Path2(new Segment[] { new LineSeg(ends[0], ends[1]) });
            if (SlotAt(main, cs, e.Side, f.S, ends[0]) is not null || SlotAt(main, cs, e.Side, f.S, ends[1]) is not null)
            {
                output.Add(new OutputCurve(cap, OutputLayer.Driveway, RoadGenerator.Roles.Cap));
            }
            else if (ends[0].DistanceTo(ends[1]) > Tolerance.Eps)
            {
                closures?.Add(cap);
            }
        }
    }

    /// <summary>Тротуар и велодорожка продолжаются через въезд (пунктир), кромки въезда в них прерываются.</summary>
    internal static bool IsPassable(Slot? slot) => slot is { Type: ElementType.Sidewalk or ElementType.Bike };

    /// <summary>Крайняя кромка проезжей части стороны в точке <paramref name="s"/>.</summary>
    internal static RoadGenerator.Line? EdgeLine(List<RoadGenerator.Line> lines, Side side, double s) =>
        lines.Where(l => l.Role == RoadGenerator.Roles.Edge && l.Layer == OutputLayer.Carriageway
                         && l.Run.PieceAt(s) is { } p && p.Side == side
                         && p.Inner?.Type == ElementType.Carriageway && p.Outer?.Type != ElementType.Carriageway)
            .OrderByDescending(l => Math.Abs(l.Run.PieceAt(s)!.Offset.At(s)))
            .FirstOrDefault();

    /// <summary>
    /// Покрытие въезда (контур для заливки): кромка, торец, вторая кромка обратно, кромка проезжей части между ними.
    /// </summary>
    internal static Path2? Surface(Path2 curb, Path2 a, Path2 b)
    {
        try
        {
            var (ta, tb) = (curb.ClosestParameter(a.Start), curb.ClosestParameter(b.Start));
            var back = curb.Sub(Math.Min(ta, tb), Math.Max(ta, tb));
            if (ta < tb)
            {
                back = back.Reversed();
            }

            var segments = new List<Segment>(a.Segments);
            Add(segments, a.End, b.End);
            segments.AddRange(b.Reversed().Segments);
            segments.AddRange(back.Segments);
            return new Path2(segments);
        }
        catch (GeometryException)
        {
            return null;
        }
    }

    /// <summary>Слот стороны, в который попадает точка; снаружи улицы — <c>null</c>.</summary>
    private static Slot? SlotAt(Path2 main, CrossSection cs, Side side, double hint, Vec2 p)
    {
        var (s, offset, _) = OffsetProfile.Project(main, p, hint);
        var sign = side == Side.Left ? 1.0 : -1.0;
        var o = offset * sign;
        return cs.On(side).Where(x => x.Width.At(s) > Tolerance.Eps)
            .FirstOrDefault(x => o >= (x.InnerOffset.At(s) * sign) - Tolerance.Eps && o <= (x.OuterOffset.At(s) * sign) + Tolerance.Eps);
    }

    /// <summary>Параметры на <paramref name="path"/> всех пересечений с путём <paramref name="other"/>.</summary>
    internal static IEnumerable<double> Hits(Path2 path, Path2 other) =>
        other.Segments.SelectMany(path.IntersectionParameters).Distinct().OrderBy(h => h);

    /// <summary>Длина луча, заведомо достающего до любой точки границы.</summary>
    private static double Reach(Path2 boundary, Vec2 from)
    {
        var b = boundary.Bounds;
        var center = new Vec2((b.MinX + b.MaxX) / 2, (b.MinY + b.MaxY) / 2);
        return from.DistanceTo(center) + b.Width + b.Height + 1;
    }

    /// <summary>Первая точка пересечения луча с путём.</summary>
    private static Vec2? Ray(Path2 path, Vec2 from, Vec2 dir, double reach)
    {
        var ray = new LineSeg(from - (dir * 1e-4), from + (dir * reach));
        Vec2? best = null;
        var bestT = double.PositiveInfinity;
        foreach (var s in path.IntersectionParameters(ray))
        {
            var p = path.PointAt(s);
            var t = (p - from).Dot(dir);
            if (t > -1e-4 && t < bestT)
            {
                best = p;
                bestT = t;
            }
        }

        return best;
    }

    /// <summary>
    /// Закругление радиусом <paramref name="radius"/> между кромкой проезжей части и прямой кромкой въезда
    /// (<paramref name="guide"/>); центр — снаружи проезжей части и снаружи въезда. Дуга — от кромки к въезду.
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
            if (seg.Offset(sign * radius) is not { } offset)
            {
                continue;
            }

            IReadOnlyList<Vec2> centers = offset switch
            {
                LineSeg l => Intersections.LineLine(l.Start, l.Direction, shifted, guide.Direction) is { } x ? new[] { x } : Array.Empty<Vec2>(),
                ArcSeg a => Intersections.LineCircle(shifted, guide.Direction, a.Center, a.Radius),
                _ => Array.Empty<Vec2>(),
            };

            foreach (var center in centers)
            {
                // Касание кромки — в пределах её сегмента.
                var foot = seg.PointAt(seg.ClosestParameter(center));
                if (!Tolerance.AreEqual(foot.DistanceTo(center), radius) || center.DistanceTo(corner) > (radius * 4) + guide.Length)
                {
                    continue;
                }

                var tangent = basePoint + (guide.Direction * (center - basePoint).Dot(guide.Direction));
                var a1 = (foot - center).Angle;
                var sweep = Angles.NormalizeSigned((tangent - center).Angle - a1);
                if (Math.Abs(sweep) < 1e-9)
                {
                    continue;
                }

                var dist = center.DistanceTo(corner);
                if (dist < bestDist)
                {
                    best = new ArcSeg(center, radius, a1, sweep);
                    bestDist = dist;
                }
            }
        }

        return best;
    }

    private static void Add(List<Segment> parts, Vec2 a, Vec2 b)
    {
        if (a.DistanceTo(b) > Tolerance.Eps)
        {
            parts.Add(new LineSeg(a, b));
        }
    }
}
