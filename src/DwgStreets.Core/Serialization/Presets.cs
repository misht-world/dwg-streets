namespace DwgStreets.Core.Serialization;

/// <summary>Типовая остановка ОТ: карман (глубина, отгон въезда, площадка, отгон выезда) и ширина посадочной площадки, м.</summary>
public sealed record BusStopPreset(double? PocketWidth, double? Approach, double? Platform, double? Exit, double? PlatformWidth);

/// <summary>
/// Типовая поворотная полоса: длина полосы полной ширины и отгона (сужения), радиус скругления изломов кромки, м.
/// Ширина — как у соседней полосы.
/// </summary>
public sealed record TurnLanePreset(double? Length, double? Taper, double? Radius);

/// <summary>Ось: радиус кривой, который <c>SF_AXIS</c> предлагает при самом первом вводе, м.</summary>
public sealed record AxisPreset(double? DefaultRadius);

/// <summary>
/// Типовой боковой проезд: ширина, отступ от велодорожки, полоса торможения/разгона (длина и сужение),
/// угол косого заезда (°), радиус заезда и радиус торца островка, м.
/// </summary>
public sealed record SideRoadPreset(double? Width, double? BikeGap, double? LaneLength, double? Taper, double? EntryAngle, double? EntryRadius, double? IslandRadius);

/// <summary>
/// Типовые элементы (data/presets.json): значения для быстрой постановки, дальше — правка ручками/палитрой.
/// Значения задаёт пользователь; <c>null</c> — не задано, команда спросит.
/// </summary>
public sealed record Presets(BusStopPreset BusStop, TurnLanePreset TurnLane, SideRoadPreset SideRoad, AxisPreset Axis)
{
    public const int SchemaVersion = 1;

    public static Presets Empty { get; } = new(
        new BusStopPreset(null, null, null, null, null),
        new TurnLanePreset(null, null, null),
        new SideRoadPreset(null, null, null, null, null, null, null),
        new AxisPreset(null));

    public static Presets Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("presets.json: ожидается объект.");
        var version = root.OptNumber("schemaVersion", SchemaVersion);
        if (version > SchemaVersion)
        {
            throw new JsonException($"presets.json: схема {version} новее поддерживаемой ({SchemaVersion}).");
        }

        var stop = root["busStop"] as JsonObject ?? new JsonObject();
        var turn = root["turnLane"] as JsonObject ?? new JsonObject();
        var side = root["sideRoad"] as JsonObject ?? new JsonObject();
        var axis = root["axis"] as JsonObject ?? new JsonObject();
        return new Presets(
            new BusStopPreset(N(stop, "pocketWidth"), N(stop, "approach"), N(stop, "platform"), N(stop, "exit"), N(stop, "platformWidth")),
            new TurnLanePreset(N(turn, "length"), N(turn, "taper"), N(turn, "radius")),
            new SideRoadPreset(N(side, "width"), N(side, "bikeGap"), N(side, "laneLength"), N(side, "taper"), N(side, "entryAngle"), N(side, "entryRadius"), N(side, "islandRadius")),
            new AxisPreset(N(axis, "defaultRadius")));
    }

    private static double? N(JsonObject o, string key) => o[key] switch
    {
        JsonNumber n => n.Value,
        null or JsonNull => null,
        _ => throw new JsonException($"presets.json: «{key}» — ожидается число или null."),
    };
}
