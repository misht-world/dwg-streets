using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

/// <summary>Примыкание проезда: начало или конец (<see cref="AtEnd"/>) оси проезда лежит внутри улицы.</summary>
public sealed record Adjoining(string PassageId, bool AtEnd, string HostId);

/// <summary>
/// Устье примыкания проезда к улице (пользователь, 2026-12-07; SPEC §4 «Въезд»): кромки проезжей части проезда
/// подходят к кромке улицы закруглениями; бортовой камень улицы не прерывается; газон, велодорожка и тротуар улицы в
/// створе режутся, границы тротуара и велодорожки — пунктир. Улица рисует закругления и кромки проезда внутри себя,
/// проезд — всё снаружи улицы.
/// </summary>
public sealed class AdjoiningGeometry
{
    private readonly Path2 _hostAxis;
    private readonly CrossSection _hostCs;
    private readonly List<Vec2>? _surface;
    private readonly IReadOnlyList<(Path2 Edge, double Tangent)> _edges;
    private readonly BBox _box;

    internal AdjoiningGeometry(
        Adjoining adjoining, Side side, double s, Vec2 origin, Path2 hostAxis, CrossSection hostCs,
        IReadOnlyList<Path2> sides, IReadOnlyList<Path2> outers, IReadOnlyList<Path2> visible, Path2? surface,
        IReadOnlyList<Path2> hostClosures, IReadOnlyList<Path2> passageClosures, IReadOnlyList<(Path2 Edge, double Tangent)> edges)
    {
        Adjoining = adjoining;
        Side = side;
        S = s;
        Origin = origin;
        _hostAxis = hostAxis;
        _hostCs = hostCs;
        Sides = sides;
        Outers = outers;
        Visible = visible;
        Surface = surface;
        HostClosures = hostClosures;
        PassageClosures = passageClosures;
        _edges = edges;
        _surface = surface is null ? null : Faces.Polygon(surface);
        var reach = new[] { Side.Left, Side.Right }.Max(x => Adjoinings.Outer(hostCs, x, s)) * 2;
        _box = visible.Concat(passageClosures).Aggregate(BBox.Empty.Include(origin), (b, p) => b.Union(p.Bounds)).Expand(reach + 10);
    }

    public Adjoining Adjoining { get; }

    /// <summary>Сторона улицы, к которой примыкает проезд.</summary>
    public Side Side { get; }

    /// <summary>Место на оси улицы: ось проезда пересекает кромку проезжей части.</summary>
    public double S { get; }

    /// <summary>Ось проезда на кромке проезжей части улицы.</summary>
    public Vec2 Origin { get; }

    /// <summary>Кромки устья от кромки улицы наружу: закругление и кромка проезжей части проезда (до конца).</summary>
    public IReadOnlyList<Path2> Sides { get; }

    /// <summary>Крайние линии проезда, продлённые к улице: по ним прерывается наружная линия улицы.</summary>
    public IReadOnlyList<Path2> Outers { get; }

    /// <summary>Линии устья, которые рисует улица: закругления и кромки проезда внутри улицы.</summary>
    public IReadOnlyList<Path2> Visible { get; }

    /// <summary>Покрытие устья (проезжая часть): кромка улицы, кромки устья, створ у наружной линии улицы.</summary>
    public Path2? Surface { get; }

    /// <summary>Невидимые замыкания заливок улицы.</summary>
    public IReadOnlyList<Path2> HostClosures { get; }

    /// <summary>Невидимые замыкания заливок проезда: наружная линия улицы в створе, закругления и кромки внутри улицы.</summary>
    public IReadOnlyList<Path2> PassageClosures { get; }

    /// <summary>Точка на улице или в устье — заливки и линии проезда там не нужны.</summary>
    public bool Covers(Vec2 p) =>
        p.X >= _box.MinX && p.X <= _box.MaxX && p.Y >= _box.MinY && p.Y <= _box.MaxY
        && (Adjoinings.InCorridor(_hostAxis, _hostCs, p) || (_surface is not null && Faces.Contains(_surface, p)));

    /// <summary>Линии проезда без того, что внутри улицы, и без кромок проезжей части ближе закруглений.</summary>
    public IReadOnlyList<OutputCurve> TrimPassage(IReadOnlyList<OutputCurve> curves)
    {
        var result = new List<OutputCurve>(curves.Count);
        foreach (var curve in curves)
        {
            var b = curve.Path.Bounds;
            if (b.MaxX < _box.MinX || b.MinX > _box.MaxX || b.MaxY < _box.MinY || b.MinY > _box.MaxY)
            {
                result.Add(curve);
                continue;
            }

            var removed = RoadTrim.Removed(curve.Path, p => Covers(p) || BeforeTangent(p));
            if (removed.Count == 0)
            {
                result.Add(curve);
                continue;
            }

            result.AddRange(curve.Path.Without(removed).Where(piece => piece.Length > 1e-3).Select(piece => curve with { Path = piece }));
        }

        return result;
    }

