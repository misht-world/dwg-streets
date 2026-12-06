namespace DwgStreets.Core.Serialization;

/// <summary>Ось: радиус кривой, который предлагается при самом первом вводе оси, м.</summary>
public sealed record AxisPreset(double? DefaultRadius);

/// <summary>
/// Умолчания команд (data/presets.json). Значения задаёт пользователь; <c>null</c> — не задано, команда спросит.
/// Умолчания элементов SPEC v2 переедут в шаблоны элементов.
/// </summary>
public sealed record Presets(AxisPreset Axis)
{
    public const int SchemaVersion = 1;

    public static Presets Empty { get; } = new(new AxisPreset(null));

    public static Presets Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("presets.json: ожидается объект.");
        var version = root.OptNumber("schemaVersion", SchemaVersion);
        if (version > SchemaVersion)
        {
            throw new JsonException($"presets.json: схема {version} новее поддерживаемой ({SchemaVersion}).");
        }

        var axis = root["axis"] as JsonObject ?? new JsonObject();
        return new Presets(new AxisPreset(N(axis, "defaultRadius")));
    }

    private static double? N(JsonObject o, string key) => o[key] switch
    {
        JsonNumber n => n.Value,
        null or JsonNull => null,
        _ => throw new JsonException($"presets.json: «{key}» — ожидается число или null."),
    };
}
