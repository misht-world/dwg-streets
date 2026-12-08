using System;
using System.Collections.Generic;

namespace SimpleRoad.Core.Model;

/// <summary>
/// Улица (SPEC v2 §2.1): основная ось (полилиния в чертеже), шаблон поперечника и элементы на своих осях.
/// Хранится в DWG в виде JSON (см. <see cref="Serialization.StreetSerializer"/>).
/// <para>
/// Из шаблона берётся основная часть поперечника — всё от оси до крайней проезжей части каждой стороны
/// (<see cref="StreetTemplates.CoreOf"/>); что снаружи — элементы <see cref="Elements"/> со своими осями, газоны между
/// ними вычисляются (<see cref="Generation.GapFill"/>).
/// </para>
/// </summary>
public sealed record Street
{
    public Street(string id, string name, RoadTemplate template)
    {
        Id = id;
        Name = name;
        Template = template;
    }

    public string Id { get; init; }

    public string Name { get; init; }

    /// <summary>Категория улицы из norms.json (этап 6).</summary>
    public string? CategoryId { get; init; }

    /// <summary>Handle основной оси; по нему распознаётся копия оси (COPY).</summary>
    public string? AxisHandle { get; init; }

    /// <summary>Шаблон поперечника (копия в чертеже, не ссылка на библиотеку).</summary>
    public RoadTemplate Template { get; init; }

    /// <summary>Элементы со своими осями: тротуары, велодорожки…</summary>
    public IReadOnlyList<StreetElement> Elements { get; init; } = Array.Empty<StreetElement>();

    /// <summary>Handle вставки блока со сгенерированной геометрией.</summary>
    public string? OutputBlockHandle { get; init; }

    /// <summary>
    /// Проезд (шаблон из раздела библиотеки «Проезды», пользователь 2026-12-07): конец его оси внутри другой улицы —
    /// примыкание (как въезд), а не узел.
    /// </summary>
    public bool IsPassage { get; init; }

    /// <summary>Радиус закруглений примыкания проезда, м — один на всё примыкание (SPEC §4: как у въезда, 6 м).</summary>
    public double JoinRadius { get; init; } = DefaultJoinRadius;

    /// <summary>Радиус примыкания по умолчанию, м (SPEC §4, въезд: R = 6 м).</summary>
    public const double DefaultJoinRadius = 6;

    /// <summary>
    /// Улицы, связанные с этой примыканием при последнем перестроении (у проезда — улицы, у улицы — проезды). Само
    /// примыкание вычисляется по геометрии; список нужен, чтобы после переноса или стирания перестроить и прежнего соседа.
    /// </summary>
    public IReadOnlyList<string> Joined { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Зоны перекрёстков на оси при последнем перестроении (<see cref="JunctionZone.Of"/>): обход остановки рядом с узлом
    /// идёт до узла без изгиба (пользователь, 2026-12-08).
    /// </summary>
    public IReadOnlyList<JunctionZone> JunctionZones { get; init; } = Array.Empty<JunctionZone>();
}
