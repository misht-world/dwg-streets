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
/// </summary>
public static class VariableOffset
{
    /// <summary>Шаг аппроксимации переменного смещения на дуге, м.</summary>
    public const double ArcStep = 5.0;

    /// <summary>
    /// Кривая смещения на участке оси [<paramref name="from"/>, <paramref name="to"/>] (расстояния от начала оси).
    /// <c>null</c> — участок пустой. Вырождение (радиус ≤ 0) — <see cref="GeometryException"/>.
    /// </summary>
    public static Path2? Build(Path2 axis, PiecewiseLinear offset, double from, double to)
    {
        from = Math.Max(0, from);
        to = Math.Min(axis.Length, to);
        if (to - from <= Tolerance.Eps)
        {
            return null;
        }

        var joints = Enumerable.Range(1, axis.Segments.Count - 1).Select(axis.SegmentStart);
        var xs = new[] { from, to }.Concat(offset.BreaksWithin(from, to))
            .Concat(joints.Where(j => j > from + Tolerance.Eps && j < to - Tolerance.Eps))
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
            var piece = Piece(axis.Segments[index], localA, localB, offset.Right(a), offset.Left(b));
            Append(result, piece, axis, a);
        }

        return result.Count == 0 ? null : new Path2(result).Simplified();
    }

    /// <summary>Кривая смещения по всей оси.</summary>
    public static Path2? Build(Path2 axis, PiecewiseLinear offset) => Build(axis, offset, 0, axis.Length);

    private static List<Segment> Piece(Segment seg, double a, double b, double oa, double ob)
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
            return new List<Segment> { new LineSeg(line.Start + (n * oa), line.End + (n * ob)) };
        }

        var arc = (ArcSeg)part;
        if (Math.Min(arc.Radius - (arc.Sign * oa), arc.Radius - (arc.Sign * ob)) <= Tolerance.Eps)
        {
            throw new GeometryException($"Смещение {Math.Max(Math.Abs(oa), Math.Abs(ob)):0.###} м не помещается в кривую ({arc}): эквидистанта вырождается.");
        }

        var steps = Math.Max(2, (int)Math.Ceiling(arc.Length / ArcStep));
        var result = new List<Segment>(steps);
        Vec2 At(double t) => arc.PointAt(arc.Length * t) + (arc.LeftNormalAt(arc.Length * t) * (oa + ((ob - oa) * t)));
        for (var i = 0; i < steps; i++)
        {
            var t0 = (double)i / steps;
            var t1 = (double)(i + 1) / steps;
            var p0 = i == 0 ? At(t0) : result[result.Count - 1].End;
            var pm = At((t0 + t1) / 2);
            var p1 = At(t1);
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
