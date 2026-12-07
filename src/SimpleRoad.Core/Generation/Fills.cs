using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

/// <summary>Заливка: тип покрытия (проезжая часть, тротуар, велодорожка, газон), контур и дыры.</summary>
public sealed record Fill(ElementType Type, Path2 Outer, IReadOnlyList<Path2> Holes)
{
    public double Area => Math.Abs(Outer.SignedArea) - Holes.Sum(h => Math.Abs(h.SignedArea));
}

/// <summary>Линии и контуры улицы — для заливок узла.</summary>
public sealed record FillRoad(RoadGeometry Geometry, IReadOnlyList<OutputCurve> Trimmed);

/// <summary>
/// Заливки — области между нарисованными линиями (кромки, дуги, торцы), поэтому всегда совпадают с ними.
/// Улица и узел разделены невидимыми разрезами ветвей (<see cref="ArmTrim.Cut"/>): заливки улицы — в её блоке,
/// узла — в блоке узла. Тип области улицы — по контуру элемента в её точке; узла — по сторонам дуг и торцов узла.
/// </summary>
public static class Fills
{
    /// <summary>Тип заливки элемента; <c>null</c> — не заливается (отступ, трамвайное полотно).</summary>
    public static ElementType? Kind(ElementType type) => type switch
    {
        ElementType.Carriageway => ElementType.Carriageway,
        ElementType.Sidewalk => ElementType.Sidewalk,
        ElementType.Bike => ElementType.Bike,
        ElementType.Green or ElementType.Median => ElementType.Green,
        _ => null,
    };

    /// <summary>Граница области: кромки, дуги, торцы; разметка, оси и пунктиры переходов — нет.</summary>
    public static bool IsBoundary(OutputCurve c) =>
        c.Layer is not (OutputLayer.Lane or OutputLayer.LaneBus or OutputLayer.Crossing or OutputLayer.Check or OutputLayer.Marking)
        && c.Role is not (RoadGenerator.Roles.CenterLine or RoadGenerator.Roles.LaneDivider or RoadGenerator.Roles.TrackAxis
            or RoadGenerator.Roles.BikeCenter or RoadGenerator.Roles.Crossing);

    /// <summary>Заливки улицы по её линиям после обрезки узлами <paramref name="junctions"/>.</summary>
    public static List<Fill> Road(string roadId, Path2 axis, RoadGeometry geometry, IReadOnlyList<OutputCurve> trimmed, IEnumerable<JunctionGeometry> junctions)
    {
        var trims = junctions.Select(j => j.Trims.TryGetValue(roadId, out var t) ? t : null).OfType<RoadTrim>().ToList();
        var paths = trimmed.Where(IsBoundary).Select(c => c.Path).ToList();
        paths.AddRange(trims.SelectMany(t => t.Cuts));
        paths.AddRange(EndCaps(axis, paths));
        paths.AddRange(OuterEnds(trimmed.Where(IsBoundary).ToList(), paths));

        var strips = Contours(geometry);
        var result = new List<Fill>();
        foreach (var face in Faces.Find(paths))
        {
            if (Inside(face) is not { } p || trims.Any(t => t.InZone(p)) || TypeAt(strips, p) is not { } type)
            {
                continue;
            }

            result.Add(new Fill(type, face.Outer, face.Holes));
        }

        return result;
    }

