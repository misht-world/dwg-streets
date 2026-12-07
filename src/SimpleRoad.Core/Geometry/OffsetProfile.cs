using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleRoad.Core.Geometry;

/// <summary>
/// Точка профиля: расстояние <see cref="S"/> вдоль основной оси и смещение. <see cref="Radius"/> &gt; 0 — излом оси
/// элемента в этой точке скруглён дугой этого радиуса (FILLET пользователя, SPEC v2 §3.1); 0 — без дуги.
/// </summary>
public readonly record struct ProfilePoint(double S, double Offset, double Radius = 0);

/// <summary>Профиль на основной оси длины L: участок [From, To] и смещение на нём.</summary>
public sealed record ProfileSpan(double From, double To, PiecewiseLinear Offset);

/// <summary>
/// Профиль смещений вспомогательной оси относительно основной — источник истины для оси элемента (SPEC v2 §3.1).
/// Точки по возрастанию расстояния вдоль основной оси, между ними смещение меняется линейно; равные смещения —
/// линия, параллельная основной оси (на её кривых — концентрические дуги).
/// Конец, привязанный к концу основной оси (<see cref="FromStart"/>, <see cref="ToEnd"/>), следует за ним при правке основной оси.
/// </summary>
public sealed class OffsetProfile
{
    /// <summary>Шаг аппроксимации при обратной проекции, м.</summary>
    public const double SampleStep = 0.5;

    /// <summary>Отклонение, в пределах которого точки профиля считаются лежащими на одной прямой, м.</summary>
    public const double SimplifyTolerance = 0.005;

    /// <summary>Конец оси элемента ближе этого к концу основной оси привязан к нему, м.</summary>
    public const double EndSnap = 0.01;

    private readonly ProfilePoint[] _points;

    public OffsetProfile(IEnumerable<ProfilePoint> points, bool fromStart, bool toEnd)
    {
        _points = points.OrderBy(p => p.S).ToArray();
        if (_points.Length < 2)
        {
            throw new ArgumentException("Профиль смещений: нужно не меньше двух точек.", nameof(points));
        }

        FromStart = fromStart;
        ToEnd = toEnd;
    }

    public IReadOnlyList<ProfilePoint> Points => _points;

    /// <summary>Начало привязано к началу основной оси.</summary>
    public bool FromStart { get; }

    /// <summary>Конец привязан к концу основной оси.</summary>
    public bool ToEnd { get; }

    /// <summary>Постоянное смещение по всей основной оси (оба конца привязаны к её концам).</summary>
    public static OffsetProfile Constant(double offset) =>
        new(new[] { new ProfilePoint(0, offset), new ProfilePoint(1, offset) }, true, true);

    /// <summary>Профиль со смещением, изменённым на <paramref name="delta"/> во всех точках.</summary>
    public OffsetProfile Shifted(double delta) => new(_points.Select(p => p with { Offset = p.Offset + delta }), FromStart, ToEnd);

    /// <summary>
    /// Профиль на основной оси длины <paramref name="length"/>: привязанные концы переносятся на концы оси,
    /// непривязанные обрезаются по оси. <c>null</c> — элемент целиком за пределами оси.
    /// </summary>
    public ProfileSpan? On(double length)
    {
        var old = new PiecewiseLinear(_points.Select(p => (p.S, p.Offset)));
        var points = _points.ToList();
        if (FromStart)
        {
            points[0] = points[0] with { S = 0 };
        }

        if (ToEnd)
        {
            var last = points[points.Count - 1];
            points.RemoveAll(p => p.S >= length - Tolerance.Eps);
            var value = last.S <= length ? last.Offset : old.At(length);
            points.Add(new ProfilePoint(length, value));
        }

        var from = Math.Max(0, points[0].S);
        var to = Math.Min(length, points[points.Count - 1].S);
        if (to - from <= Tolerance.Eps)
        {
            return null;
        }

        return new ProfileSpan(from, to, new PiecewiseLinear(points.Select(p => (p.S, p.Offset))));
    }

