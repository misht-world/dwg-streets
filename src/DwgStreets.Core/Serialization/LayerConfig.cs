using System;
using System.Collections.Generic;
using DwgStreets.Core.Generation;

namespace DwgStreets.Core.Serialization;

/// <summary>Настройки слоя: имя, цвет ACI, тип линии, прозрачность (%, 0 — непрозрачный).</summary>
public sealed record LayerStyle(string Name, short Color, string Linetype, int Transparency = 0);

/// <summary>
/// Соответствие логических слоёв (<see cref="OutputLayer"/>) реальным слоям чертежа (layers.json).
/// Незаданные в файле слои берутся по умолчанию (SPEC §6).
/// </summary>
public sealed class LayerConfig
{
    /// <summary>Слой вставки блока дороги (не входит в <see cref="OutputLayer"/>).</summary>
    public const string RoadKey = "Road";

    /// <summary>Слой вспомогательных осей элементов (скрывается командой DS_AXES).</summary>
    public const string AxesKey = "Axes";

    private readonly Dictionary<string, LayerStyle> _styles;

    private LayerConfig(Dictionary<string, LayerStyle> styles)
    {
        _styles = styles;
    }

    public static LayerConfig Default => new(Defaults());

    public LayerStyle this[OutputLayer layer] => _styles[layer.ToString()];

    public LayerStyle Road => _styles[RoadKey];

    public LayerStyle Axes => _styles[AxesKey];

    /// <summary>Слой заливки типа <paramref name="type"/> (см. <see cref="Fills.Kind"/>); не заливается — <c>null</c>.</summary>
    public LayerStyle? Fill(Model.ElementType type) => Fills.Kind(type) is { } kind ? _styles["Fill" + kind] : null;

    public static LayerConfig Parse(string json)
    {
        var styles = Defaults();
        var root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("layers.json: ожидается объект.");
        foreach (var item in root.Items)
        {
            if (item.Key.StartsWith("$", StringComparison.Ordinal) || item.Key == "comment")
            {
                continue;
            }

            if (!styles.TryGetValue(item.Key, out var current))
            {
                throw new JsonException($"layers.json: неизвестный слой \"{item.Key}\".");
            }

            var o = item.Value as JsonObject ?? throw new JsonException($"layers.json: \"{item.Key}\" — ожидается объект.");
            styles[item.Key] = new LayerStyle(
                o.OptString("name") ?? current.Name,
                (short)o.OptNumber("color", current.Color),
                o.OptString("linetype") ?? current.Linetype,
                Math.Max(0, Math.Min(90, (int)o.OptNumber("transparency", current.Transparency))));
        }

        return new LayerConfig(styles);
    }

    /// <summary>Значения по умолчанию: имена из SPEC §6; цвета и типы линий — оформление, не нормы.</summary>
    private static Dictionary<string, LayerStyle> Defaults() => new(StringComparer.Ordinal)
    {
        [RoadKey] = new("DS_STREET", 7, "Continuous"),
        [AxesKey] = new("DS_AXES", 4, "DASHDOT"),
        [nameof(OutputLayer.Carriageway)] = new("DS_CARRIAGEWAY", 7, "Continuous"),
        [nameof(OutputLayer.Lane)] = new("DS_LANE", 8, "DASHED"),
        [nameof(OutputLayer.LaneBus)] = new("DS_LANE_BUS", 30, "DASHED"),
        [nameof(OutputLayer.Median)] = new("DS_MEDIAN", 3, "Continuous"),
        [nameof(OutputLayer.Green)] = new("DS_GREEN", 3, "Continuous"),
        [nameof(OutputLayer.Sidewalk)] = new("DS_SIDEWALK", 32, "Continuous"),
        [nameof(OutputLayer.Bike)] = new("DS_BIKE", 1, "Continuous"),
        [nameof(OutputLayer.Tram)] = new("DS_TRAM", 6, "Continuous"),
        [nameof(OutputLayer.Stop)] = new("DS_STOP", 5, "Continuous"),
        [nameof(OutputLayer.Check)] = new("DS_CHECK", 1, "Continuous"),
        [nameof(OutputLayer.Driveway)] = new("DS_DRIVEWAY", 7, "Continuous"),
        [nameof(OutputLayer.DrivewayCurb)] = new("DS_DRIVEWAY_CURB", 8, "Continuous"),
        [nameof(OutputLayer.Crossing)] = new("DS_CROSSING", 8, "DASHED"),
        [nameof(OutputLayer.Marking)] = new("DS_MARKING", 7, "Continuous"),

        // Заливки (сплошные): цвета и прозрачность — по образцу пользователя («Схема конструктивных решений»).
        ["FillCarriageway"] = new("DS_FILL_CARRIAGEWAY", 252, "Continuous", 20),
        ["FillSidewalk"] = new("DS_FILL_SIDEWALK", 41, "Continuous", 20),
        ["FillBike"] = new("DS_FILL_BIKE", 144, "Continuous", 0),
        ["FillGreen"] = new("DS_FILL_GREEN", 83, "Continuous", 20),
    };
}
