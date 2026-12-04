using System;

namespace DwgStreets.Core.Geometry;

/// <summary>Прямолинейный отрезок.</summary>
public sealed class LineSeg : Segment
{
    public LineSeg(Vec2 start, Vec2 end)
    {
        var length = start.DistanceTo(end);
        if (length <= Tolerance.Eps)
        {
            throw new GeometryException($"Отрезок нулевой длины: {start} → {end}.");
        }

        Start = start;
        End = end;
        Length = length;
        Direction = (end - start) / length;
    }

    public override Vec2 Start { get; }

    public override Vec2 End { get; }

    public override double Length { get; }

    /// <summary>Единичный вектор направления.</summary>
    public Vec2 Direction { get; }

    public override BBox Bounds => BBox.Of(Start, End);

    public override Vec2 PointAt(double s) => Start + (Direction * s);

    public override Vec2 TangentAt(double s) => Direction;

    public override Segment Offset(double distance)
    {
        var shift = Direction.PerpLeft * distance;
        return new LineSeg(Start + shift, End + shift);
    }

    public override Segment Reversed() => new LineSeg(End, Start);

    public override Segment Sub(double from, double to) => new LineSeg(PointAt(from), PointAt(to));

    public override double ClosestParameter(Vec2 p)
    {
        var s = (p - Start).Dot(Direction);
        return Math.Max(0, Math.Min(Length, s));
    }

    public override string ToString() => $"Line {Start} → {End}";
}
