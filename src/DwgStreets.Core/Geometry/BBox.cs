using System;

namespace DwgStreets.Core.Geometry;

/// <summary>Габаритный прямоугольник, выровненный по осям.</summary>
public readonly record struct BBox(double MinX, double MinY, double MaxX, double MaxY)
{
    /// <summary>Пустой габарит: объединение с ним даёт второй операнд.</summary>
    public static readonly BBox Empty = new(double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);

    public bool IsEmpty => MinX > MaxX || MinY > MaxY;

    public double Width => IsEmpty ? 0 : MaxX - MinX;

    public double Height => IsEmpty ? 0 : MaxY - MinY;

    public static BBox Of(Vec2 a, Vec2 b) => Empty.Include(a).Include(b);

    public BBox Include(Vec2 p) =>
        new(Math.Min(MinX, p.X), Math.Min(MinY, p.Y), Math.Max(MaxX, p.X), Math.Max(MaxY, p.Y));

    public BBox Union(BBox other) =>
        other.IsEmpty ? this
        : IsEmpty ? other
        : new(Math.Min(MinX, other.MinX), Math.Min(MinY, other.MinY), Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY));

    public BBox Expand(double d) => IsEmpty ? this : new(MinX - d, MinY - d, MaxX + d, MaxY + d);
}
