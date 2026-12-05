using System;
using System.Collections.Generic;
using System.Linq;

namespace DwgStreets.Core.Geometry;

/// <summary>
/// Непрерывная цепочка элементов (отрезков и дуг). Параметр — расстояние вдоль пути от начала, [0, Length].
/// </summary>
public sealed class Path2
{
    private readonly Segment[] _segments;
    private readonly double[] _starts;

    public Path2(IEnumerable<Segment> segments)
    {
        _segments = segments.ToArray();
        if (_segments.Length == 0)
        {
            throw new GeometryException("Путь должен содержать хотя бы один элемент.");
        }

        _starts = new double[_segments.Length];
        var total = 0.0;
        for (var i = 0; i < _segments.Length; i++)
        {
            if (i > 0 && !_segments[i - 1].End.AlmostEquals(_segments[i].Start))
            {
                throw new GeometryException(
                    $"Разрыв пути между элементами {i - 1} и {i}: {_segments[i - 1].End} ≠ {_segments[i].Start}.");
            }

            _starts[i] = total;
            total += _segments[i].Length;
        }

        Length = total;
    }

    public IReadOnlyList<Segment> Segments => _segments;

    public double Length { get; }

    public Vec2 Start => _segments[0].Start;

    public Vec2 End => _segments[_segments.Length - 1].End;

    public bool IsClosed => Start.AlmostEquals(End);

    public BBox Bounds => _segments.Aggregate(BBox.Empty, (box, seg) => box.Union(seg.Bounds));

    /// <summary>
    /// Путь из вершин полилинии AutoCAD: <paramref name="bulges"/>[i] относится к участку от вершины i к i+1.
    /// Участки нулевой длины (совпадающие вершины) пропускаются.
    /// </summary>
    public static Path2 FromBulgeVertices(IReadOnlyList<Vec2> vertices, IReadOnlyList<double> bulges, bool closed)
    {
        if (vertices.Count != bulges.Count)
        {
            throw new ArgumentException("Число bulge должно совпадать с числом вершин.", nameof(bulges));
        }

        var segments = new List<Segment>();
        var count = closed ? vertices.Count : vertices.Count - 1;
        for (var i = 0; i < count; i++)
        {
            var a = vertices[i];
            var b = vertices[(i + 1) % vertices.Count];
            if (a.AlmostEquals(b))
            {
                continue;
            }

            // Начало берём из конца предыдущего элемента, чтобы не копить погрешность на стыках.
            if (segments.Count > 0)
            {
                a = segments[segments.Count - 1].End;
            }

            segments.Add(Math.Abs(bulges[i]) < 1e-12 ? new LineSeg(a, b) : ArcSeg.FromBulge(a, b, bulges[i]));
        }

        if (segments.Count == 0)
        {
            throw new GeometryException("Полилиния не содержит элементов ненулевой длины.");
        }

        return new Path2(segments);
    }

    /// <summary>Расстояние от начала пути до начала элемента <paramref name="index"/>.</summary>
    public double SegmentStart(int index) => _starts[index];

    /// <summary>
    /// Элемент и расстояние внутри него для расстояния <paramref name="s"/> вдоль пути (с ограничением [0, Length]).
    /// На стыке выбирается следующий элемент, в конце пути — последний.
    /// </summary>
    public (int Index, double Local) Locate(double s)
    {
        s = Math.Max(0, Math.Min(Length, s));
        var index = Array.BinarySearch(_starts, s);
        if (index < 0)
        {
            index = ~index - 1;
        }

        index = Math.Max(0, Math.Min(_segments.Length - 1, index));
        var local = Math.Min(_segments[index].Length, s - _starts[index]);
        return (index, local);
    }

    public Vec2 PointAt(double s)
    {
        var (i, local) = Locate(s);
        return _segments[i].PointAt(local);
    }

    public Vec2 TangentAt(double s)
    {
        var (i, local) = Locate(s);
        return _segments[i].TangentAt(local);
    }

    /// <summary>Касательная непрерывна на стыке элементов <paramref name="joint"/> − 1 и <paramref name="joint"/>.</summary>
    public bool IsSmoothAt(int joint)
    {
        var t0 = _segments[joint - 1].EndTangent;
        var t1 = _segments[joint].StartTangent;
        return t0.Dot(t1) > 0 && Math.Abs(t0.Cross(t1)) <= Tolerance.Eps;
    }