    /// <summary>Заливки узла: его дуги и торцы, линии его улиц у узла и разрезы ветвей.</summary>
    public static List<Fill> Junction(JunctionGeometry junction, IReadOnlyDictionary<string, FillRoad> roads)
    {
        var trims = junction.Trims.Values.ToList();
        var box = junction.Curves.Aggregate(BBox.Empty.Include(junction.Point), (b, c) => b.Union(c.Path.Bounds));
        var reach = trims.SelectMany(t => t.Arms.Values).Select(a => a.Reach + Math.Max(Math.Abs(a.OuterLo), Math.Abs(a.OuterHi))).DefaultIfEmpty(0).Max();
        box = box.Include(junction.Point).Expand(reach + 10);

        var sources = new List<OutputCurve?>();
        var paths = new List<Path2>();
        foreach (var c in junction.Curves.Where(IsBoundary))
        {
            sources.Add(c);
            paths.Add(c.Path);
        }

        foreach (var trim in trims)
        {
            foreach (var cut in trim.Cuts)
            {
                sources.Add(null);
                paths.Add(cut);
            }

            if (!roads.TryGetValue(trim.RoadId, out var road))
            {
                continue;
            }

            foreach (var c in road.Trimmed.Where(IsBoundary))
            {
                foreach (var run in Within(c.Path, box))
                {
                    sources.Add(null);
                    paths.Add(run);
                }
            }
        }

        var contours = trims.Where(t => roads.ContainsKey(t.RoadId)).ToDictionary(t => t, t => Contours(roads[t.RoadId].Geometry));
        var result = new List<Fill>();
        foreach (var face in Faces.Find(paths))
        {
            if (Inside(face) is not { } p || trims.Any(t => t.BeyondCut(p)))
            {
                continue;
            }

            // Тип — по сторонам дуг, торцов и носов узла (длина участков); их нет — по контурам улиц в зоне узла.
            var type = face.Sides
                .Select(s => (Type: sources[s.Source] is { } c ? (s.Left ? c.LeftFill : c.RightFill) : null, s.Length))
                .Where(x => x.Type is not null)
                .GroupBy(x => x.Type!.Value)
                .OrderByDescending(g => g.Sum(x => x.Length))
                .Select(g => (ElementType?)Kind(g.Key))
                .FirstOrDefault();
            type ??= contours.Where(c => c.Key.InZone(p)).Select(c => TypeAt(c.Value, p)).FirstOrDefault(t => t is not null);
            if (type is { } t)
            {
                result.Add(new Fill(t, face.Outer, face.Holes));
            }
        }

        return result;
    }

    /// <summary>Куски пути из элементов, попадающих в рамку <paramref name="box"/>.</summary>
    private static IEnumerable<Path2> Within(Path2 path, BBox box)
    {
        var run = new List<Segment>();
        foreach (var seg in path.Segments)
        {
            var b = seg.Bounds;
            if (b.MinX <= box.MaxX && box.MinX <= b.MaxX && b.MinY <= box.MaxY && box.MinY <= b.MaxY)
            {
                run.Add(seg);
                continue;
            }

            if (run.Count > 0)
            {
                yield return new Path2(run);
                run = new List<Segment>();
            }
        }

        if (run.Count > 0)
        {
            yield return new Path2(run);
        }
    }

    /// <summary>
    /// Невидимые торцы на концах оси: от крайней до крайней линии, кончающейся на нормали к оси в её конце
    /// (если улица кончается в узле, линий там нет — торца нет).
    /// </summary>
    private static IEnumerable<Path2> EndCaps(Path2 axis, List<Path2> paths)
    {
        foreach (var (origin, tangent) in new[] { (axis.Start, axis.Segments[0].StartTangent), (axis.End, axis.Segments[axis.Segments.Count - 1].EndTangent) })
        {
            var normal = tangent.PerpLeft;
            var offsets = paths.SelectMany(p => new[] { p.Start, p.End })
                .Where(e => Math.Abs((e - origin).Dot(tangent)) <= Faces.Snap)
                .Select(e => (e - origin).Dot(normal))
                .ToList();
            if (offsets.Count >= 2 && offsets.Max() - offsets.Min() > Tolerance.Eps)
            {
                yield return new Path2(new[] { new LineSeg(origin + (normal * offsets.Min()), origin + (normal * offsets.Max())) });
            }
        }
    }

    /// <summary>Наибольшее расстояние между внешними концами кромок одного поперечного элемента, м.</summary>
    private const double CrossEndReach = 30;

