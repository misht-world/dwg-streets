using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleRoad.Core.Geometry;

/// <summary>Скругление излома пути дугой заданного радиуса (касательной к обоим элементам).</summary>
public static class Fillets
{
    /// <summary>Индекс стыка (элемент <c>joint</c> начинается в точке), ближайшего к <paramref name="point"/>, или −1, если дальше <paramref name="tolerance"/>.</summary>
    public static int JointAt(Path2 path, Vec2 point, double tolerance)
    {
        var best = -1;
        var bestDistance = tolerance;
        for (var i = 1; i < path.Segments.Count; i++)
        {
            var d = path.Segments[i].Start.DistanceTo(point);
            if (d <= bestDistance)
            {
                best = i;
                bestDistance = d;
            }
        }

        return best;
    }

    /// <summary>
    /// Путь со скруглённым стыком <paramref name="joint"/> (между элементами joint − 1 и joint); <c>null</c> — дуга
    /// не помещается в соседние элементы или излома нет.
    /// </summary>
    public static Path2? Round(Path2 path, int joint, double radius)
    {
        if (joint < 1 || joint >= path.Segments.Count || !(radius > Tolerance.Eps))
        {
            return null;
        }

        var a = path.Segments[joint - 1];
        var b = path.Segments[joint];
        var turn = a.EndTangent.Cross(b.StartTangent);
        if (Math.Abs(turn) < 1e-9)
        {
            return null;
        }

        // Центр — на пересечении эквидистант с внутренней стороны излома.
        var side = Math.Sign(turn);
        var offA = a.Offset(side * radius);
        var offB = b.Offset(side * radius);
        if (offA is null || offB is null)
        {
            return null;
        }

        var corner = a.End;
        var centers = Intersections.Of(offA, offB);
        if (centers.Count == 0)
        {
            return null;
        }

        var center = centers.OrderBy(c => c.DistanceTo(corner)).First();
        var ta = a.ClosestParameter(center);
        var tb = b.ClosestParameter(center);
        if (ta <= Tolerance.Eps || tb >= b.Length - Tolerance.Eps)
        {
            return null;
        }

        var pa = a.PointAt(ta);
        var pb = b.PointAt(tb);
        var mid = center + ((((pa + pb) * 0.5) - center).Normalized() * radius);
        if (ArcSeg.Through(pa, mid, pb) is not { } arc)
        {
            return null;
        }

        var segments = new List<Segment>(path.Segments.Count + 1);
        segments.AddRange(path.Segments.Take(joint - 1));
        segments.Add(a.Sub(0, ta));
        segments.Add(arc);
        segments.Add(b.Sub(tb, b.Length));
        segments.AddRange(path.Segments.Skip(joint + 1));
        return new Path2(segments);
    }
}