    /// <summary>Точка на кромке проезжей части проезда между закруглением и улицей.</summary>
    private bool BeforeTangent(Vec2 p) => _edges.Any(e =>
    {
        var t = e.Edge.ClosestParameter(p);
        return t > e.Tangent + 1e-6 && e.Edge.PointAt(t).DistanceTo(p) <= 1e-4;
    });
}

/// <summary>Поиск и геометрия примыканий проездов.</summary>
public static class Adjoinings
{
    /// <summary>На сколько, м, кромки проезда рассматриваются от улицы и продлеваются за конец оси.</summary>
    private const double Reach = 60;

    /// <summary>Шаг поиска выхода оси проезда из улицы, м.</summary>
    private const double Step = 0.25;

    /// <summary>
    /// Примыкания: конец оси проезда внутри другой улицы (между её наружными линиями). Из нескольких — ближайшая ось.
    /// Узел с этой улицей и проездом (<see cref="Junction"/>) — вместо примыкания.
    /// </summary>
    public static List<Adjoining> Find(IReadOnlyDictionary<string, JunctionRoad> roads, IEnumerable<Junction> junctions)
    {
        var js = junctions.ToList();
        var sections = new Dictionary<string, CrossSection>();
        CrossSection Cs(string id)
        {
            if (!sections.TryGetValue(id, out var cs))
            {
                cs = CrossSection.Build(roads[id].Street, roads[id].Axis.Length);
                sections[id] = cs;
            }

            return cs;
        }

        var result = new List<Adjoining>();
        foreach (var pair in roads.Where(r => r.Value.Street.IsPassage).OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            var (id, passage) = (pair.Key, pair.Value);
            foreach (var atEnd in new[] { false, true })
            {
                var end = atEnd ? passage.Axis.End : passage.Axis.Start;
                string? best = null;
                var bestOffset = double.PositiveInfinity;
                foreach (var hostPair in roads.OrderBy(r => r.Key, StringComparer.Ordinal))
                {
                    var (hid, host) = (hostPair.Key, hostPair.Value);
                    if (hid == id || js.Any(j => j.RoadIds.Contains(id) && j.RoadIds.Contains(hid)))
                    {
                        continue;
                    }

                    var b = host.Axis.Bounds.Expand(100);
                    if (end.X < b.MinX || end.X > b.MaxX || end.Y < b.MinY || end.Y > b.MaxY || !InCorridor(host.Axis, Cs(hid), end))
                    {
                        continue;
                    }

                    var offset = Math.Abs(OffsetProfile.Project(host.Axis, end).Offset);
                    if (offset < bestOffset)
                    {
                        (best, bestOffset) = (hid, offset);
                    }
                }

                if (best is not null)
                {
                    result.Add(new Adjoining(id, atEnd, best));
                }
            }
        }

        return result;
    }

    /// <summary>Все примыкания с геометрией; не построенные — сообщение в <paramref name="warnings"/>.</summary>
    public static List<AdjoiningGeometry> Generate(IReadOnlyDictionary<string, JunctionRoad> roads, IEnumerable<Junction> junctions, ICollection<Issue> warnings) =>
        Find(roads, junctions).Select(a => Generate(a, roads, warnings)).OfType<AdjoiningGeometry>().ToList();

    /// <summary>Наибольшее смещение наружной линии стороны в точке <paramref name="s"/> (по модулю).</summary>
    internal static double Outer(CrossSection cs, Side side, double s) =>
        cs.On(side).Where(x => x.Width.At(s) > Tolerance.Eps).Select(x => Math.Abs(x.OuterOffset.At(s))).DefaultIfEmpty(0).Max();

    /// <summary>Точка между наружными линиями улицы (не за концами оси).</summary>
    internal static bool InCorridor(Path2 axis, CrossSection cs, Vec2 p)
    {
        var (s, offset, perpendicular) = OffsetProfile.Project(axis, p);
        if (!perpendicular && (s <= Tolerance.Eps || s >= axis.Length - Tolerance.Eps))
        {
            return false;
        }

        return Math.Abs(offset) <= Outer(cs, offset >= 0 ? Side.Left : Side.Right, s) + 1e-6;
    }

