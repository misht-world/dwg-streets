using System;
using System.Collections.Generic;

namespace DwgStreets.Core.Geometry;

/// <summary>Пересечения бесконечных прямых, окружностей и ограниченных элементов.</summary>
public static class Intersections
{
    /// <summary>Пересечение прямых (точка + направление). <c>null</c> — прямые параллельны.</summary>
    public static Vec2? LineLine(Vec2 p1, Vec2 d1, Vec2 p2, Vec2 d2)
    {
        var u1 = d1.Normalized();
        var u2 = d2.Normalized();
        var denom = u1.Cross(u2);
        if (Math.Abs(denom) < 1e-12)
        {
            return null;
        }

        var t = (p2 - p1).Cross(u2) / denom;
        return p1 + (u1 * t);
    }

    /// <summary>Пересечение прямой с окружностью: 0, 1 (касание в пределах допуска) или 2 точки.</summary>
    public static IReadOnlyList<Vec2> LineCircle(Vec2 p, Vec2 d, Vec2 center, double radius)
    {
        var u = d.Normalized();
        var foot = p + (u * (center - p).Dot(u));
        var dist = foot.DistanceTo(center);
        if (dist > radius + Tolerance.Eps)
        {
            return Array.Empty<Vec2>();
        }

        if (dist >= radius - Tolerance.Eps && Math.Abs(radius - dist) <= Tolerance.Eps)
        {
            return new[] { foot };
        }

        var half = Math.Sqrt((radius * radius) - (dist * dist));
        return new[] { foot - (u * half), foot + (u * half) };
    }

    /// <summary>Пересечение двух окружностей: 0, 1 (касание) или 2 точки. Концентрические — пусто.</summary>
    public static IReadOnlyList<Vec2> CircleCircle(Vec2 c1, double r1, Vec2 c2, double r2)
    {
        var v = c2 - c1;
        var d = v.Length;
        if (d <= Tolerance.Eps || d > r1 + r2 + Tolerance.Eps || d < Math.Abs(r1 - r2) - Tolerance.Eps)
        {
            return Array.Empty<Vec2>();
        }

        var u = v / d;
        var a = ((r1 * r1) - (r2 * r2) + (d * d)) / (2 * d);
        var h2 = (r1 * r1) - (a * a);
        var basePoint = c1 + (u * a);
        if (h2 <= 0 || Math.Sqrt(h2) <= Tolerance.Eps)
        {
            return new[] { basePoint };
        }

        var h = Math.Sqrt(h2);
        return new[] { basePoint + (u.PerpLeft * h), basePoint - (u.PerpLeft * h) };
    }

    /// <summary>Точки пересечения двух ограниченных элементов (лежащие на обоих в пределах допуска).</summary>
    public static IReadOnlyList<Vec2> Of(Segment a, Segment b)
    {
        IEnumerable<Vec2> candidates = (a, b) switch
        {
            (LineSeg la, LineSeg lb) => LineLine(la.Start, la.Direction, lb.Start, lb.Direction) is { } p ? new[] { p } : Array.Empty<Vec2>(),
            (LineSeg la, ArcSeg ab) => LineCircle(la.Start, la.Direction, ab.Center, ab.Radius),
            (ArcSeg aa, LineSeg lb) => LineCircle(lb.Start, lb.Direction, aa.Center, aa.Radius),
            (ArcSeg aa, ArcSeg ab) => CircleCircle(aa.Center, aa.Radius, ab.Center, ab.Radius),
            _ => throw new NotSupportedException($"Пересечение {a.GetType().Name} и {b.GetType().Name} не поддерживается."),
        };

        var result = new List<Vec2>();
        foreach (var p in candidates)
        {
            if (IsOn(a, p) && IsOn(b, p))
            {
                result.Add(p);
            }
        }

        return result;
    }

    private static bool IsOn(Segment seg, Vec2 p) => seg.PointAt(seg.ClosestParameter(p)).AlmostEquals(p);
}
