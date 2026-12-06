using System;
using System.Collections.Generic;
using System.Globalization;

namespace DwgStreets.Core.Geometry;

/// <summary>
/// Подсказка у ручки при перетаскивании вершины оси элемента (SPEC v2 §3.1): длина участка вдоль основной оси,
/// изменение смещения, уклон 1:n и угол к основной оси — до соседних вершин.
/// </summary>
public static class TaperInfo
{
    /// <summary>Изменение смещения меньше этого — участок параллелен основной оси, м.</summary>
    public const double ParallelTolerance = 0.01;

    /// <summary>Участок от соседней вершины <paramref name="neighbor"/> до <paramref name="point"/> в координатах основной оси.</summary>
    public static (double Length, double Rise, double AngleDegrees) Between(Path2 main, Vec2 neighbor, Vec2 point)
    {
        var a = OffsetProfile.Project(main, neighbor);
        var b = OffsetProfile.Project(main, point, a.S);
        var length = Math.Abs(b.S - a.S);
        var rise = Math.Abs(b.Offset - a.Offset);
        var angle = Math.Atan2(rise, length) * 180 / Math.PI;
        return (length, rise, angle);
    }

    /// <summary>
    /// Подсказка у ручки оси въезда (поперечного элемента): длина от начала и угол к направлению основной оси
    /// (90° — перпендикулярно кромке).
    /// </summary>
    public static string CrossText(Path2 main, Vec2 start, Vec2 point)
    {
        var a = OffsetProfile.Project(main, start);
        var t = main.TangentAt(Math.Min(Math.Max(a.S, 0), main.Length));
        var v = point - start;
        var angle = Math.Atan2(Math.Abs(v.Cross(t)), v.Dot(t)) * 180 / Math.PI;
        return string.Format(CultureInfo.InvariantCulture, "въезд {0:0.0} м · {1:0.0}° к оси улицы", v.Length, angle);
    }

    /// <summary>Строки подсказки: «до предыдущей / следующей вершины»; соседа нет — <c>null</c>.</summary>
    public static IReadOnlyList<string> Text(Path2 main, Vec2? previous, Vec2 point, Vec2? next)
    {
        var lines = new List<string>();
        if (previous is { } p)
        {
            lines.Add("← " + Describe(Between(main, p, point)));
        }

        if (next is { } n)
        {
            lines.Add("→ " + Describe(Between(main, point, n)));
        }

        return lines;
    }

    private static string Describe((double Length, double Rise, double AngleDegrees) t) =>
        t.Rise < ParallelTolerance
            ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} м, параллельно оси", t.Length)
            : t.Length < ParallelTolerance
                ? string.Format(CultureInfo.InvariantCulture, "уступ {0:0.00} м", t.Rise)
                : string.Format(CultureInfo.InvariantCulture, "отгон {0:0.0} м на {1:0.00} м · 1:{2:0.#} · {3:0.0}°", t.Length, t.Rise, t.Length / t.Rise, t.AngleDegrees);
}