    /// <summary>Геометрия примыкания; не строится — <c>null</c> и сообщение.</summary>
    public static AdjoiningGeometry? Generate(Adjoining a, IReadOnlyDictionary<string, JunctionRoad> roads, ICollection<Issue> warnings)
    {
        if (!roads.TryGetValue(a.PassageId, out var passage) || !roads.TryGetValue(a.HostId, out var host))
        {
            return null;
        }

        var label = $"Примыкание проезда «{passage.Street.Name}» к «{host.Street.Name}»";
        var issues = new List<Issue>();
        AdjoiningGeometry? result;
        try
        {
            result = Build(a, passage, host, label, issues);
        }
        catch (GeometryException ex)
        {
            issues.Add($"{label}: не построено ({ex.Message}).");
            result = null;
        }

        // Без своего места — у примыкающего конца оси проезда.
        var end = a.AtEnd ? passage.Axis.End : passage.Axis.Start;
        foreach (var w in issues)
        {
            warnings.Add(w.At is null && w.S is null ? w with { At = end } : w);
        }

        return result;
    }

    private static AdjoiningGeometry? Build(Adjoining a, JunctionRoad passage, JunctionRoad host, string label, ICollection<Issue> warnings)
    {
        var hcs = CrossSection.Build(host.Street, host.Axis.Length);
        var pcs = CrossSection.Build(passage.Street, passage.Axis.Length);

        // Ось проезда по ходу к улице; выход из улицы — первая точка снаружи, если идти от конца назад.
        var toward = a.AtEnd ? passage.Axis : passage.Axis.Reversed();
        double? exit = null;
        for (var u = toward.Length; u >= 0; u -= Step)
        {
            if (!InCorridor(host.Axis, hcs, toward.PointAt(u)))
            {
                exit = u;
                break;
            }
        }

        if (exit is not { } x)
        {
            warnings.Add($"{label}: ось проезда целиком внутри улицы — не построено.");
            return null;
        }

        var outside = toward.PointAt(x);
        var side = OffsetProfile.Project(host.Axis, outside).Offset >= 0 ? Side.Left : Side.Right;

        // Поперечник проезда у выхода; смещения — в направлении toward (у начала оси стороны меняются местами).
        var own = a.AtEnd ? x : passage.Axis.Length - x;
        var flip = a.AtEnd ? 1.0 : -1.0;
        if (Crossings.EdgeOffset(pcs, Side.Left, own) is not { } edgeLeft || Crossings.EdgeOffset(pcs, Side.Right, own) is not { } edgeRight)
        {
            warnings.Add($"{label}: у проезда нет проезжей части с обеих сторон оси — не построено.");
            return null;
        }

        var outerLeft = Math.Max(Outer(pcs, Side.Left, own), edgeLeft);
        var outerRight = Math.Max(Outer(pcs, Side.Right, own), -edgeRight);
        var from = Math.Max(0, x - Reach);
        var local = toward.Sub(from, toward.Length);
        var ext = new Path2(local.Segments.Concat(new Segment[] { new LineSeg(local.End, local.End + (local.TangentAt(local.Length) * Reach)) }));
        var edgeOffsets = new[] { edgeLeft * flip, edgeRight * flip };
        var edges = edgeOffsets.Select(ext.Offset).ToArray();
        var outers = new[] { outerLeft * flip, -outerRight * flip }.Select(ext.Offset).ToArray();

        // Кромка проезжей части улицы и её наружная линия — первые по ходу к улице.
        var hostGeometry = RoadGenerator.Generate(host.Axis, host.Street);
        var exitAt = x - from;
        var curb = FirstHit(hostGeometry.Curves.Where(c => c.Layer == OutputLayer.Carriageway && c.Role == RoadGenerator.Roles.Edge), ext, exitAt - 1);
        var outerLine = FirstHit(hostGeometry.Curves.Where(c => c.Role == RoadGenerator.Roles.Edge && c.Layer != OutputLayer.Carriageway), ext, exitAt - 1)
                        ?? curb;
        if (curb is not { } c0 || outerLine is not { } h0)
        {
            warnings.Add($"{label}: ось проезда не пересекает кромку проезжей части улицы — не построено.");
            return null;
        }

        var (curbPath, origin) = (c0.Path, c0.Point);
        var s0 = OffsetProfile.Project(host.Axis, origin).S;
        var radius = passage.Street.JoinRadius;
        var sides = new List<Path2>();
        var visible = new List<Path2>();
        var clips = new List<Path2>();
        var tangents = new List<(Path2 Edge, double Tangent)>();
        var chord = false;
        for (var k = 0; k < 2; k++)
        {
            var edge = edges[k];
            var corner = Crossings.Hits(edge, curbPath).Select(t => (T: t, P: edge.PointAt(t))).OrderBy(h => h.P.DistanceTo(origin)).Cast<(double T, Vec2 P)?>().FirstOrDefault();
            if (corner is not { } cr)
            {
                warnings.Add($"{label}: кромка проезда не пересекает кромку улицы — не построено.");
                return null;
            }

            var away = Math.Sign(edgeOffsets[k]);
            var fillet = Fillet(host.Axis, curbPath, curbPath.ClosestParameter(cr.P), edge, cr.T, away, radius);
            if (fillet is null)
            {
                warnings.Add(Issue.Near(FormattableString.Invariant($"{label}: радиус {radius:0.##} м не вписывается — без закругления."), cr.P));
            }

            var (arc, tEdge) = fillet is { } f ? (f.Arc, f.TEdge) : ((ArcSeg?)null, cr.T);
            var outward = edge.Sub(0, tEdge).Reversed();
            var start = new List<Segment>();
            if (arc is not null)
            {
                start.Add(arc);
            }

            sides.Add(new Path2(start.Concat(outward.Segments)));
            tangents.Add((edge, tEdge));

            // Кромка проезда внутри улицы — от закругления до наружной линии улицы; закругление снаружи — створ хордой.
            var hit = Crossings.Hits(edge, h0.Path).Where(t => t < tEdge - Tolerance.Eps).OrderByDescending(t => t).Cast<double?>().FirstOrDefault();
            var clip = new List<Segment>(start);
            if (hit is { } he && InCorridor(host.Axis, hcs, edge.PointAt(tEdge)))
            {
                clip.AddRange(edge.Sub(he, tEdge).Reversed().Segments);
            }
            else
            {
                chord = true;
            }

            if (clip.Count > 0)
            {
                clips.Add(new Path2(clip));
                visible.Add(clips[clips.Count - 1]);
            }
        }

        // Наружная линия улицы в створе: между крайними линиями проезда.
        var cuts = outers.Select(o => Crossings.Hits(h0.Path, o).OrderBy(t => h0.Path.PointAt(t).DistanceTo(h0.Point)).Cast<double?>().FirstOrDefault()).ToList();
        Path2? outerCut = cuts[0] is { } u0 && cuts[1] is { } u1 && Math.Abs(u1 - u0) > Tolerance.Eps
            ? h0.Path.Sub(Math.Min(u0, u1), Math.Max(u0, u1))
            : null;

        var surface = clips.Count == 2 ? Crossings.Surface(curbPath, clips[0], clips[1]) : null;
        var hostClosures = new List<Path2>();
        var passageClosures = new List<Path2>(clips);
        if (outerCut is not null)
        {
            hostClosures.Add(outerCut);
            passageClosures.Add(outerCut);
        }

        if (chord && clips.Count == 2 && clips[0].End.DistanceTo(clips[1].End) > Tolerance.Eps)
        {
            var line = new Path2(new Segment[] { new LineSeg(clips[0].End, clips[1].End) });
            hostClosures.Add(line);
            passageClosures.Add(line);
        }

        return new AdjoiningGeometry(a, side, s0, origin, host.Axis, hcs, sides, outers, visible, surface, hostClosures, passageClosures, tangents);
    }

