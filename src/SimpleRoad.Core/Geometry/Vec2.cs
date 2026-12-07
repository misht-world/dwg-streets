using System;
using System.Globalization;

namespace SimpleRoad.Core.Geometry;

/// <summary>Точка или вектор на плоскости, координаты в метрах.</summary>
public readonly record struct Vec2(double X, double Y)
{
    public static readonly Vec2 Zero = new(0, 0);

    public double Length => Math.Sqrt((X * X) + (Y * Y));

    public double LengthSquared => (X * X) + (Y * Y);

    /// <summary>Угол вектора от оси X, (-π, π].</summary>
    public double Angle => Math.Atan2(Y, X);

    /// <summary>Вектор, повёрнутый на 90° против часовой (нормаль «влево» для направления движения).</summary>
    public Vec2 PerpLeft => new(-Y, X);

    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);

    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);

    public static Vec2 operator -(Vec2 a) => new(-a.X, -a.Y);

    public static Vec2 operator *(Vec2 a, double k) => new(a.X * k, a.Y * k);

    public static Vec2 operator *(double k, Vec2 a) => new(a.X * k, a.Y * k);

    public static Vec2 operator /(Vec2 a, double k) => new(a.X / k, a.Y / k);

    public static Vec2 FromAngle(double angle) => new(Math.Cos(angle), Math.Sin(angle));

    public double Dot(Vec2 other) => (X * other.X) + (Y * other.Y);

    /// <summary>Z-компонента векторного произведения: &gt; 0, если <paramref name="other"/> левее.</summary>
    public double Cross(Vec2 other) => (X * other.Y) - (Y * other.X);

    public double DistanceTo(Vec2 other) => (other - this).Length;

    public Vec2 Normalized()
    {
        var length = Length;
        if (length <= Tolerance.Eps)
        {
            throw new GeometryException("Нельзя нормировать вектор нулевой длины.");
        }

        return this / length;
    }

    public bool AlmostEquals(Vec2 other, double tolerance = Tolerance.Eps) => DistanceTo(other) <= tolerance;

    public override string ToString() =>
        string.Format(CultureInfo.InvariantCulture, "({0:0.######}, {1:0.######})", X, Y);
}
