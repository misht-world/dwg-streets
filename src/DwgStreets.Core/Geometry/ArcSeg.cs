using System;
using System.Globalization;

namespace DwgStreets.Core.Geometry;

/// <summary>
/// Дуга окружности. <see cref="Sweep"/> — знаковый центральный угол: &gt; 0 — против часовой (CCW), &lt; 0 — по часовой.
/// </summary>
public sealed class ArcSeg : Segment
{
    public ArcSeg(Vec2 center, double radius, double startAngle, double sweep)
    {
        if (radius <= Tolerance.Eps)
        {
            throw new GeometryException($"Радиус дуги должен быть больше допуска, получено {radius}.");
        }

        if (Math.Abs(sweep) > Angles.TwoPi + 1e-12)
        {
            throw new GeometryException("Центральный угол дуги больше 2π.");
        }

        if (radius * Math.Abs(sweep) <= Tolerance.Eps)
        {
            throw new GeometryException("Дуга нулевой длины.");
        }

        Center = center;
        Radius = radius;
        StartAngle = Angles.Normalize(startAngle);
        Sweep = sweep;
    }

    public Vec2 Center { get; }

    public double Radius { get; }

    /// <summary>Угол начальной точки от центра, [0, 2π).</summary>
    public double StartAngle { get; }

    public double Sweep { get; }

    public bool IsCcw => Sweep > 0;

    /// <summary>+1 для дуги против часовой, −1 — по часовой.</summary>
    public int Sign => Sweep > 0 ? 1 : -1;

    public double EndAngle => StartAngle + Sweep;

    /// <summary>Bulge в терминах полилинии AutoCAD: tan(Sweep / 4).</summary>
    public double Bulge => Math.Tan(Sweep / 4);

    public override Vec2 Start => Center + (Vec2.FromAngle(StartAngle) * Radius);

    public override Vec2 End => Center + (Vec2.FromAngle(EndAngle) * Radius);

    public override double Length => Radius * Math.Abs(Sweep);

    public override BBox Bounds
    {
        get
        {
            var box = BBox.Of(Start, End);
            for (var k = 0; k < 4; k++)
            {
                var a = k * Math.PI / 2;
                if (ContainsAngle(a))
                {
                    box = box.Include(Center + (Vec2.FromAngle(a) * Radius));
                }
            }

            return box;
        }
    }

    /// <summary>
    /// Дуга полилинии от <paramref name="start"/> до <paramref name="end"/> с заданным bulge (≠ 0).
    /// </summary>
    public static ArcSeg FromBulge(Vec2 start, Vec2 end, double bulge)
    {
        if (Math.Abs(bulge) < 1e-12)
        {
            throw new GeometryException("Bulge = 0 — это отрезок, а не дуга.");
        }

        var chord = end - start;
        var length = chord.Length;
        if (length <= Tolerance.Eps)
        {
            throw new GeometryException($"Дуга с совпадающими концами: {start}.");
        }

        var sweep = 4 * Math.Atan(bulge);
        var mid = (start + end) / 2;

        // Расстояние от середины хорды до центра вдоль левой нормали: (L/2)·cot(θ/2) = (L/2)·(1 − b²)/(2b).
        var h = length / 2 * (1 - (bulge * bulge)) / (2 * bulge);
        var center = mid + ((chord / length).PerpLeft * h);
        var radius = center.DistanceTo(start);
        return new ArcSeg(center, radius, (start - center).Angle, sweep);
    }

    /// <summary>Дуга от <paramref name="start"/> через <paramref name="middle"/> к <paramref name="end"/>; <c>null</c>, если точки на одной прямой.</summary>
    public static ArcSeg? Through(Vec2 start, Vec2 middle, Vec2 end)
    {
        var cross = (middle - start).Cross(end - middle);
        var chord = start.DistanceTo(end);
        if (chord <= Tolerance.Eps || Math.Abs(cross) <= 1e-9 * chord * chord)
        {
            return null;
        }

        // Центр — пересечение серединных перпендикуляров.
        var m1 = (start + middle) / 2;
        var m2 = (middle + end) / 2;
        if (Intersections.LineLine(m1, (middle - start).PerpLeft, m2, (end - middle).PerpLeft) is not { } center)
        {
            return null;
        }

        var radius = center.DistanceTo(start);
        var a0 = (start - center).Angle;
        var a1 = (end - center).Angle;
        var sweep = cross > 0 ? Angles.Normalize(a1 - a0) : -Angles.Normalize(a0 - a1);
        return new ArcSeg(center, radius, a0, sweep);
    }

    /// <summary>Угол точки на расстоянии <paramref name="s"/> от начала.</summary>
    public double AngleAt(double s) => StartAngle + (Sign * s / Radius);

    public override Vec2 PointAt(double s) => Center + (Vec2.FromAngle(AngleAt(s)) * Radius);

    public override Vec2 TangentAt(double s) => Vec2.FromAngle(AngleAt(s)).PerpLeft * Sign;

    public override Segment? Offset(double distance)
    {
        // Для дуги против часовой левая сторона — к центру, радиус уменьшается.
        var radius = Radius - (Sign * distance);
        return radius <= Tolerance.Eps ? null : new ArcSeg(Center, radius, StartAngle, Sweep);
    }

    public override Segment Reversed() => new ArcSeg(Center, Radius, EndAngle, -Sweep);

    public override Segment Sub(double from, double to) =>
        new ArcSeg(Center, Radius, AngleAt(from), Sign * (to - from) / Radius);

    public override double ClosestParameter(Vec2 p)
    {
        var v = p - Center;
        if (v.Length <= Tolerance.Eps)
        {
            return 0;
        }

        var delta = AngleFromStart(v.Angle);
        if (delta <= Math.Abs(Sweep))
        {
            return delta * Radius;
        }

        return p.DistanceTo(Start) <= p.DistanceTo(End) ? 0 : Length;
    }

    public override Segment WithStart(Vec2 start)
    {
        var delta = Angles.NormalizeSigned((start - Center).Angle - StartAngle);
        return Resized(StartAngle + delta, Sweep - delta);
    }

    public override Segment WithEnd(Vec2 end)
    {
        var delta = Angles.NormalizeSigned((end - Center).Angle - EndAngle);
        return Resized(StartAngle, Sweep + delta);
    }

    /// <summary>Площадь сегмента круга между хордой и дугой: R²(θ − sin θ)/2 со знаком θ.</summary>
    internal override double BulgeArea => Radius * Radius * (Sweep - Math.Sin(Sweep)) / 2;

    /// <summary>Лежит ли направление <paramref name="angle"/> (от центра) в пределах дуги.</summary>
    public bool ContainsAngle(double angle) => AngleFromStart(angle) * Radius <= Length + Tolerance.Eps;

    public override string ToString() =>
        string.Format(CultureInfo.InvariantCulture, "Arc C={0} R={1:0.######} a0={2:0.######} sweep={3:0.######}", Center, Radius, StartAngle, Sweep);

    private ArcSeg Resized(double startAngle, double sweep)
    {
        if (Math.Sign(sweep) != Sign || Radius * Math.Abs(sweep) <= Tolerance.Eps)
        {
            throw new GeometryException($"Дуга {this} исчезает при обрезке.");
        }

        return new ArcSeg(Center, Radius, startAngle, sweep);
    }

    /// <summary>Угол от начала дуги по направлению её обхода, [0, 2π).</summary>
    private double AngleFromStart(double angle) =>
        Sign > 0 ? Angles.Normalize(angle - StartAngle) : Angles.Normalize(StartAngle - angle);
}
