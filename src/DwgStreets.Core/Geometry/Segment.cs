namespace DwgStreets.Core.Geometry;

/// <summary>
/// Элемент кривой: отрезок или дуга. Параметр <c>s</c> — расстояние вдоль элемента от начала, [0, Length].
/// Положительное смещение (offset) — влево по направлению движения.
/// </summary>
public abstract class Segment
{
    public abstract Vec2 Start { get; }

    public abstract Vec2 End { get; }

    public abstract double Length { get; }

    public abstract BBox Bounds { get; }

    public Vec2 StartTangent => TangentAt(0);

    public Vec2 EndTangent => TangentAt(Length);

    /// <summary>Точка на расстоянии <paramref name="s"/> от начала (за пределами [0, Length] — продолжение элемента).</summary>
    public abstract Vec2 PointAt(double s);

    /// <summary>Единичный касательный вектор по направлению движения.</summary>
    public abstract Vec2 TangentAt(double s);

    /// <summary>Единичная нормаль влево по направлению движения.</summary>
    public Vec2 LeftNormalAt(double s) => TangentAt(s).PerpLeft;

    /// <summary>
    /// Эквидистанта на расстоянии <paramref name="distance"/> (влево — плюс).
    /// Для дуги возвращает дугу; <c>null</c>, если радиус вырождается (≤ допуска или меньше нуля).
    /// </summary>
    public abstract Segment? Offset(double distance);

    public abstract Segment Reversed();

    /// <summary>Часть элемента между расстояниями <paramref name="from"/> &lt; <paramref name="to"/>.</summary>
    public abstract Segment Sub(double from, double to);

    /// <summary>Расстояние вдоль элемента до ближайшей к <paramref name="p"/> точки, [0, Length].</summary>
    public abstract double ClosestParameter(Vec2 p);

    /// <summary>
    /// Тот же элемент (та же прямая / окружность), продлённый или укороченный так, чтобы начинаться в <paramref name="start"/>.
    /// Точка должна лежать на продолжении элемента. Если элемент исчезает — <see cref="GeometryException"/>.
    /// </summary>
    public abstract Segment WithStart(Vec2 start);

    /// <summary>То же, что <see cref="WithStart"/>, для конца.</summary>
    public abstract Segment WithEnd(Vec2 end);

    /// <summary>Площадь между хордой и элементом (для дуги; знак — по направлению обхода). Для отрезка 0.</summary>
    internal abstract double BulgeArea { get; }
}
