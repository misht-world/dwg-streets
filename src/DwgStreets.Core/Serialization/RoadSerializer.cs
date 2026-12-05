using System;
using System.Collections.Generic;
using System.Linq;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Serialization;

/// <summary>
/// Модель дороги в DWG — версионированный JSON. Чтение старых версий идёт через цепочку миграций
/// (каждая — функция JsonObject vN → vN+1), более новая версия, чем знает плагин, отклоняется.
/// </summary>
public static class RoadSerializer
{
    public const int CurrentVersion = 5;

    /// <summary>Миграции: ключ — версия, ИЗ которой мигрируем.</summary>
    private static readonly Dictionary<int, Func<JsonObject, JsonObject>> Migrations = new()
    {
        // v1 → v2: появились участки и события (пустые списки).
        [1] = o =>
        {
            o["regions"] = new JsonArray();
            o["events"] = new JsonArray();
            return o;
        },

        // v2 → v3: у примыкания появился бортовой камень в створе. В старых чертежах створ был открыт — так и остаётся.
        [2] = o =>
        {
            foreach (var e in o.OptArray("events").Objects.Where(e => e.OptString("kind") == "driveway" && !e.Has("curb")))
            {
                e["curb"] = new JsonBool(false);
            }

            return o;
        },

        // v3 → v4: у шаблонов (основного и участков) появился минимальный радиус оси — в старых не задан;
        // у бокового проезда — виды концов (старые проезды — отгонами, как были).
        [3] = o =>
        {
            foreach (var e in o.OptArray("events").Objects.Where(e => e.OptString("kind") == "sideRoad"))
            {
                e["startEnd"] ??= new JsonString("Taper");
                e["endEnd"] ??= new JsonString("Taper");
            }

            var templates = new[] { o["template"] as JsonObject }
                .Concat(o.OptArray("regions").Objects.Select(r => r["template"] as JsonObject));
            foreach (var t in templates.Where(t => t is not null && !t.Has("minAxisRadius")))
            {
                t!["minAxisRadius"] = JsonNull.Instance;
            }

            return o;
        },

        // v4 → v5: у уширения — радиус скругления кромки (в старых нет); косой заезд бокового проезда задаётся углом
        // (по умолчанию 146°) вместо длины — длина «entryLength» больше не читается.
        [4] = o =>
        {
            foreach (var e in o.OptArray("events").Objects)
            {
                switch (e.OptString("kind"))
                {
                    case "widening":
                        e["radius"] ??= new JsonNumber(0);
                        break;
                    case "sideRoad":
                        e["entryAngle"] ??= new JsonNumber(SideRoad.DefaultEntryAngle);
                        break;
                }
            }

            return o;
        },
    };

    public static string Serialize(Road road)
    {
        var o = new JsonObject
        {
            ["schemaVersion"] = new JsonNumber(CurrentVersion),
            ["id"] = new JsonString(road.Id),
            ["name"] = new JsonString(road.Name),
            ["categoryId"] = ModelJson.Str(road.CategoryId),
            ["axisHandle"] = ModelJson.Str(road.AxisHandle),
            ["stationStart"] = new JsonNumber(road.StationStart),
            ["template"] = ModelJson.Write(road.Template),
            ["regions"] = new JsonArray(road.Regions.Select(r => (JsonNode)EventJson.Write(r))),
            ["events"] = new JsonArray(road.Events.Select(e => (JsonNode)EventJson.Write(e))),
            ["outputBlockHandle"] = ModelJson.Str(road.OutputBlockHandle),
        };
        return o.ToJson(indented: false);
    }

    public static Road Deserialize(string json)
    {
        var o = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("Модель дороги: ожидается объект.");
        var version = (int)o.OptNumber("schemaVersion", 0);
        if (version < 1)
        {
            throw new JsonException("Модель дороги: нет schemaVersion.");
        }

        if (version > CurrentVersion)
        {
            throw new JsonException($"Модель дороги версии {version} создана более новой версией DwgStreets (поддерживается до {CurrentVersion}). Обновите плагин.");
        }

        o = Migrate(o, version, CurrentVersion, Migrations);
        return new Road(o.String("id"), o.OptString("name") ?? string.Empty, ModelJson.ReadTemplate(o.Object("template")))
        {
            CategoryId = o.OptString("categoryId"),
            AxisHandle = o.OptString("axisHandle"),
            StationStart = o.OptNumber("stationStart", 0),
            OutputBlockHandle = o.OptString("outputBlockHandle"),
            Regions = o.OptArray("regions").Objects.Select(EventJson.ReadRegion).ToArray(),
            Events = o.OptArray("events").Objects.Select(EventJson.ReadEvent).ToArray(),
        };
    }

    /// <summary>Миграция одного объекта до текущей версии (для тестов миграций).</summary>
    internal static JsonObject MigrateToCurrent(JsonObject o, int from) => Migrate(o, from, CurrentVersion, Migrations);

    /// <summary>Прогоняет объект через миграции от версии <paramref name="from"/> до <paramref name="to"/>.</summary>
    internal static JsonObject Migrate(JsonObject o, int from, int to, IReadOnlyDictionary<int, Func<JsonObject, JsonObject>> migrations)
    {
        for (var v = from; v < to; v++)
        {
            if (!migrations.TryGetValue(v, out var step))
            {
                throw new JsonException($"Нет миграции схемы с версии {v}.");
            }

            o = step(o);
            o["schemaVersion"] = new JsonNumber(v + 1);
        }

        return o;
    }
}