    /// <summary>
    /// Профили задают ту же ось на основной оси длины <paramref name="length"/>: те же концы и привязки, смещения во
    /// всех изломах обоих и скругления — в пределах <paramref name="tolerance"/>.
    /// </summary>
    public static bool Equivalent(OffsetProfile a, OffsetProfile b, double length, double tolerance = SimplifyTolerance)
    {
        if (a.FromStart != b.FromStart || a.ToEnd != b.ToEnd)
        {
            return false;
        }

        if (a.On(length) is not { } x || b.On(length) is not { } y)
        {
            return a.On(length) is null && b.On(length) is null;
        }

        if (Math.Abs(x.From - y.From) > tolerance || Math.Abs(x.To - y.To) > tolerance)
        {
            return false;
        }

        var at = new[] { x.From, x.To }.Concat(x.Offset.BreaksWithin(x.From, x.To)).Concat(y.Offset.BreaksWithin(y.From, y.To));
        if (at.Any(s => Math.Abs(x.Offset.Left(s) - y.Offset.Left(s)) > tolerance || Math.Abs(x.Offset.Right(s) - y.Offset.Right(s)) > tolerance))
        {
            return false;
        }

        var ra = a.Points.Where(p => p.Radius > Tolerance.Eps).ToList();
        var rb = b.Points.Where(p => p.Radius > Tolerance.Eps).ToList();
        return ra.Count == rb.Count && ra.Zip(rb, (p, q) => Math.Abs(p.S - q.S) <= tolerance && Math.Abs(p.Radius - q.Radius) <= tolerance).All(v => v);
    }

    /// <summary>
    /// Профиль из точек (расстояние, смещение), например обратной проекции оси элемента (<see cref="Sample"/>):
    /// точки на одной прямой в координатах (s, смещение) схлопываются, концы у концов основной оси привязываются.
    /// </summary>
    public static OffsetProfile FromSamples(IEnumerable<ProfilePoint> samples, double length, double tolerance = SimplifyTolerance)
    {
        var sorted = new List<ProfilePoint>();
        foreach (var p in samples.OrderBy(p => p.S))
        {
            if (sorted.Count > 0 && p.S - sorted[sorted.Count - 1].S <= Tolerance.Eps)
            {
                continue;
            }

            sorted.Add(p);
        }

        if (sorted.Count < 2)
        {
            throw new GeometryException("Ось элемента вырождена: её проекция на основную ось — точка.");
        }

        var kept = WithoutCollinear(Simplify(sorted, tolerance));
        var fromStart = kept[0].S <= EndSnap;
        var toEnd = kept[kept.Count - 1].S >= length - EndSnap;
        if (fromStart)
        {
            kept[0] = kept[0] with { S = 0 };
        }

        if (toEnd)
        {
            kept[kept.Count - 1] = kept[kept.Count - 1] with { S = length };
        }

        // Постоянное смещение по всей оси — в том же виде, что и из шаблона (иначе элемент считается сдвинутым).
        if (kept.Count == 2 && fromStart && toEnd && Math.Abs(kept[0].Offset - kept[1].Offset) <= tolerance)
        {
            return Constant((kept[0].Offset + kept[1].Offset) / 2);
        }

        return new OffsetProfile(kept, fromStart, toEnd);
    }

