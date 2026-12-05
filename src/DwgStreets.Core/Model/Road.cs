namespace DwgStreets.Core.Model;

/// <summary>
/// Дорога: ось (полилиния в чертеже) и шаблон поперечника. Хранится в DWG в виде JSON (см. <see cref="Serialization.RoadSerializer"/>).
/// Этап 1: один шаблон на всю ось; участки и события — этап 2.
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

    /// <summary>Шаблон поперечника (копия в чертеже, не ссылка на библиотеку).</summary>
    public RoadTemplate Template { get; init; }

    /// <summary>Handle вставки блока со сгенерированной геометрией.</summary>
    public string? OutputBlockHandle { get; init; }
}
