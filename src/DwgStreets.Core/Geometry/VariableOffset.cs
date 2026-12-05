using System;
using System.Collections.Generic;
using System.Linq;

namespace DwgStreets.Core.Geometry;

/// <summary>
/// Эквидистанта оси с переменным смещением (отгоны, карманы, уширения).
/// Смещение — кусочно-линейная функция расстояния вдоль оси (влево — плюс).
/// <list type="bullet">
/// <item>постоянное смещение — точная эквидистанта (дуги остаются дугами);</item>
/// <item>линейное смещение вдоль прямой — отрезок;</item>
/// <item>линейное смещение вдоль дуги — цепочка дуг через три точки с шагом <see cref="ArcStep"/>;</item>
/// <item>изломы оси — продление/обрезка до пересечения, как у <see cref="Path2.Offset"/>;</item>
/// <item>скачок смещения — поперечный отрезок.</item>
/// </list>
/// С формой <see cref="TransitionShape.TwoArcs"/> линейный участок смещения рисуется S-кривой из двух сопряжённых дуг
/// (касательной к оси на обоих концах): на прямой — точно двумя дугами, на кривой оси — цепочкой дуг.
/// </summary>
public static class VariableOffset
{
    /// <summary>Шаг аппроксимации переменного смещения на дуге, м.</summary>
    public const double ArcStep = 5.0;

    /// <summary>
    /// Кривая смещения на участке оси [<paramref name="from"/>, <paramref name="to"/>] (расстояния от начала оси).
    /// <c>null</c> — участок пустой. Вырождение (радиус ≤ 0) — <see cref="GeometryException"/>.
    /// </summary>
    public static Path2? Build(Path2 axis, PiecewiseLinear offset, double from, double to, TransitionShape shape = TransitionShape.Linear)
    {
        from = Math.Max(0, from);
        to = Math.Min(axis.Length, to);
        if (to - from <= Tolerance.Eps)
        {
            return null;
        }

        var joints = Enumerable.Range(1, axis.Segments.Count - 1).Select(axis.SegmentStart);
        var ramps = shape == TransitionShape.TwoArcs ? Ramps(offset, from, to) : new List<(double A, double B)>();
        var xs = new[] { from, to }.Concat(offset.BreaksWithin(from, to))
            .Concat(joints.Where(j => j > from + Tolerance.Eps && j < to - Tolerance.Eps))
            .Concat(ramps.Select(r => (r.A + r.B) / 2)) // перегибы S-кривых
            .OrderBy(x => x).ToList();

        var result = new List<Segment>();
        for (var k = 1; k < xs.Count; k++)
        {
            var (a, b) = (xs[k - 1], xs[k]);
            if (b - a <= Tolerance.Eps)
            {
                continue;
            }

            var (index, localA) = axis.Locate(a + (Tolerance.Eps / 2));
            localA = a - axis.SegmentStart(index);
            var localB = Math.Min(axis.Segments[index].Length, b - axis.SegmentStart(index));
            var ramp = ramps.FirstOrDefault(r => a >= r.A - Tolerance.Eps && b <= r.B + Tolerance.Eps);
            var profile = ramp.B - ramp.A > Tolerance.Eps
                ? Profile(ramp.A, ramp.B, offset.Right(ramp.A), offset.Left(ramp.B))
                : null;
            var piece = Piece(axis.Segments[index], localA, localB, offset.Right(a), offset.Left(b), profile is null ? null : t => profile(a + ((b - a) * t)));
            Append(result, piece, axis, a);
        }

        return result.Count == 0 ? null : new Path2(result).Simplified();
    }

    /// <summary>Кривая смещения по всей оси.</summary>
    public static Path2? Build(Path2 axis, PiecewiseLinear offset, TransitionShape shape = TransitionShape.Linear) => Build(axis, offset, 0, axis.Length, shape);

    /// <summary>
    /// Участки линейного изменения смещения (между изломами функции) — отгоны, которые рисуются S-кривой.
    /// Короткий отгон (длина меньше двойного изменения смещения) остаётся прямым: S-кривая загнулась бы назад.
    /// </summary>
    private static List<(double A, double B)> Ramps(PiecewiseLinear offset, double from, double to)
    {
        var xs = new[] { from, to }.Concat(offset.BreaksWithin(from, to)).Distinct().OrderBy(x => x).ToList();
        var ramps = new List<(double A, double B)>();
        for (var k = 1; k < xs.Count; k++)
        {
            var (a, b) = (xs[k - 1], xs[k]);
            var rise = Math.Abs(offset.Left(b) - offset.Right(a));
            if (b - a > Tolerance.Eps && rise > Tolerance.Eps && b - a >= 2 * rise)
            {
                ramps.Add((a, b));
            }
        }

        return ramps;
    }

