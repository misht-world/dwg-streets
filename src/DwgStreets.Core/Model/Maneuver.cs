using System;
using System.Collections.Generic;

namespace DwgStreets.Core.Model;

/// <summary>Манёвры полосы — ветви стрелки (любое сочетание — одна стрелка с общим стержнем).</summary>
[Flags]
public enum Maneuver
{
    None = 0,
    Straight = 1,
    Left = 2,
    Right = 4,
    SlightLeft = 8,
    SlightRight = 16,
    UTurn = 32,
}

/// <summary>
/// Манёвры, заданные на полосе вручную. Полоса — по стороне улицы и номеру от основной оси наружу (0 — у оси, это
/// левая полоса по ходу движения на обеих сторонах).
/// </summary>
public sealed record LaneManeuver(Side Side, int Index, Maneuver Kinds);

/// <summary>Подписи манёвров (палитра, сообщения).</summary>
public static class Maneuvers
{
    /// <summary>Все манёвры по порядку галочек в палитре.</summary>
    public static IReadOnlyList<Maneuver> All { get; } = new[] { Maneuver.Straight, Maneuver.Left, Maneuver.Right, Maneuver.SlightLeft, Maneuver.SlightRight, Maneuver.UTurn };

    public static string Label(Maneuver m) => m switch
    {
        Maneuver.Straight => "Прямо",
        Maneuver.Left => "Налево",
        Maneuver.Right => "Направо",
        Maneuver.SlightLeft => "Плавно ←",
        Maneuver.SlightRight => "Плавно →",
        Maneuver.UTurn => "Разворот",
        _ => m.ToString(),
    };

    /// <summary>Запись для JSON: имена через запятую (<c>"Straight,Left"</c>).</summary>
    public static string Write(Maneuver kinds) => kinds.ToString().Replace(" ", string.Empty);

    /// <summary>Разбор записи <see cref="Write"/>; неизвестные имена — <see cref="Serialization.JsonException"/>.</summary>
    public static Maneuver Parse(string text)
    {
        var result = Maneuver.None;
        foreach (var part in text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Enum.TryParse<Maneuver>(part.Trim(), ignoreCase: false, out var m) || !Enum.IsDefined(typeof(Maneuver), m))
            {
                throw new Serialization.JsonException($"неизвестный манёвр «{part.Trim()}»");
            }

            result |= m;
        }

        return result;
    }
}