    /// <summary>
    /// Эквидистанта постоянной ширины (влево — плюс). Дуги остаются дугами.
    /// На изломах соседние элементы продлеваются или обрезаются до пересечения (острый угол);
    /// если пересечения нет — стык замыкается отрезком.
    /// </summary>
    public Path2 Offset(double distance)
    {
        if (Tolerance.IsZero(distance))
        {
            return this;
        }

        var offsets = new Segment[_segments.Length];
        for (var i = 0; i < _segments.Length; i++)
        {
            offsets[i] = _segments[i].Offset(distance)
                ?? throw new GeometryException(
                    $"Ширина {distance:0.###} м не помещается в кривую ({_segments[i]}): эквидистанта вырождается.");
        }

        var result = new List<Segment>(_segments.Length);
        result.Add(offsets[0]);
        for (var i = 1; i < offsets.Length; i++)
        {
            var prev = result[result.Count - 1];
            var next = offsets[i];
            if (prev.End.AlmostEquals(next.Start))
            {
                result.Add(next);
                continue;
            }

            var corner = _segments[i].Start;
            var join = JoinPoint(prev, next, corner, Math.Abs(distance));
            if (join is { } x)
            {
                result[result.Count - 1] = prev.WithEnd(x);
                result.Add(next.WithStart(x));
            }
            else
            {
                result.Add(new LineSeg(prev.End, next.Start));
                result.Add(next);
            }
        }

        return new Path2(result);
    }

    /// <summary>
    /// Ориентированная площадь замкнутого пути (против часовой — плюс). Для незамкнутого путь замыкается хордой.
    /// </summary>
    public double SignedArea
    {
        get
        {
            var area = 0.0;
            foreach (var seg in _segments)
            {
                area += ((seg.Start.X * seg.End.Y) - (seg.End.X * seg.Start.Y)) / 2;
                area += seg.BulgeArea;
            }

            var (a, b) = (End, Start);
            return area + (((a.X * b.Y) - (b.X * a.Y)) / 2);
        }
    }

    /// <summary>Вершины и bulge для полилинии AutoCAD (обратно к <see cref="FromBulgeVertices"/>, незамкнутая).</summary>
    public (IReadOnlyList<Vec2> Vertices, IReadOnlyList<double> Bulges) ToBulgeVertices()
    {
        var vertices = new List<Vec2>(_segments.Length + 1);
        var bulges = new List<double>(_segments.Length + 1);
        foreach (var seg in _segments)
        {
            vertices.Add(seg.Start);
            bulges.Add(seg is ArcSeg arc ? arc.Bulge : 0);
        }

        vertices.Add(End);
        bulges.Add(0);
        return (vertices, bulges);
    }

    /// <summary>Замкнутый путь из частей; соседние части стыкуются в пределах допуска.</summary>
    public static Path2 Join(params Path2[] parts) => new(parts.SelectMany(p => p.Segments));

    /// <summary>Точка стыка двух эквидистант на изломе: пересечение их продолжений, ближайшее к углу.</summary>
    private static Vec2? JoinPoint(Segment a, Segment b, Vec2 corner, double distance)
    {
        IReadOnlyList<Vec2> candidates = (a, b) switch
        {
            (LineSeg la, LineSeg lb) => Intersections.LineLine(la.Start, la.Direction, lb.Start, lb.Direction) is { } p ? new[] { p } : Array.Empty<Vec2>(),
            (LineSeg la, ArcSeg ab) => Intersections.LineCircle(la.Start, la.Direction, ab.Center, ab.Radius),
            (ArcSeg aa, LineSeg lb) => Intersections.LineCircle(lb.Start, lb.Direction, aa.Center, aa.Radius),
            (ArcSeg aa, ArcSeg ab) => Intersections.CircleCircle(aa.Center, aa.Radius, ab.Center, ab.Radius),
            _ => Array.Empty<Vec2>(),
        };

        // Пересечение должно быть рядом с углом; слишком далёкое (почти разворот) — не берём, замыкаем отрезком.
        var limit = distance * 20;
        Vec2? best = null;
        var bestDist = double.PositiveInfinity;
        foreach (var c in candidates)
        {
            var d = c.DistanceTo(corner);
            if (d < bestDist && d <= limit)
            {
                best = c;
                bestDist = d;
            }
        }

        return best;
    }

    public Path2 Reversed() => new(_segments.Reverse().Select(s => s.Reversed()));
}