    /// <summary>
    /// Смещение на S-кривой «два радиуса» от (<paramref name="a"/>, <paramref name="oa"/>) до (<paramref name="b"/>, <paramref name="ob"/>):
    /// две дуги радиуса R = (L² + w²) / 4w, касательные к оси на концах, перегиб посередине.
    /// </summary>
    internal static Func<double, double> Profile(double a, double b, double oa, double ob)
    {
        var length = b - a;
        var rise = ob - oa;
        var w = Math.Abs(rise);
        var sign = Math.Sign(rise);
        var radius = ((length * length) + (w * w)) / (4 * w);
        double Sag(double x) => radius - Math.Sqrt(Math.Max(0, (radius * radius) - (x * x)));
        return x =>
        {
            var u = Math.Max(0, Math.Min(length, x - a));
            return u <= length / 2 ? oa + (sign * Sag(u)) : ob - (sign * Sag(length - u));
        };
    }

    /// <summary>Радиус дуг S-кривой отгона длиной <paramref name="length"/> со сдвигом <paramref name="rise"/>.</summary>
    public static double TwoArcsRadius(double length, double rise) => ((length * length) + (rise * rise)) / (4 * Math.Abs(rise));

    private static List<Segment> Piece(Segment seg, double a, double b, double oa, double ob, Func<double, double>? profile)
    {
        if (a < Tolerance.Eps && Tolerance.AreEqual(b, seg.Length))
        {
            a = 0;
            b = seg.Length;
        }

        var part = a == 0 && b == seg.Length ? seg : seg.Sub(a, b);
        if (Tolerance.AreEqual(oa, ob))
        {
            var offset = part.Offset(oa)
                ?? throw new GeometryException($"Смещение {oa:0.###} м не помещается в кривую ({part}): эквидистанта вырождается.");
            return new List<Segment> { offset };
        }

        if (part is LineSeg line)
        {
            var n = line.Direction.PerpLeft;
            if (profile is null)
            {
                return new List<Segment> { new LineSeg(line.Start + (n * oa), line.End + (n * ob)) };
            }

            // Кусок лежит на одной дуге S-кривой (перегиб — точка деления), дуга через три точки точная.
            Vec2 OnLine(double t) => line.PointAt(line.Length * t) + (n * profile(t));
            return Arcs(OnLine, new[] { 0.0, 1.0 });
        }

        var arc = (ArcSeg)part;
        if (Math.Min(arc.Radius - (arc.Sign * oa), arc.Radius - (arc.Sign * ob)) <= Tolerance.Eps)
        {
            throw new GeometryException($"Смещение {Math.Max(Math.Abs(oa), Math.Abs(ob)):0.###} м не помещается в кривую ({arc}): эквидистанта вырождается.");
        }

        // S-кривая на дуге — мельче шаг: кривизна профиля добавляется к кривизне оси.
        var step = profile is null ? ArcStep : ArcStep / 2;
        var steps = Math.Max(profile is null ? 2 : 4, (int)Math.Ceiling(arc.Length / step));
        Vec2 At(double t) => arc.PointAt(arc.Length * t) + (arc.LeftNormalAt(arc.Length * t) * (profile?.Invoke(t) ?? (oa + ((ob - oa) * t))));
        return Arcs(At, Enumerable.Range(0, steps + 1).Select(i => (double)i / steps).ToList());
    }

    private static List<Segment> Arcs(Func<double, Vec2> at, IReadOnlyList<double> ts)
    {
        var result = new List<Segment>(ts.Count);
        for (var i = 1; i < ts.Count; i++)
        {
            var (t0, t1) = (ts[i - 1], ts[i]);
            var p0 = result.Count == 0 ? at(t0) : result[result.Count - 1].End;
            var pm = at((t0 + t1) / 2);
            var p1 = at(t1);
            result.Add(ArcSeg.Through(p0, pm, p1) ?? (Segment)new LineSeg(p0, p1));
        }

        return result;
    }

    /// <summary>Добавляет кусок: стыкует с предыдущим (совпадение, излом оси или скачок смещения).</summary>
    private static void Append(List<Segment> result, List<Segment> piece, Path2 axis, double at)
    {
        if (result.Count == 0)
        {
            result.AddRange(piece);
            return;
        }

        var prev = result[result.Count - 1];
        var next = piece[0];
        if (prev.End.AlmostEquals(next.Start))
        {
            result.AddRange(piece);
            return;
        }

        // Излом оси: продлеваем/обрезаем до пересечения.
        var (index, _) = axis.Locate(at + (Tolerance.Eps / 2));
        var isJoint = index > 0 && Tolerance.AreEqual(axis.SegmentStart(index), at);
        if (isJoint && !axis.IsSmoothAt(index))
        {
            var corner = axis.Segments[index].Start;
            var distance = Math.Max(prev.End.DistanceTo(corner), next.Start.DistanceTo(corner));
            if (Path2.JoinPoint(prev, next, corner, distance) is { } x)
            {
                try
                {
                    var trimmedPrev = prev.WithEnd(x);
                    var trimmedNext = next.WithStart(x);
                    result[result.Count - 1] = trimmedPrev;
                    result.Add(trimmedNext);
                    result.AddRange(piece.Skip(1));
                    return;
                }
                catch (GeometryException)
                {
                    // Элемент исчезает при обрезке — замыкаем отрезком.
                }
            }
        }

        result.Add(new LineSeg(prev.End, next.Start));
        result.AddRange(piece);
    }
}
