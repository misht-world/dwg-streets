using System;
using System.Collections.Generic;
using System.Linq;

namespace DwgStreets.Core.Geometry;

/// <summary>
/// Кусочно-линейная функция расстояния вдоль оси (ширина, смещение).
/// Узлы упорядочены по X; два узла с одинаковым X — скачок (значение слева, затем справа).
/// За пределами узлов функция продолжается постоянной. Без узлов — тождественный ноль.
/// </summary>
public sealed class PiecewiseLinear
{
    public static readonly PiecewiseLinear Zero = new(Array.Empty<(double, double)>());

    private readonly (double X, double Y)[] _points;

    public PiecewiseLinear(IEnumerable<(double X, double Y)> points)
    {
        _points = Normalize(points.ToList());
    }

    public IReadOnlyList<(double X, double Y)> Points => _points;

    public static PiecewiseLinear Constant(double value) => Tolerance.IsZero(value) ? Zero : new(new[] { (0.0, value) });

    /// <summary>
    /// Трапеция: 0 до <paramref name="a"/>, рост до <paramref name="height"/> к <paramref name="b"/>,
    /// постоянна до <paramref name="c"/>, спад к нулю к <paramref name="d"/>. a ≤ b ≤ c ≤ d; a = b — скачок.
    /// </summary>
    public static PiecewiseLinear Trapezoid(double a, double b, double c, double d, double height) =>
        new(new[] { (a, 0.0), (a, b > a ? 0.0 : height), (b, height), (c, height), (d, d > c ? 0.0 : height), (d, 0.0) });

    /// <summary>Значение справа от <paramref name="x"/> (после скачка).</summary>
    public double At(double x) => Right(x);

    public double Right(double x) => Eval(x, right: true);

    public double Left(double x) => Eval(x, right: false);

    /// <summary>X всех узлов (без повторов) в пределах (<paramref name="from"/>, <paramref name="to"/>).</summary>
    public IEnumerable<double> BreaksWithin(double from, double to) =>
        _points.Select(p => p.X).Where(x => x > from + Tolerance.Eps && x < to - Tolerance.Eps).Distinct();

    public bool HasJumpAt(double x) => !Tolerance.AreEqual(Left(x), Right(x));

    /// <summary>Функция тождественно равна нулю на [<paramref name="from"/>, <paramref name="to"/>].</summary>
    public bool IsZeroOn(double from, double to) =>
        Tolerance.IsZero(Right(from)) && Tolerance.IsZero(Left(to)) && BreaksWithin(from, to).All(x => Tolerance.IsZero(Left(x)) && Tolerance.IsZero(Right(x)));

    public bool IsZero => _points.All(p => Tolerance.IsZero(p.Y));

    public static PiecewiseLinear operator +(PiecewiseLinear f, PiecewiseLinear g) => Combine(f, g, (a, b) => a + b, crossings: false);

    public static PiecewiseLinear operator -(PiecewiseLinear f, PiecewiseLinear g) => Combine(f, g, (a, b) => a - b, crossings: false);

    public static PiecewiseLinear operator -(PiecewiseLinear f) => f * -1;

    public static PiecewiseLinear operator *(PiecewiseLinear f, double k) => new(f._points.Select(p => (p.X, p.Y * k)));

    public static PiecewiseLinear Min(PiecewiseLinear f, PiecewiseLinear g) => Combine(f, g, Math.Min, crossings: true);

    public static PiecewiseLinear Max(PiecewiseLinear f, PiecewiseLinear g) => Combine(f, g, Math.Max, crossings: true);

    public static PiecewiseLinear Sum(IEnumerable<PiecewiseLinear> items) => items.Aggregate(Zero, (acc, f) => acc + f);

    /// <summary>Отрицательные значения заменяются нулём.</summary>
    public PiecewiseLinear ClampNonNegative() => Max(this, Zero);

    public override string ToString() =>
        string.Join(" ", _points.Select(p => FormattableString.Invariant($"({p.X:0.###};{p.Y:0.###})")));

