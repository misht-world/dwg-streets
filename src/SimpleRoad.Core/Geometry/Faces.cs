using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleRoad.Core.Geometry;

/// <summary>Участок границы грани: исходная линия и лежит ли грань слева от неё (по ходу линии).</summary>
public readonly record struct FaceSide(int Source, bool Left, double Length);

/// <summary>
/// Замкнутая область между линиями: внешний контур (против часовой), дыры (по часовой) и участки границы
/// с исходными линиями.
/// </summary>
public sealed record Face(Path2 Outer, IReadOnlyList<Path2> Holes, IReadOnlyList<FaceSide> Sides)
{
    public double Area => Outer.SignedArea - Holes.Sum(h => Math.Abs(h.SignedArea));
}

/// <summary>
/// Плоское разбиение набора линий (отрезки и дуги) на замкнутые области — основа заливок. Линии режутся
/// в точках пересечения и касания концом, концы ближе <see cref="Snap"/> сливаются, висячие куски отбрасываются.
/// </summary>
public static class Faces
{
    /// <summary>Допуск слияния концов, м.</summary>
    public const double Snap = 1e-3;

    /// <summary>Области меньше этой площади (вырожденные) отбрасываются, м².</summary>
    private const double MinArea = 1e-3;

    /// <summary>Шаг сетки поиска пересечений, м.</summary>
    private const double Cell = 4;

    public static List<Face> Find(IReadOnlyList<Path2> curves)
    {
        var pieces = Split(curves);
        var graph = new Graph();
        foreach (var (seg, source) in pieces)
        {
            graph.Add(seg, source);
        }

        return graph.Faces();
    }

    /// <summary>Контур как многоугольник (дуги — хордами не длиннее 5°), без повтора первой точки.</summary>
    public static List<Vec2> Polygon(Path2 path)
    {
        var points = new List<Vec2>();
        foreach (var seg in path.Segments)
        {
            points.Add(seg.Start);
            if (seg is ArcSeg arc)
            {
                var n = Math.Max(2, (int)Math.Ceiling(Math.Abs(arc.Sweep) / (Math.PI / 36)));
                for (var i = 1; i < n; i++)
                {
                    points.Add(arc.PointAt(arc.Length * i / n));
                }
            }
        }

        if (points.Count > 1 && points[points.Count - 1].AlmostEquals(points[0]))
        {
            points.RemoveAt(points.Count - 1);
        }

        return points;
    }

