using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;

namespace SimpleRoad.Core.Serialization;

/// <summary>Настройки слоя: имя, цвет ACI, тип линии, прозрачность (%, 0 — непрозрачный), выводится ли на печать.</summary>
public sealed record LayerStyle(string Name, short Color, string Linetype, int Transparency = 0, bool Plot = true);

/// <summary>
/// Соответствие логических слоёв (<see cref="OutputLayer"/>) реальным слоям чертежа (layers.json).
/// Незаданные в файле слои берутся по умолчанию (SPEC §6).
/// </summary>
public sealed class LayerConfig
{
    /// <summary>Слой вставки блока дороги (не входит в <see cref="OutputLayer"/>).</summary>
    public const string RoadKey = "Road";

    /// <summary>Слой вспомогательных осей элементов (скрывается командой SR_AXES).</summary>
    public const string AxesKey = "Axes";

    /// <summary>Слой основных осей улиц: ось переносится на него, когда становится улицей.</summary>
    public const string StreetAxisKey = "StreetAxis";

    private readonly Dictionary<string, LayerStyle> _styles;

    private LayerConfig(Dictionary<string, LayerStyle> styles)
    {
        _styles = styles;
    }

    public static LayerConfig Default => new(Defaults());

    /// <summary>Имена слоёв по умолчанию.</summary>
    public static IReadOnlyList<string> DefaultNames { get; } = Defaults().Values.Select(s => s.Name).ToList();

    public LayerStyle this[OutputLayer layer] => _styles[layer.ToString()];

    public LayerStyle Road => _styles[RoadKey];

    public LayerStyle Axes => _styles[AxesKey];

    public LayerStyle StreetAxis => _styles[StreetAxisKey];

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
                Math.Max(0, Math.Min(90, (int)o.OptNumber("transparency", current.Transparency))),
                o.OptBool("plot", current.Plot));
        }

        return new LayerConfig(styles);
    }

    /// <summary>Значения по умолчанию: имена из SPEC §6; цвета и типы линий — оформление, не нормы.</summary>
    private static Dictionary<string, LayerStyle> Defaults() => new(StringComparer.Ordinal)
    {
        [RoadKey] = new("SR_STREET", 7, "Continuous"),
        [AxesKey] = new("SR_AXES", 4, "DASHDOT", Plot: false),
        [StreetAxisKey] = new("SR_STREET_AXIS", 1, "DASHDOT", Plot: false),
        [nameof(OutputLayer.Carriageway)] = new("SR_CARRIAGEWAY", 7, "Continuous"),
        [nameof(OutputLayer.Lane)] = new("SR_LANE", 8, "DASHED"),
        [nameof(OutputLayer.LaneBus)] = new("SR_LANE_BUS", 30, "DASHED"),
        [nameof(OutputLayer.Median)] = new("SR_MEDIAN", 3, "Continuous"),
        [nameof(OutputLayer.Green)] = new("SR_GREEN", 3, "Continuous"),
        [nameof(OutputLayer.Sidewalk)] = new("SR_SIDEWALK", 32, "Continuous"),
        [nameof(OutputLayer.Bike)] = new("SR_BIKE", 1, "Continuous"),
        [nameof(OutputLayer.Tram)] = new("SR_TRAM", 6, "Continuous"),
        [nameof(OutputLayer.Stop)] = new("SR_STOP", 5, "Continuous"),
        [nameof(OutputLayer.Check)] = new("SR_CHECK", 1, "Continuous", Plot: false),
        [nameof(OutputLayer.Driveway)] = new("SR_DRIVEWAY", 7, "Continuous"),
        [nameof(OutputLayer.DrivewayCurb)] = new("SR_DRIVEWAY_CURB", 8, "Continuous"),
        [nameof(OutputLayer.Crossing)] = new("SR_CROSSING", 8, "DASHED"),
        [nameof(OutputLayer.Marking)] = new("SR_MARKING", 7, "Continuous"),

        // Заливки (сплошные): цвета и прозрачность — по образцу пользователя («Схема конструктивных решений»).
        ["FillCarriageway"] = new("SR_FILL_CARRIAGEWAY", 252, "Continuous", 20),
        ["FillSidewalk"] = new("SR_FILL_SIDEWALK", 41, "Continuous", 20),
        ["FillBike"] = new("SR_FILL_BIKE", 144, "Continuous", 0),
        ["FillGreen"] = new("SR_FILL_GREEN", 83, "Continuous", 20),
    };
}