    /// <summary>Первое по ходу <paramref name="path"/> (после <paramref name="after"/>) пересечение с линиями <paramref name="curves"/>.</summary>
    private static (Path2 Path, Vec2 Point)? FirstHit(IEnumerable<OutputCurve> curves, Path2 path, double after)
    {
        (Path2 Path, Vec2 Point)? best = null;
        var bestT = double.PositiveInfinity;
        foreach (var c in curves)
        {
            foreach (var h in Crossings.Hits(c.Path, path))
            {
                var p = c.Path.PointAt(h);
                var t = path.ClosestParameter(p);
                if (t >= after && t < bestT)
                {
                    (best, bestT) = ((c.Path, p), t);
                }
            }
        }

        return best;
    }

    private readonly record struct FilletResult(ArcSeg Arc, double TEdge);

    /// <summary>
    /// Закругление радиуса <paramref name="r"/> между кромкой улицы <paramref name="curb"/> и кромкой проезда
    /// <paramref name="edge"/>: центр — снаружи проезжей части улицы и снаружи проезжей части проезда
    /// (<paramref name="away"/> — сторона эквидистанты кромки проезда). Касание на кромке проезда — до улицы.
    /// </summary>
    private static FilletResult? Fillet(Path2 hostAxis, Path2 curb, double tc, Path2 edge, double te, int away, double r)
    {
        if (r <= Tolerance.Eps)
        {
            return null;
        }

        var span = (4 * r) + 30;
        var curbPart = curb.Sub(Math.Max(0, tc - span), Math.Min(curb.Length, tc + span));
        var mid = curbPart.PointAt(curbPart.Length / 2);
        var probe = mid + (curbPart.TangentAt(curbPart.Length / 2).PerpLeft * 0.1);
        var outward = Math.Abs(OffsetProfile.Project(hostAxis, probe).Offset) > Math.Abs(OffsetProfile.Project(hostAxis, mid).Offset) ? 1.0 : -1.0;
        Path2 offCurb, offEdge;
        try
        {
            offCurb = curbPart.Offset(outward * r);
            offEdge = edge.Offset(away * r);
        }
        catch (GeometryException)
        {
            return null;
        }

        var corner = edge.PointAt(te);
        FilletResult? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var seg in offEdge.Segments)
        {
            foreach (var t in offCurb.IntersectionParameters(seg))
            {
                var center = offCurb.PointAt(t);
                var onCurb = curbPart.PointAt(curbPart.ClosestParameter(center));
                var tEdge = edge.ClosestParameter(center);
                var onEdge = edge.PointAt(tEdge);
                if (tEdge >= te || Math.Abs(onCurb.DistanceTo(center) - r) > 1e-6 || Math.Abs(onEdge.DistanceTo(center) - r) > 1e-6)
                {
                    continue;
                }

                var distance = center.DistanceTo(corner);
                if (distance >= bestDistance)
                {
                    continue;
                }

                var toward = (((onCurb + onEdge) / 2) - center).Normalized();
                if (ArcSeg.Through(onCurb, center + (toward * r), onEdge) is { } arc)
                {
                    (best, bestDistance) = (new FilletResult(arc, tEdge), distance);
                }
            }
        }