    /// <summary>Точка внутри многоугольника (чётность пересечений).</summary>
    public static bool Contains(IReadOnlyList<Vec2> polygon, Vec2 p)
    {
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var (a, b) = (polygon[i], polygon[j]);
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < ((b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y)) + a.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    // ---------------- разрезание ----------------

    private static List<(Segment Seg, int Source)> Split(IReadOnlyList<Path2> curves)
    {
        var segs = new List<(Segment Seg, int Source)>();
        for (var i = 0; i < curves.Count; i++)
        {
            segs.AddRange(curves[i].Segments.Where(s => s.Length > Snap / 10).Select(s => (s, i)));
        }

        var boxes = segs.Select(s => s.Seg.Bounds.Expand(Snap)).ToArray();
        var cuts = segs.Select(_ => new List<double>()).ToArray();
        var grid = new Dictionary<(int, int), List<int>>();
        for (var i = 0; i < segs.Count; i++)
        {
            var b = boxes[i];
            for (var x = (int)Math.Floor(b.MinX / Cell); x <= (int)Math.Floor(b.MaxX / Cell); x++)
            {
                for (var y = (int)Math.Floor(b.MinY / Cell); y <= (int)Math.Floor(b.MaxY / Cell); y++)
                {
                    if (!grid.TryGetValue((x, y), out var list))
                    {
                        list = new List<int>();
                        grid[(x, y)] = list;
                    }

                    list.Add(i);
                }
            }
        }

        var done = new HashSet<(int, int)>();
        foreach (var list in grid.Values)
        {
            for (var p = 0; p < list.Count; p++)
            {
                for (var q = p + 1; q < list.Count; q++)
                {
                    var (i, j) = (Math.Min(list[p], list[q]), Math.Max(list[p], list[q]));
                    if (!Overlap(boxes[i], boxes[j]) || !done.Add((i, j)))
                    {
                        continue;
                    }

                    var (a, b) = (segs[i].Seg, segs[j].Seg);
                    foreach (var x in Intersections.Of(a, b))
                    {
                        cuts[i].Add(a.ClosestParameter(x));
                        cuts[j].Add(b.ClosestParameter(x));
                    }

                    Touch(a, b, cuts[j]);
                    Touch(b, a, cuts[i]);
                }
            }
        }

        var result = new List<(Segment, int)>();
        for (var i = 0; i < segs.Count; i++)
        {
            var seg = segs[i].Seg;
            var ps = cuts[i].Where(t => t > Snap && t < seg.Length - Snap).OrderBy(t => t).ToList();
            var from = 0.0;
            foreach (var t in ps.Append(seg.Length))
            {
                if (t - from > Snap / 2)
                {
                    result.Add((from <= 0 && t >= seg.Length ? seg : seg.Sub(from, t), segs[i].Source));
                    from = t;
                }
            }
        }

        return result;
    }

    /// <summary>Концы <paramref name="a"/>, лежащие на <paramref name="b"/> (Т-образное примыкание), — точки разреза <paramref name="b"/>.</summary>
    private static void Touch(Segment a, Segment b, List<double> cutsOfB)
    {
        foreach (var e in new[] { a.Start, a.End })
        {
            var t = b.ClosestParameter(e);
            if (b.PointAt(t).DistanceTo(e) <= Snap)
            {
                cutsOfB.Add(t);
            }
        }
    }

    private static bool Overlap(BBox a, BBox b) => a.MinX <= b.MaxX && b.MinX <= a.MaxX && a.MinY <= b.MaxY && b.MinY <= a.MaxY;

    // ---------------- граф ----------------

    private sealed class Edge
    {
        public Edge(int u, int v, Segment seg, int source)
        {
            (U, V, Seg, Source) = (u, v, seg, source);
        }

        public int U { get; }

        public int V { get; }

        /// <summary>Кусок от узла <see cref="U"/> к <see cref="V"/>, по ходу исходной линии.</summary>
        public Segment Seg { get; }

        public int Source { get; }

        public bool Removed { get; set; }
    }

    private sealed class Graph
    {
        private readonly List<Vec2> _nodes = new();
        private readonly Dictionary<(long, long), List<int>> _nodeGrid = new();
        private readonly List<Edge> _edges = new();
        private readonly HashSet<(int, int, long, long)> _keys = new();

        public void Add(Segment seg, int source)
        {
            var u = Node(seg.Start);
            var v = Node(seg.End);
            if (u == v)
            {
                return;
            }

            // Совпадающие куски (общая граница двух линий) — один раз.
            var mid = seg.PointAt(seg.Length / 2);
            var key = (Math.Min(u, v), Math.Max(u, v), (long)Math.Round(mid.X * 100), (long)Math.Round(mid.Y * 100));
            if (!_keys.Add(key))
            {
                return;
            }

            _edges.Add(new Edge(u, v, Fitted(seg, _nodes[u], _nodes[v]), source));
        }

        /// <summary>
        /// Кусок с концами точно в узлах. Дуга при подгонке меняет только углы — если узел чуть в стороне от её
        /// окружности (в пределах <see cref="Snap"/>), конец не совпадёт и контур грани не соберётся; тогда дуга — через
        /// узлы и свою середину.
        /// </summary>
        private static Segment Fitted(Segment seg, Vec2 start, Vec2 end)
        {
            var fitted = seg.WithStart(start).WithEnd(end);
            if (fitted.Start.AlmostEquals(start) && fitted.End.AlmostEquals(end))
            {
                return fitted;
            }

            return ArcSeg.Through(start, seg.PointAt(seg.Length / 2), end) as Segment ?? new LineSeg(start, end);
        }

        private int Node(Vec2 p)
        {
            var (kx, ky) = ((long)Math.Floor(p.X / Snap), (long)Math.Floor(p.Y / Snap));
            for (var dx = -1; dx <= 1; dx++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    if (_nodeGrid.TryGetValue((kx + dx, ky + dy), out var list))
                    {
                        foreach (var n in list.Where(n => _nodes[n].DistanceTo(p) <= Snap))
                        {
                            return n;
                        }
                    }
                }
            }

            _nodes.Add(p);
            if (!_nodeGrid.TryGetValue((kx, ky), out var own))
            {
                own = new List<int>();
                _nodeGrid[(kx, ky)] = own;
            }

            own.Add(_nodes.Count - 1);
            return _nodes.Count - 1;
        }

        public List<Face> Faces()
        {
            for (var pass = 0; pass < 20; pass++)
            {
                Prune();
                var cycles = Cycles();
                var bridges = cycles.SelectMany(c =>
                {
                    var set = new HashSet<int>(c);
                    return c.Where(h => set.Contains(h ^ 1));
                }).Select(h => h / 2).Distinct().ToList();
                if (bridges.Count == 0 || pass == 19)
                {
                    return Assemble(cycles);
                }

                // Перемычка между отдельными контурами — обе стороны в одном обходе: убираем, пересчитываем.
                foreach (var e in bridges)
                {
                    _edges[e].Removed = true;
                }
            }

            return new List<Face>();
        }

        /// <summary>Убирает висячие куски (узлы степени 1) до неподвижности.</summary>
        private void Prune()
        {
            var degree = new int[_nodes.Count];
            foreach (var e in _edges.Where(e => !e.Removed))
            {
                degree[e.U]++;
                degree[e.V]++;
            }

            var changed = true;
            while (changed)
            {
                changed = false;
                foreach (var e in _edges.Where(e => !e.Removed && (degree[e.U] == 1 || degree[e.V] == 1)))
                {
                    e.Removed = true;
                    degree[e.U]--;
                    degree[e.V]--;
                    changed = true;
                }
            }
        }

        private int Origin(int h) => h % 2 == 0 ? _edges[h / 2].U : _edges[h / 2].V;

        private Segment Oriented(int h) => h % 2 == 0 ? _edges[h / 2].Seg : _edges[h / 2].Seg.Reversed();

        /// <summary>Обходы граней: грань слева от полурёбер; следующее — ближайшее по часовой от обратного.</summary>
        private List<List<int>> Cycles()
        {
            var outgoing = new Dictionary<int, List<int>>();
            for (var e = 0; e < _edges.Count; e++)
            {
                if (_edges[e].Removed)
                {
                    continue;
                }

                foreach (var h in new[] { 2 * e, (2 * e) + 1 })
                {
                    var o = Origin(h);
                    if (!outgoing.TryGetValue(o, out var list))
                    {
                        list = new List<int>();
                        outgoing[o] = list;
                    }

                    list.Add(h);
                }
            }

            var position = new int[_edges.Count * 2];
            foreach (var list in outgoing.Values)
            {
                list.Sort(CompareDirections);
                for (var i = 0; i < list.Count; i++)
                {
                    position[list[i]] = i;
                }
            }

            // Полуребро h приходит в узел Origin(h^1); дальше — ближайшее по часовой от обратного h^1.
            var next = new int[_edges.Count * 2];
            for (var e = 0; e < _edges.Count; e++)
            {
                if (_edges[e].Removed)
                {
                    continue;
                }

                foreach (var h in new[] { 2 * e, (2 * e) + 1 })
                {
                    var twin = h ^ 1;
                    var list = outgoing[Origin(twin)];
                    var k = position[twin];
                    next[h] = list[(k - 1 + list.Count) % list.Count];
                }
            }

            var visited = new bool[_edges.Count * 2];
            var cycles = new List<List<int>>();
            for (var e = 0; e < _edges.Count; e++)
            {
                if (_edges[e].Removed)
                {
                    continue;
                }

                foreach (var start in new[] { 2 * e, (2 * e) + 1 })
                {
                    if (visited[start])
                    {
                        continue;
                    }

                    var cycle = new List<int>();
                    var h = start;
                    while (!visited[h] && cycle.Count <= _edges.Count * 2)
                    {
                        visited[h] = true;
                        cycle.Add(h);
                        h = next[h];
                    }

                    cycles.Add(cycle);
                }
            }

            return cycles;
        }

        /// <summary>Порядок полурёбер вокруг узла против часовой: по касательной, при равенстве — по кривизне (хорда).</summary>
        private int CompareDirections(int x, int y)
        {
            var (sx, sy) = (Oriented(x), Oriented(y));
            var (ax, ay) = (sx.StartTangent.Angle, sy.StartTangent.Angle);
            if (Math.Abs(ax - ay) > 1e-9)
            {
                return ax.CompareTo(ay);
            }

            double Chord(Segment s)
            {
                var d = Math.Min(s.Length / 2, 0.05);
                return (s.PointAt(d) - s.Start).Angle;
            }

            return Chord(sx).CompareTo(Chord(sy));
        }

        private List<Face> Assemble(List<List<int>> cycles)
        {
            // Компоненты связности — для дыр (контур одной компоненты внутри грани другой).
            var parent = Enumerable.Range(0, _nodes.Count).ToArray();
            int Find(int x)
            {
                while (parent[x] != x)
                {
                    parent[x] = parent[parent[x]];
                    x = parent[x];
                }

                return x;
            }

            foreach (var e in _edges.Where(e => !e.Removed))
            {
                parent[Find(e.U)] = Find(e.V);
            }

            var faces = new List<(Path2 Path, List<int> Cycle, double Area, int Component, List<Vec2> Polygon)>();
            var outers = new List<(Path2 Path, List<int> Cycle, int Component)>();
            foreach (var cycle in cycles)
            {
                Path2 path;
                try
                {
                    path = new Path2(cycle.Select(Oriented));
                }
                catch (GeometryException)
                {
                    continue;
                }

                var area = path.SignedArea;
                var component = Find(Origin(cycle[0]));
                if (area > MinArea)
                {
                    faces.Add((path, cycle, area, component, Polygon(path)));
                }
                else if (area < -MinArea)
                {
                    outers.Add((path, cycle, component));
                }
            }

            var holes = faces.Select(_ => new List<(Path2 Path, List<int> Cycle)>()).ToArray();
            foreach (var (path, cycle, component) in outers)
            {
                var probe = path.Start;
                var best = -1;
                for (var i = 0; i < faces.Count; i++)
                {
                    if (faces[i].Component != component && Contains(faces[i].Polygon, probe) && (best < 0 || faces[i].Area < faces[best].Area))
                    {
                        best = i;
                    }
                }

                if (best >= 0)
                {
                    holes[best].Add((path, cycle));
                }
            }

            var result = new List<Face>();
            for (var i = 0; i < faces.Count; i++)
            {
                var sides = faces[i].Cycle.Concat(holes[i].SelectMany(h => h.Cycle))
                    .Select(h => new FaceSide(_edges[h / 2].Source, h % 2 == 0, _edges[h / 2].Seg.Length))
                    .ToList();
                result.Add(new Face(faces[i].Path, holes[i].Select(h => h.Path).ToList(), sides));
            }

            return result;
        }
    }
}
