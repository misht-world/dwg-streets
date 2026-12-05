using System;
using System.Collections.Generic;

namespace DwgStreets.Core.Model;

/// <summary>
/// Дорога: ось (полилиния в чертеже) и шаблон поперечника. Хранится в DWG в виде JSON (см. <see cref="Serialization.RoadSerializer"/>).
/// Основной шаблон действует везде, где нет участков (<see cref="Regions"/>); поверх — события (<see cref="Events"/>).
/// </summary>
public sealed record Road
{
    public Road(string id, string name, RoadTemplate template)
    {
        Id = id;
        Name = name;
        Template = template;
    }

    public string Id { get; init; }

    public string Name { get; init; }

    /// <summary>Категория улицы из norms.json (этап 3).</summary>
    public string? CategoryId { get; init; }

    /// <summary>Handle полилинии-оси; по нему распознаётся копия оси (COPY).</summary>
    public string? AxisHandle { get; init; }

    /// <summary>Пикет начала оси, м.</summary>
    public double StationStart { get; init; }

    /// <summary>Основной шаблон поперечника (копия в чертеже, не ссылка на библиотеку).</summary>
    public RoadTemplate Template { get; init; }

    /// <summary>Участки с другими шаблонами, по возрастанию пикета, без перекрытий.</summary>
    public IReadOnlyList<Region> Regions { get; init; } = Array.Empty<Region>();

    /// <summary>События по длине: уширения, карманы, остановки, боковые проезды, примыкания.</summary>
    public IReadOnlyList<RoadEvent> Events { get; init; } = Array.Empty<RoadEvent>();

    /// <summary>Handle вставки блока со сгенерированной геометрией.</summary>
    public string? OutputBlockHandle { get; init; }
}
