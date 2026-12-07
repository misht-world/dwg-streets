using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleRoad.Core.Geometry;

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
/// Отгоны из списка <see cref="RoundedRamp"/> рисуются «дуга — прямая — дуга» заданного радиуса внутри отгона.
/// </summary>
public static class VariableOffset
{
    /// <summary>Шаг аппроксимации переменного смещения на дуге, м.</summary>
    public const double ArcStep = 5.0;

    /// <summary>
    /// Кривая смещения на участке оси [<paramref name="from"/>, <paramref name="to"/>] (расстояния от начала оси).
    /// <c>null</c> — участок пустой. Вырождение (радиус ≤ 0) — <see cref="GeometryException"/>.
    /// </summary>
    public static Path2? Build(
        Path2 axis,
        PiecewiseLinear offset,
        double from,
        double to,
        TransitionShape shape = TransitionShape.Linear,
        IReadOnlyList<RoundedRamp>? rounded = null)
    {
        from = Math.Max(0, from);
        to = Math.Min(axis.Length, to);
        if (to - from <= Tolerance.Eps)
        {
            return null;
        }

        var joints = Enumerable.Range(1, axis.Segments.Count - 1).Select(axis.SegmentStart);
        var ramps = Shaped(offset, from, to, shape, rounded);
        var xs = new[] { from, to }.Concat(offset.BreaksWithin(from, to))
            .Concat(joints.Where(j => j > from + Tolerance.Eps && j < to - Tolerance.Eps))
            .Concat(ramps.SelectMany(r => r.Breaks).Where(x => x > from + Tolerance.Eps && x < to - Tolerance.Eps)) // перегибы и точки касания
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
            var profile = ramps.FirstOrDefault(r => a >= r.A - Tolerance.Eps && b <= r.B + Tolerance.Eps)?.Profile;
            var piece = Piece(axis.Segments[index], localA, localB, offset.Right(a), offset.Left(b), profile is null ? null : t => profile(a + ((b - a) * t)));
            Append(result, piece, axis, a);
        }