        return best;
    }

    /// <summary>
    /// Устья проездов, примыкающих к улице: вырезы в линиях за кромкой проезжей части (наружная — по крайним линиям
    /// проезда), пунктир тротуара и велодорожки, закругления и кромки проезда внутри улицы, покрытие и замыкания.
    /// </summary>
    internal static void Cut(Path2 main, CrossSection cs, List<RoadGenerator.Line> lines, List<OutputCurve> output, List<Strip>? strips, List<Path2>? closures, IEnumerable<AdjoiningGeometry> mouths)
    {
        foreach (var m in mouths)
        {
            var edge = Crossings.EdgeLine(lines, m.Side, m.S);
            var crossed = lines.Where(l => l != edge && (l.Role == RoadGenerator.Roles.Edge || l.Role == RoadGenerator.Roles.BikeCenter)
                                           && l.Run.PieceAt(m.S) is { } p && p.Side == m.Side).ToList();
            foreach (var line in crossed)
            {
                var piece = line.Run.PieceAt(m.S)!;
                var outer = line.Role == RoadGenerator.Roles.Edge && piece.Outer is null;
                var reference = line.Path.ClosestParameter(m.Origin);
                var cuts = (outer ? m.Outers : m.Sides)
                    .Select(g => Crossings.Hits(line.Path, g).OrderBy(h => Math.Abs(h - reference)).Cast<double?>().FirstOrDefault())
                    .ToList();
                if (cuts[0] is not { } c0 || cuts[1] is not { } c1 || Math.Abs(c1 - c0) <= Tolerance.Eps)
                {
                    continue;
                }

                var cut = (Math.Min(c0, c1), Math.Max(c0, c1));
                line.Cuts.Add(cut);
                if (!outer && line.Role == RoadGenerator.Roles.Edge && (Crossings.IsPassable(piece.Lower) || Crossings.IsPassable(piece.Upper)))
                {
                    output.Add(new OutputCurve(line.Path.Sub(cut.Item1, cut.Item2), OutputLayer.Crossing, RoadGenerator.Roles.Crossing));
                }
            }

            output.AddRange(m.Visible.Select(v => new OutputCurve(v, OutputLayer.Carriageway, RoadGenerator.Roles.Corner)));
            if (m.Surface is { } surface)
            {
                strips?.Add(new Strip(ElementType.Carriageway, m.Side, -1, 0, 0, edge?.Path ?? surface, surface, surface));
            }

            closures?.AddRange(m.HostClosures);
        }
    }
}
