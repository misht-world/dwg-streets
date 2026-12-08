using System.Collections.Generic;
using SimpleRoad.Core.Geometry;

namespace SimpleRoad.Core.Model;

/// <summary>
/// Узел (перекрёсток в одном уровне): две и более дороги, оси которых пересекаются или примыкают в точке <see cref="Point"/>.
/// Ветви (направления от точки) вычисляются по геометрии осей при каждом перестроении: ось проходит через узел — две ветви,
/// начинается или заканчивается в нём — одна.
/// </summary>
public sealed record Junction
{
    public Junction(string id, Vec2 point, IReadOnlyList<string> roadIds, double cornerRadius)
    {
        Id = id;
        Point = point;
        RoadIds = roadIds;
        CornerRadius = cornerRadius;
    }

    public string Id { get; init; }

    /// <summary>Точка пересечения осей (приближённая: уточняется при перестроении, выбирает пересечение, если их несколько).</summary>
    public Vec2 Point { get; init; }

    /// <summary>Id дорог (<see cref="Street.Id"/>), сходящихся в узле.</summary>
    public IReadOnlyList<string> RoadIds { get; init; }

    /// <summary>Радиус сопряжения кромок проезжей части на углах, м (вводит пользователь, норм в коде нет).</summary>
    public double CornerRadius { get; init; }

    /// <summary>
    /// Радиусы отдельных углов. Ключ — <see cref="CornerKey"/> ветви, слева от которой угол
    /// (по ходу от узла наружу): «0+» — ветвь первой дороги в сторону роста пикета, «1-» — второй дороги к началу.
    /// </summary>
    public IReadOnlyDictionary<string, double> CornerRadii { get; init; } = new Dictionary<string, double>();

    /// <summary>Повороты трамвая (задаются вручную, пользователь 2026-12-07).</summary>
    public IReadOnlyList<TramTurn> TramTurns { get; init; } = System.Array.Empty<TramTurn>();

    /// <summary>
    /// Узел создан автоматически (оси пересеклись): следует за осями, исчезает, когда они расходятся. Созданный
    /// командой SR_JUNCTION — <c>false</c>, его автоматика не трогает.
    /// </summary>
    public bool IsAuto { get; init; }

    /// <summary>Handle вставки блока с геометрией узла.</summary>
    public string? OutputBlockHandle { get; init; }

    /// <summary>Ключ угла слева от ветви: номер дороги в <see cref="RoadIds"/> и направление ветви.</summary>
    public static string CornerKey(int roadIndex, int direction) => roadIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + (direction > 0 ? "+" : "-");

    /// <summary>Радиус угла слева от ветви.</summary>
    public double RadiusAt(string cornerKey) => CornerRadii.TryGetValue(cornerKey, out var r) ? r : CornerRadius;

    /// <summary>Узел с радиусом угла <paramref name="cornerKey"/>; равный общему — свой радиус угла снимается.</summary>
    public Junction WithCornerRadius(string cornerKey, double radius)
    {
        var radii = System.Linq.Enumerable.ToDictionary(CornerRadii, p => p.Key, p => p.Value);
        if (Geometry.Tolerance.AreEqual(radius, CornerRadius))
        {
            radii.Remove(cornerKey);
        }
        else
        {
            radii[cornerKey] = radius;
        }

        return this with { CornerRadii = radii };
    }

    /// <summary>Узел без поворота трамвая номер <paramref name="index"/>.</summary>
    public Junction WithoutTramTurn(int index) =>
        index < 0 || index >= TramTurns.Count ? this : this with { TramTurns = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(TramTurns, (_, i) => i != index)) };

    /// <summary>Узел с радиусом поворота трамвая <paramref name="index"/> (не меньше <see cref="TramTurn.MinRadius"/>).</summary>
    public Junction WithTramTurnRadius(int index, double radius)
    {
        if (index < 0 || index >= TramTurns.Count)
        {
            return this;
        }

        var turns = System.Linq.Enumerable.ToList(TramTurns);
        turns[index] = turns[index] with { Radius = System.Math.Max(TramTurn.MinRadius, radius) };
        return this with { TramTurns = turns };
    }

    public bool Equals(Junction? other) =>
        other is not null && Id == other.Id && Point == other.Point && CornerRadius.Equals(other.CornerRadius)
        && OutputBlockHandle == other.OutputBlockHandle && IsAuto == other.IsAuto
        && System.Linq.Enumerable.SequenceEqual(RoadIds, other.RoadIds)
        && System.Linq.Enumerable.SequenceEqual(TramTurns, other.TramTurns)
        && CornerRadii.Count == other.CornerRadii.Count
        && System.Linq.Enumerable.All(CornerRadii, p => other.CornerRadii.TryGetValue(p.Key, out var v) && v.Equals(p.Value));

    public override int GetHashCode() => (Id.GetHashCode() * 397) ^ Point.GetHashCode();
}
