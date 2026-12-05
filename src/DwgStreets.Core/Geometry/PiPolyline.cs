using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DwgStreets.Core.Geometry;

/// <summary>Проблема вписывания кривой в вершину угла поворота.</summary>
/// <param name="Vertex">Индекс вершины (ВУ{Vertex}).</param>
/// <param name="MaxRadius">Наибольший радиус, который помещается при текущих радиусах соседей.</param>
public sealed record FilletProblem(int Vertex, string Message, double MaxRadius);

/// <summary>
/// Ось, заданная ломаной по вершинам угла поворота (ВУ) и радиусами вписанных круговых кривых.
/// Точка 0 — начало трассы, последняя — конец; радиусы в них не используются.
/// Радиус 0 — излом без кривой.
/// </summary>
public sealed class PiPolyline
{
    private const double StraightAngle = 1e-9;

    private readonly Vec2[] _points;
    private readonly double[] _radii;

    public PiPolyline(IReadOnlyList<Vec2> points, IReadOnlyList<double> radii)
    {
        if (points.Count < 2)
        {
            throw new GeometryException("Нужно не меньше двух вершин.");
        }

        if (radii.Count != points.Count)
        {
            throw new ArgumentException("Число радиусов должно совпадать с числом вершин.", nameof(radii));
        }

        for (var i = 1; i < points.Count; i++)
        {
            if (points[i - 1].AlmostEquals(points[i]))
            {
                throw new GeometryException($"Совпадающие вершины {i - 1} и {i}: {points[i]}.");
            }
        }

        if (radii.Any(r => r < 0 || double.IsNaN(r)))
        {
            throw new ArgumentException("Радиус не может быть отрицательным.", nameof(radii));
        }

        _points = points.ToArray();
        _radii = radii.ToArray();
        _radii[0] = 0;
        _radii[_radii.Length - 1] = 0;
    }

    public IReadOnlyList<Vec2> Points => _points;

    public IReadOnlyList<double> Radii => _radii;

    public int Count => _points.Length;

    /// <summary>
    /// Ломаная и радиусы из пути: каждой дуге соответствует ВУ на пересечении касательных,
    /// каждому излому — ВУ с радиусом 0. Дуги ≥ 180° вершиной не задаются.
    /// </summary>
    public static PiPolyline FromPath(Path2 path)
    {
        var points = new List<Vec2> { path.Start };
        var radii = new List<double> { 0 };
        var segments = path.Segments;
        for (var i = 0; i < segments.Count; i++)
        {
            if (i > 0 && !path.IsSmoothAt(i))
            {
                points.Add(segments[i].Start);
                radii.Add(0);
            }

            if (segments[i] is ArcSeg arc)
            {
                if (Math.Abs(arc.Sweep) >= Math.PI - StraightAngle)
                {
                    throw new GeometryException($"Дуга R={F(arc.Radius)} с углом ≥ 180° не задаётся вершиной угла поворота.");
                }

                var pi = Intersections.LineLine(arc.Start, arc.StartTangent, arc.End, arc.EndTangent)
                    ?? throw new GeometryException("Не удалось найти вершину угла для дуги.");
                points.Add(pi);
                radii.Add(arc.Radius);
            }
        }

        points.Add(path.End);
        radii.Add(0);
        return new PiPolyline(points, radii);
    }

    /// <summary>Знаковый угол поворота в вершине (&gt; 0 — влево), (−π, π]. В концах — 0.</summary>
    public double DeflectionAt(int i)
    {
        if (i <= 0 || i >= Count - 1)
        {
            return 0;
        }

        var a = (_points[i] - _points[i - 1]).Normalized();
        var b = (_points[i + 1] - _points[i]).Normalized();
        return Math.Atan2(a.Cross(b), a.Dot(b));
    }

    /// <summary>Тангенс кривой: расстояние от ВУ до начала/конца кривой, R·tg(|θ|/2).</summary>
    public double TangentLengthAt(int i)
    {
        var theta = Math.Abs(DeflectionAt(i));
        return _radii[i] <= Tolerance.Eps || theta <= StraightAngle || theta >= Math.PI - StraightAngle
            ? 0
            : _radii[i] * Math.Tan(theta / 2);
    }

    /// <summary>Наибольший радиус в вершине <paramref name="i"/> при текущих радиусах соседних вершин.</summary>
    public double MaxRadiusAt(int i)
    {
        var theta = Math.Abs(DeflectionAt(i));
        if (theta <= StraightAngle)
        {
            return double.PositiveInfinity;
        }

        if (theta >= Math.PI - StraightAngle)
        {
            return 0;
        }

        var before = _points[i].DistanceTo(_points[i - 1]) - TangentLengthAt(i - 1);
        var after = _points[i].DistanceTo(_points[i + 1]) - TangentLengthAt(i + 1);
        return Math.Max(0, Math.Min(before, after)) / Math.Tan(theta / 2);
    }

