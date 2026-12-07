using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Serialization;

/// <summary>Ось: радиус кривой, который предлагается при самом первом вводе оси, м.</summary>
public sealed record AxisPreset(double? DefaultRadius);

/// <summary>Улица: шаблон, с которым SR_STREET строит новую улицу без вопросов.</summary>
public sealed record StreetPreset(string? DefaultTemplate);

/// <summary>Ручки Simple Road: шаг радиуса при перетаскивании ручки угла узла или кривой оси, м; <c>null</c> — без округления.</summary>
public sealed record GripPreset(double? RadiusStep);

/// <summary>
/// Умолчания команд (data/presets.json). Значения задаёт пользователь; <c>null</c> — не задано, команда спросит.
/// </summary>
public sealed record Presets(AxisPreset Axis, StreetPreset Street)
{
    public const int SchemaVersion = 1;

    public static Presets Empty { get; } = new(new AxisPreset(null), new StreetPreset(null));

    /// <summary>Ручки радиусов.</summary>
    public GripPreset Grips { get; init; } = new(null);

    /// <summary>Размеры разметки переходов; не заданные ключи — по умолчанию (<see cref="MarkingStyle.Default"/>).</summary>
    public MarkingStyle Markings { get; init; } = MarkingStyle.Default;

    public static Presets Parse(string json)
    {
        var root = Root(json);
        var axis = root["axis"] as JsonObject ?? new JsonObject();
        var street = root["street"] as JsonObject ?? new JsonObject();
        var grips = root["grips"] as JsonObject ?? new JsonObject();
        var step = N(grips, "radiusStep");
        if (step is < 0)
        {
            throw new JsonException("presets.json: «radiusStep» — не меньше 0.");
        }

        var m = root["markings"] as JsonObject ?? new JsonObject();
        var d = MarkingStyle.Default;
        var markings = new MarkingStyle(
            Positive(m, "zebraStripe") ?? d.ZebraStripe,
            Positive(m, "zebraStep") ?? d.ZebraStep,
            Positive(m, "bikeDashLength") ?? d.BikeDashLength,
            Positive(m, "bikeDashWidth") ?? d.BikeDashWidth,
            Positive(m, "bikeDashStep") ?? d.BikeDashStep)
        {
            ArrowLength = Positive(m, "arrowLength") ?? d.ArrowLength,
            ArrowStem = Positive(m, "arrowStem") ?? d.ArrowStem,
            ArrowHeadLength = Positive(m, "arrowHeadLength") ?? d.ArrowHeadLength,
            ArrowHeadWidth = Positive(m, "arrowHeadWidth") ?? d.ArrowHeadWidth,
            BikeArrowScale = Positive(m, "bikeArrowScale") ?? d.BikeArrowScale,
            BusLetterHeight = Positive(m, "busLetterHeight") ?? d.BusLetterHeight,
            BusLetterWidth = Positive(m, "busLetterWidth") ?? d.BusLetterWidth,
            BusLetterGap = Positive(m, "busLetterGap") ?? d.BusLetterGap,
        };
        return new Presets(new AxisPreset(N(axis, "defaultRadius")), new StreetPreset(S(street, "defaultTemplate"))) { Grips = new GripPreset(step), Markings = markings };
    }

    private static double? Positive(JsonObject o, string key)
    {
        var v = N(o, key);
        return v is <= 0 ? throw new JsonException($"presets.json: «{key}» — больше 0.") : v;
    }

    /// <summary>
    /// presets.json с другим шаблоном улицы по умолчанию; остальное содержимое файла сохраняется.
    /// <paramref name="json"/> <c>null</c> — файла ещё нет.
    /// </summary>
    public static string WithDefaultTemplate(string? json, string templateId)
    {
        var root = json is null ? new JsonObject { ["schemaVersion"] = new JsonNumber(SchemaVersion) } : Root(json);
        if (root["street"] is not JsonObject street)
        {
            street = new JsonObject();
            root["street"] = street;
        }

        street["defaultTemplate"] = new JsonString(templateId);
        return root.ToJson(indented: true);
    }

    /// <summary>
    /// Шаблон по умолчанию из списка: заданный в умолчаниях, иначе первый. <c>null</c> — список пуст.
    /// </summary>
    public RoadTemplate? DefaultTemplate(IReadOnlyList<RoadTemplate> templates) =>
        templates.FirstOrDefault(t => t.Id == Street.DefaultTemplate) ?? templates.FirstOrDefault();

    private static JsonObject Root(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("presets.json: ожидается объект.");
        var version = root.OptNumber("schemaVersion", SchemaVersion);
        if (version > SchemaVersion)
        {
            throw new JsonException($"presets.json: схема {version} новее поддерживаемой ({SchemaVersion}).");
        }

        return root;
    }

    private static double? N(JsonObject o, string key) => o[key] switch
    {
        JsonNumber n => n.Value,
        null or JsonNull => null,
        _ => throw new JsonException($"presets.json: «{key}» — ожидается число или null."),
    };

    private static string? S(JsonObject o, string key) => o[key] switch
    {
        JsonString s => s.Value,
        null or JsonNull => null,
        _ => throw new JsonException($"presets.json: «{key}» — ожидается строка или null."),
    };
}