        return result.Count == 0 ? null : new Path2(result).Simplified();
    }

    /// <summary>Кривая смещения по всей оси.</summary>
    public static Path2? Build(Path2 axis, PiecewiseLinear offset, TransitionShape shape = TransitionShape.Linear) => Build(axis, offset, 0, axis.Length, shape);

    /// <summary>Отгон с особой формой: профиль смещения на [A, B] и точки, где профиль меняет дугу/прямую.</summary>
    private sealed record ShapedRamp(double A, double B, Func<double, double> Profile, IReadOnlyList<double> Breaks);

    private static List<ShapedRamp> Shaped(PiecewiseLinear offset, double from, double to, TransitionShape shape, IReadOnlyList<RoundedRamp>? rounded)
    {
        var result = new List<ShapedRamp>();
        foreach (var r in rounded ?? Array.Empty<RoundedRamp>())
        {
            // Только целый линейный отгон: без изломов внутри и со сдвигом.
            var (a, b) = (r.From, r.To);
            bool IsBreak(double x) => offset.BreaksWithin(x - 1, x + 1).Any(y => Tolerance.AreEqual(x, y));
            if (b <= from + Tolerance.Eps || a >= to - Tolerance.Eps || offset.BreaksWithin(a, b).Any() || !IsBreak(a) || !IsBreak(b))
            {
                continue;
            }

            var (oa, ob) = (offset.Right(a), offset.Left(b));
            if (Math.Abs(ob - oa) > Tolerance.Eps && r.Radius > Tolerance.Eps)
            {
                var (profile, breaks) = ArcLineArc(a, b, oa, ob, r.Radius);
                result.Add(new ShapedRamp(a, b, profile, breaks));
            }
        }

        if (shape == TransitionShape.TwoArcs)
        {
            foreach (var (a, b) in Ramps(offset, from, to).Where(x => !result.Any(r => x.A < r.B - Tolerance.Eps && x.B > r.A + Tolerance.Eps)))
            {
                result.Add(new ShapedRamp(a, b, Profile(a, b, offset.Right(a), offset.Left(b)), new[] { (a + b) / 2 }));
            }
        }

        return result;
    }

    /// <summary>
    /// Профиль «дуга — прямая — дуга» радиуса <paramref name="radius"/> от (<paramref name="a"/>, <paramref name="oa"/>)
    /// до (<paramref name="b"/>, <paramref name="ob"/>), касательный к оси на концах. Если радиус не вписывается
    /// (больше <see cref="TwoArcsRadius"/>), — две дуги наибольшего вписывающегося радиуса.
    /// </summary>
    internal static (Func<double, double> Profile, IReadOnlyList<double> Breaks) ArcLineArc(double a, double b, double oa, double ob, double radius)
    {
        var length = b - a;
        var w = Math.Abs(ob - oa);
        var sign = Math.Sign(ob - oa);
        var max = TwoArcsRadius(length, w);
        if (radius >= max - Tolerance.Eps)
        {
            return (Profile(a, b, oa, ob), new[] { (a + b) / 2 });
        }

        // Угол прямой θ: (L/2)·sinθ + (R − w/2)·cosθ = R.
        var (p, q) = (length / 2, radius - (w / 2));
        var theta = Math.Asin(Math.Min(1, radius / Math.Sqrt((p * p) + (q * q)))) - Math.Atan2(q, p);
        var u1 = radius * Math.Sin(theta);
        var o1 = radius * (1 - Math.Cos(theta));
        var slope = Math.Tan(theta);
        double Sag(double x) => radius - Math.Sqrt(Math.Max(0, (radius * radius) - (x * x)));
        double Rounded(double x)
        {
            var u = Math.Max(0, Math.Min(length, x - a));
            var rise = u <= u1 ? Sag(u)
                : u >= length - u1 ? w - Sag(length - u)
                : o1 + (slope * (u - u1));
            return oa + (sign * rise);
        }

        return (Rounded, new[] { a + u1, b - u1 });
    }

    /// <summary>Наименьшая длина отгона со сдвигом <paramref name="rise"/>, в которую вписываются дуги радиуса <paramref name="radius"/>.</summary>
    public static double RequiredLength(double rise, double radius)
    {
        var w = Math.Abs(rise);
        return Math.Sqrt(Math.Max(0, (4 * w * radius) - (w * w)));
    }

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
                    // Кусок исчезает при обрезке — ниже ищется пересечение с более ранними кусками.
                }
            }

            if (CutLoop(result, piece))
            {
                return;
            }
        }

        result.Add(new LineSeg(prev.End, next.Start));
        result.AddRange(piece);
    }

    /// <summary>Сколько кусков назад и вперёд от излома ищется пересечение (петля внутреннего угла).</summary>
    private const int LoopSearch = 16;

    /// <summary>
    /// Внутренний угол излома, где кусок перед изломом короче выреза (профиль меняется у самого угла): эквидистанта
    /// пересекает себя раньше — петля срезается по ближайшему к излому пересечению. Нет пересечения — <c>false</c>.
    /// </summary>
    private static bool CutLoop(List<Segment> result, List<Segment> piece)
    {
        for (var depth = 0; depth < LoopSearch; depth++)
        {
            for (var j = 0; j <= depth && j < piece.Count; j++)
            {
                var i = result.Count - 1 - (depth - j);
                if (i < 0)
                {
                    continue;
                }

                foreach (var x in Intersections.Of(result[i], piece[j]))
                {
                    if (x.AlmostEquals(result[i].Start) && i == 0)
                    {
                        continue;
                    }

                    try
                    {
                        var head = x.AlmostEquals(result[i].Start) ? null : result[i].WithEnd(x);
                        var tail = x.AlmostEquals(piece[j].End) ? null : piece[j].WithStart(x);
                        result.RemoveRange(i, result.Count - i);
                        if (head is not null)
                        {
                            result.Add(head);
                        }

                        if (tail is not null)
                        {
                            result.Add(tail);
                        }

                        result.AddRange(piece.Skip(j + 1));
                        return true;
                    }
                    catch (GeometryException)
                    {
                        // Пересечение на самом конце куска — следующее.
                    }
                }
            }
        }

        return false;
    }
}
