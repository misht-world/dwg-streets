using System;
using System.Collections.Generic;
using SimpleRoad.Core.Geometry;

namespace SimpleRoad.Core.Generation;

/// <summary>
/// Размеры разметки переходов, м (data/presets.json → markings). Зебра — по образцу «6 Схема конструктивных
/// решений» (полосы 0,4 с шагом 1,0); чёрточки велопереезда — предложение (2026-12-07), не сверено.
/// </summary>
public sealed record MarkingStyle(double ZebraStripe, double ZebraStep, double BikeDashLength, double BikeDashWidth, double BikeDashStep)
{
    public static MarkingStyle Default { get; } = new(0.4, 1.0, 0.5, 0.5, 1.0);

    /// <summary>
    /// Стрелка манёвра: длина от хвоста до острия прямой ветви, м (5 м — предложение 2026-12-07; короче на треть —
    /// пользователь 2026-12-08; не сверено с нормами).
    /// </summary>
    public double ArrowLength { get; init; } = 3.3;

    /// <summary>Стрелка: ширина стержня, м.</summary>
    public double ArrowStem { get; init; } = 0.3;

    /// <summary>Стрелка: длина наконечника, м.</summary>
    public double ArrowHeadLength { get; init; } = 0.7;

    /// <summary>Стрелка: ширина основания наконечника, м.</summary>
    public double ArrowHeadWidth { get; init; } = 1.0;

    /// <summary>
    /// Стрелка на велодорожке — та же форма в этом масштабе (пользователь, 2026-12-07: «в половину»; длина 1,65 м,
    /// наконечник 0,35 × 0,5 м).
    /// </summary>
    public double BikeArrowScale { get; init; } = 0.5;

    /// <summary>Буква «А» полосы ОТ: высота вдоль полосы, м (пользователь, 2026-12-07).</summary>
    public double BusLetterHeight { get; init; } = 5.0;

    /// <summary>Буква «А»: ширина поперёк полосы, м (предложение, не сверено).</summary>
    public double BusLetterWidth { get; init; } = 1.6;

    /// <summary>Буква «А»: отступ от начала участка полосы и от зоны перекрёстка до буквы, м (предложение).</summary>
    public double BusLetterGap { get; init; } = 5.0;
}

/// <summary>Разметка переходов: полосы зебры и чёрточки велопереезда (линии с шириной).</summary>
public static class Markings
{
    /// <summary>
    /// Зебра на участке оси перехода от <paramref name="p"/> до <paramref name="q"/> (проезжая часть или велодорожка):
    /// полосы вдоль <paramref name="along"/> (направление улицы) длиной <paramref name="length"/>, повторяются поперёк
    /// с шагом; целое число полос, узор — посередине участка.
    /// </summary>
    public static List<LineSeg> Zebra(Vec2 p, Vec2 q, Vec2 along, double length, MarkingStyle style)
    {
        var result = new List<LineSeg>();
        var across = along.PerpLeft;
        var w = (q - p).Dot(across);
        if (w < 0)
        {
            (across, w) = (-across, -w);
        }

        foreach (var o in Centred(w, style.ZebraStripe, style.ZebraStep))
        {
            var c = p + ((q - p) * (o / w));
            result.Add(new LineSeg(c - (along * (length / 2)), c + (along * (length / 2))));
        }

        return result;
    }

    /// <summary>
    /// Чёрточки велопереезда на участке оси от <paramref name="p"/> до <paramref name="q"/>: вдоль обеих кромок полосы
    /// шириной <paramref name="width"/> (вплотную к кромке, внутри), середина свободна.
    /// </summary>
    public static List<LineSeg> BikeDashes(Vec2 p, Vec2 q, double width, MarkingStyle style)
    {
        var result = new List<LineSeg>();
        var length = p.DistanceTo(q);
        if (length <= Tolerance.Eps || width < 2 * style.BikeDashWidth)
        {
            return result;
        }

        var dir = (q - p) / length;
        foreach (var k in new[] { 1.0, -1.0 })
        {
            var shift = dir.PerpLeft * (k * ((width / 2) - (style.BikeDashWidth / 2)));
            foreach (var o in Centred(length, style.BikeDashLength, style.BikeDashStep))
            {
                var c = p + (dir * o) + shift;
                result.Add(new LineSeg(c - (dir * (style.BikeDashLength / 2)), c + (dir * (style.BikeDashLength / 2))));
            }
        }

        return result;
    }

    /// <summary>Центры элементов размера <paramref name="size"/> с шагом <paramref name="step"/> на отрезке <paramref name="room"/>: целое число, посередине.</summary>
    private static IEnumerable<double> Centred(double room, double size, double step)
    {
        if (room < size - Tolerance.Eps || step <= Tolerance.Eps)
        {
            yield break;
        }

        var count = (int)Math.Floor(((room - size) / step) + 1e-9) + 1;
        var first = ((room - (((count - 1) * step) + size)) / 2) + (size / 2);
        for (var i = 0; i < count; i++)
        {
            yield return first + (i * step);
        }
    }
}