    /// <summary>Проверка: кривые помещаются на участках между вершинами, разворотов нет.</summary>
    public IReadOnlyList<FilletProblem> Check()
    {
        var problems = new Dictionary<int, FilletProblem>();
        for (var i = 1; i < Count - 1; i++)
        {
            if (Math.Abs(DeflectionAt(i)) >= Math.PI - StraightAngle)
            {
                problems[i] = new FilletProblem(i, $"ВУ{i}: разворот на 180°.", 0);
            }
        }

        for (var j = 0; j < Count - 1; j++)
        {
            var length = _points[j].DistanceTo(_points[j + 1]);
            var need = TangentLengthAt(j) + TangentLengthAt(j + 1);
            if (need <= length + Tolerance.Eps)
            {
                continue;
            }

            foreach (var i in new[] { j, j + 1 })
            {
                if (_radii[i] > Tolerance.Eps && !problems.ContainsKey(i))
                {
                    var max = MaxRadiusAt(i);
                    problems[i] = new FilletProblem(
                        i,
                        $"ВУ{i}: R={F(_radii[i])} не помещается — на участке {Label(j)}–{Label(j + 1)} длиной {F(length)} м нужно {F(need)} м; максимум R={F(max)}.",
                        max);
                }
            }
        }

        return problems.Values.OrderBy(p => p.Vertex).ToList();
    }

    /// <summary>Ось из отрезков и вписанных дуг. Бросает <see cref="GeometryException"/>, если есть проблемы.</summary>
    public Path2 ToPath()
    {
        var problems = Check();
        if (problems.Count > 0)
        {
            throw new GeometryException(string.Join(" ", problems.Select(p => p.Message)));
        }

        var segments = new List<Segment>();
        var current = _points[0];
        for (var i = 1; i < Count - 1; i++)
        {
            var t = TangentLengthAt(i);
            if (t <= Tolerance.Eps)
            {
                AddLine(segments, current, _points[i]);
                current = segments.Count > 0 ? segments[segments.Count - 1].End : current;
                continue;
            }

            var dirIn = (_points[i] - _points[i - 1]).Normalized();
            var theta = DeflectionAt(i);
            var a = _points[i] - (dirIn * t);
            AddLine(segments, current, a);
            var start = segments.Count > 0 ? segments[segments.Count - 1].End : current;

            var center = start + (dirIn.PerpLeft * (_radii[i] * Math.Sign(theta)));
            var arc = new ArcSeg(center, _radii[i], (start - center).Angle, theta);
            segments.Add(arc);
            current = arc.End;
        }

        AddLine(segments, current, _points[Count - 1]);
        return new Path2(segments);
    }

    public PiPolyline WithRadius(int i, double radius)
    {
        var radii = _radii.ToArray();
        radii[i] = radius;
        return new PiPolyline(_points, radii);
    }

    public PiPolyline WithAllRadii(double radius) =>
        new(_points, _radii.Select((_, i) => i == 0 || i == Count - 1 ? 0 : radius).ToArray());

    /// <summary>Ближайшее к точке звено ломаной ВУ: номер i — звено между вершинами i и i + 1.</summary>
    public int NearestLeg(Vec2 p)
    {
        var best = 0;
        var bestDist = double.PositiveInfinity;
        for (var i = 0; i < Count - 1; i++)
        {
            var leg = new LineSeg(_points[i], _points[i + 1]);
            var d = leg.PointAt(leg.ClosestParameter(p)).DistanceTo(p);
            if (d < bestDist)
            {
                best = i;
                bestDist = d;
            }
        }

        return best;
    }

    /// <summary>
    /// Одна кривая радиуса <paramref name="radius"/> между двумя прямыми звеньями: всё, что было между ними
    /// (вершины, кривые), заменяется одной вершиной на пересечении их продолжений. Звенья сохраняют направление.
    /// </summary>
    public PiPolyline Joined(int legA, int legB, double radius)
    {
        if (legA > legB)
        {
            (legA, legB) = (legB, legA);
        }

        if (legA == legB || legA < 0 || legB > Count - 2)
        {
            throw new GeometryException("Нужны два разных прямых участка оси.");
        }

        var a0 = _points[legA];
        var dirA = (_points[legA + 1] - a0).Normalized();
        var b1 = _points[legB + 1];
        var dirB = (b1 - _points[legB]).Normalized();
        var x = Intersections.LineLine(a0, dirA, b1, dirB)
            ?? throw new GeometryException("Участки параллельны — кривую между ними не вписать.");
        if ((x - a0).Dot(dirA) <= Tolerance.Eps || (b1 - x).Dot(dirB) <= Tolerance.Eps)
        {
            throw new GeometryException("Продолжения участков пересекаются не между ними — кривую не вписать.");
        }

        var points = _points.Take(legA + 1).Append(x).Concat(_points.Skip(legB + 1)).ToList();
        var radii = _radii.Take(legA + 1).Append(radius).Concat(_radii.Skip(legB + 1)).ToList();
        return new PiPolyline(points, radii);
    }

    /// <summary>Ближайшая к точке внутренняя вершина (ВУ); −1, если их нет.</summary>
    public int NearestVertex(Vec2 p)
    {
        var best = -1;
        var bestDist = double.PositiveInfinity;
        for (var i = 1; i < Count - 1; i++)
        {
            var d = _points[i].DistanceTo(p);
            if (d < bestDist)
            {
                best = i;
                bestDist = d;
            }
        }

        return best;
    }

    /// <summary>Подпись вершины: НТ — начало трассы, КТ — конец, ВУn — вершина угла.</summary>
    public string Label(int i) => i == 0 ? "НТ" : i == Count - 1 ? "КТ" : "ВУ" + i.ToString(CultureInfo.InvariantCulture);

    private static void AddLine(List<Segment> segments, Vec2 from, Vec2 to)
    {
        if (from.DistanceTo(to) > Tolerance.Eps)
        {
            segments.Add(new LineSeg(from, to));
        }
    }

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