    /// <summary>
    /// Невидимые замыкания внешних концов поперечных элементов (въезд, поперечный тротуар, велопереезд): их кромки
    /// уходят за улицу и висят; висячие концы попарно (ближайшие) соединяются отрезком.
    /// </summary>
    private static IEnumerable<Path2> OuterEnds(List<OutputCurve> curves, List<Path2> all)
    {
        var ends = curves
            .Where(c => c.Role is RoadGenerator.Roles.Driveway or RoadGenerator.Roles.CrossSidewalk or RoadGenerator.Roles.BikeCrossing
                or RoadGenerator.Roles.CrossCorner or RoadGenerator.Roles.Chamfer)
            .SelectMany(c => new[] { (c.Path, P: c.Path.Start), (c.Path, P: c.Path.End) })
            .Where(e => !all.Any(o => !ReferenceEquals(o, e.Path) && In(o.Bounds.Expand(Faces.Snap), e.P)
                                      && o.PointAt(o.ClosestParameter(e.P)).DistanceTo(e.P) <= Faces.Snap))
            .Select(e => e.P)
            .ToList();
        var used = new bool[ends.Count];
        for (var i = 0; i < ends.Count; i++)
        {
            if (used[i])
            {
                continue;
            }

            var best = -1;
            for (var j = 0; j < ends.Count; j++)
            {
                if (j != i && !used[j] && ends[i].DistanceTo(ends[j]) <= CrossEndReach && (best < 0 || ends[i].DistanceTo(ends[j]) < ends[i].DistanceTo(ends[best])))
                {
                    best = j;
                }
            }

            if (best >= 0)
            {
                used[i] = used[best] = true;
                yield return new Path2(new[] { new LineSeg(ends[i], ends[best]) });
            }
        }
    }

    private static bool In(BBox b, Vec2 p) => p.X >= b.MinX && p.X <= b.MaxX && p.Y >= b.MinY && p.Y <= b.MaxY;

    /// <summary>Контуры элементов и покрытий улицы как многоугольники; покрытия (переходы, въезды) — первыми.</summary>
    private static List<(ElementType Type, List<Vec2> Polygon)> Contours(RoadGeometry geometry) =>
        geometry.Strips.Reverse().Select(s => (s.Type, Faces.Polygon(s.Contour))).ToList();

    private static ElementType? TypeAt(List<(ElementType Type, List<Vec2> Polygon)> contours, Vec2 p)
    {
        foreach (var (type, polygon) in contours)
        {
            if (Faces.Contains(polygon, p))
            {
                return Kind(type);
            }
        }

        return null;
    }

    /// <summary>
    /// Точка внутри области подальше от границы: от середины длинного участка границы внутрь (влево) до
    /// ближайшей стенки — середина; из нескольких проб — самая широкая.
    /// </summary>
    private static Vec2? Inside(Face face)
    {
        var loops = new[] { face.Outer }.Concat(face.Holes).Select(Faces.Polygon).ToList();
        var edges = loops.SelectMany(l => l.Select((a, i) => (A: a, B: l[(i + 1) % l.Count]))).ToList();
        Vec2? best = null;
        var width = 0.0;
        foreach (var (a, b) in edges.OrderByDescending(e => e.A.DistanceTo(e.B)).Take(24))
        {
            var length = a.DistanceTo(b);
            if (length < 1e-6)
            {
                continue;
            }

            var m = (a + b) / 2;
            var n = ((b - a) / length).PerpLeft;
            var hit = double.PositiveInfinity;
            foreach (var (c, d) in edges)
            {
                if (Ray(m, n, c, d) is { } t && t > 1e-6)
                {
                    hit = Math.Min(hit, t);
                }
            }

            if (!double.IsInfinity(hit) && hit > width)
            {
                (width, best) = (hit, m + (n * (hit / 2)));
            }
        }

        return best;
    }

    /// <summary>Расстояние по лучу p + n·t до отрезка cd; не пересекает — <c>null</c>.</summary>
    private static double? Ray(Vec2 p, Vec2 n, Vec2 c, Vec2 d)
    {
        var e = d - c;
        var den = (n.X * e.Y) - (n.Y * e.X);
        if (Math.Abs(den) < 1e-12)
        {
            return null;
        }

        var w = c - p;
        var t = ((w.X * e.Y) - (w.Y * e.X)) / den;
        var u = ((w.X * n.Y) - (w.Y * n.X)) / den;
        return u >= 0 && u <= 1 ? t : null;
    }
}