    private double Eval(double x, bool right)
    {
        if (_points.Length == 0)
        {
            return 0;
        }

        if (x < _points[0].X)
        {
            return _points[0].Y;
        }

        if (x > _points[_points.Length - 1].X)
        {
            return _points[_points.Length - 1].Y;
        }

        // Узлы в точке x: слева — первый, справа — последний.
        var first = -1;
        var last = -1;
        for (var i = 0; i < _points.Length; i++)
        {
            if (Math.Abs(_points[i].X - x) <= 1e-12)
            {
                if (first < 0)
                {
                    first = i;
                }

                last = i;
            }
        }

        if (first >= 0)
        {
            return _points[right ? last : first].Y;
        }

        for (var i = 1; i < _points.Length; i++)
        {
            var (x0, y0) = _points[i - 1];
            var (x1, y1) = _points[i];
            if (x >= x0 && x <= x1)
            {
                return y0 + ((y1 - y0) * (x - x0) / (x1 - x0));
            }
        }

        return _points[_points.Length - 1].Y;
    }

    private static PiecewiseLinear Combine(PiecewiseLinear f, PiecewiseLinear g, Func<double, double, double> op, bool crossings)
    {
        var xs = f._points.Select(p => p.X).Concat(g._points.Select(p => p.X)).Distinct().OrderBy(x => x).ToList();
        if (xs.Count == 0)
        {
            return Constant(op(0, 0));
        }

        if (crossings)
        {
            // Точки пересечения f и g внутри интервалов — там излом min/max.
            var extra = new List<double>();
            for (var i = 1; i < xs.Count; i++)
            {
                var (a, b) = (xs[i - 1], xs[i]);
                var da = f.Right(a) - g.Right(a);
                var db = f.Left(b) - g.Left(b);
                if ((da < -1e-12 && db > 1e-12) || (da > 1e-12 && db < -1e-12))
                {
                    extra.Add(a + ((b - a) * da / (da - db)));
                }
            }

            xs = xs.Concat(extra).OrderBy(x => x).ToList();
        }

        var points = new List<(double, double)>();
        foreach (var x in xs)
        {
            var left = op(f.Left(x), g.Left(x));
            var right = op(f.Right(x), g.Right(x));
            points.Add((x, left));
            if (!Tolerance.AreEqual(left, right))
            {
                points.Add((x, right));
            }
        }

        return new PiecewiseLinear(points);
    }

    /// <summary>Сортировка, удаление лишних узлов (на одной прямой, повторы).</summary>
    private static (double X, double Y)[] Normalize(List<(double X, double Y)> points)
    {
        // Устойчивая сортировка: порядок узлов с одинаковым X (скачок) сохраняется.
        var sorted = points.Select((p, i) => (p, i)).OrderBy(t => t.p.X).ThenBy(t => t.i).Select(t => t.p).ToList();
        var result = new List<(double X, double Y)>();
        foreach (var p in sorted)
        {
            if (result.Count > 0)
            {
                var last = result[result.Count - 1];
                if (Math.Abs(last.X - p.X) <= 1e-12 && Tolerance.AreEqual(last.Y, p.Y))
                {
                    continue;
                }

                // Не больше двух узлов в одной точке: промежуточные значения скачка не нужны.
                if (result.Count >= 2 && Math.Abs(result[result.Count - 2].X - p.X) <= 1e-12 && Math.Abs(last.X - p.X) <= 1e-12)
                {
                    result[result.Count - 1] = p;
                    continue;
                }
            }

            result.Add(p);
        }

        // Узлы на прямой между соседями не нужны.
        var changed = true;
        while (changed)
        {
            changed = false;
            for (var i = 1; i < result.Count - 1; i++)
            {
                var (x0, y0) = result[i - 1];
                var (x1, y1) = result[i];
                var (x2, y2) = result[i + 1];
                if (x0 >= x1 || x1 >= x2)
                {
                    continue;
                }

                var expected = y0 + ((y2 - y0) * (x1 - x0) / (x2 - x0));
                if (Tolerance.AreEqual(expected, y1))
                {
                    result.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
        }

        // Постоянные «хвосты» по краям лишние.
        while (result.Count >= 2 && result[0].X < result[1].X && Tolerance.AreEqual(result[0].Y, result[1].Y))
        {
            result.RemoveAt(0);
        }

        while (result.Count >= 2 && result[result.Count - 2].X < result[result.Count - 1].X
               && Tolerance.AreEqual(result[result.Count - 1].Y, result[result.Count - 2].Y))
        {
            result.RemoveAt(result.Count - 1);
        }

        if (result.Count == 1 && Tolerance.IsZero(result[0].Y))
        {
            result.Clear();
        }

        return result.ToArray();
    }
}