    /// <summary>
    /// Обратная проекция линии <paramref name="drawn"/> на основную ось <paramref name="main"/>: вершины и точки с шагом
    /// <see cref="SampleStep"/> → (расстояние вдоль оси, знаковое смещение; влево — плюс). Расстояния — в пределах оси.
    /// Точки снаружи излома основной оси (без перпендикуляра ни к одному куску) пропускаются, кроме концов линии.
    /// </summary>
    public static List<ProfilePoint> Sample(Path2 main, Path2 drawn)
    {
        var result = new List<ProfilePoint>();
        double? hint = null;
        for (var i = 0; i < drawn.Segments.Count; i++)
        {
            var seg = drawn.Segments[i];
            var n = Math.Max(1, (int)Math.Ceiling(seg.Length / SampleStep));
            for (var k = i == 0 ? 0 : 1; k <= n; k++)
            {
                var p = seg.PointAt(seg.Length * k / n);
                var (s, offset, perpendicular) = Project(main, p, hint);
                var isEnd = (i == 0 && k == 0) || (i == drawn.Segments.Count - 1 && k == n);
                if (perpendicular || isEnd)
                {
                    result.Add(new ProfilePoint(s, offset));
                    hint = s;
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Проекция точки на ось: расстояние вдоль оси, знаковое смещение по нормали и признак, что проекция
    /// перпендикулярна куску оси (иначе точка снаружи излома или за концом оси). Из равноудалённых вариантов
    /// берётся ближайший к <paramref name="hint"/>.
    /// </summary>
    public static (double S, double Offset, bool Perpendicular) Project(Path2 main, Vec2 p, double? hint = null)
    {
        (double S, double Dist, int Index, double Local, bool Perp)? best = null;
        for (var i = 0; i < main.Segments.Count; i++)
        {
            var seg = main.Segments[i];
            var local = seg.ClosestParameter(p);
            var foot = seg.PointAt(local);
            var dist = foot.DistanceTo(p);
            var along = Math.Abs((p - foot).Dot(seg.TangentAt(local)));
            var perp = along <= 1e-6 * Math.Max(1, dist);
            var s = main.SegmentStart(i) + local;
            // Ближайший кусок; при равенстве — с перпендикулярной проекцией, затем ближайший к подсказке.
            var better = best is not { } b
                         || dist < b.Dist - 1e-6
                         || (dist <= b.Dist + 1e-6
                             && ((perp && !b.Perp) || (perp == b.Perp && hint is { } h && Math.Abs(s - h) < Math.Abs(b.S - h))));
            if (better)
            {
                best = (s, dist, i, local, perp);
            }
        }

        var r = best!.Value;
        var segment = main.Segments[r.Index];
        var offset = segment.TangentAt(r.Local).Cross(p - segment.PointAt(r.Local));
        return (Math.Max(0, Math.Min(main.Length, r.S)), offset, r.Perp);
    }

    /// <summary>
    /// Без внутренних точек, лежащих на прямой между соседями (Дуглас — Пейкер оставляет их, когда делит участок
    /// постоянного смещения не в изломе).
    /// </summary>
    private static List<ProfilePoint> WithoutCollinear(List<ProfilePoint> points)
    {
        const double collinear = 1e-4;
        var result = new List<ProfilePoint>(points);
        for (var i = 1; i < result.Count - 1;)
        {
            var (a, p, b) = (result[i - 1], result[i], result[i + 1]);
            var t = (p.S - a.S) / (b.S - a.S);
            if (Math.Abs(a.Offset + (t * (b.Offset - a.Offset)) - p.Offset) <= collinear)
            {
                result.RemoveAt(i);
            }
            else
            {
                i++;
            }
        }

        return result;
    }

    /// <summary>Дуглас — Пейкер по отклонению смещения.</summary>
    private static List<ProfilePoint> Simplify(List<ProfilePoint> points, double tolerance)
    {
        var keep = new bool[points.Count];
        keep[0] = keep[points.Count - 1] = true;
        var stack = new Stack<(int A, int B)>();
        stack.Push((0, points.Count - 1));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            var (pa, pb) = (points[a], points[b]);
            var worst = -1;
            var worstError = tolerance;
            for (var i = a + 1; i < b; i++)
            {
                var t = (points[i].S - pa.S) / (pb.S - pa.S);
                var error = Math.Abs(points[i].Offset - (pa.Offset + ((pb.Offset - pa.Offset) * t)));
                if (error > worstError)
                {
                    worst = i;
                    worstError = error;
                }
            }

            if (worst >= 0)
            {
                keep[worst] = true;
                stack.Push((a, worst));
                stack.Push((worst, b));
            }
        }

        return points.Where((_, i) => keep[i]).ToList();
    }
}
