using System;
using System.Collections.Generic;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Serialization;

/// <summary>
/// Модель дороги в DWG — версионированный JSON. Чтение старых версий идёт через цепочку миграций
/// (каждая — функция JsonObject vN → vN+1), более новая версия, чем знает плагин, отклоняется.
/// </summary>
public static class RoadSerializer
{
    public const int CurrentVersion = 1;

    /// <summary>Миграции: ключ — версия, ИЗ которой мигрируем.</summary>
    private static readonly Dictionary<int, Func<JsonObject, JsonObject>> Migrations = new();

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
        };
    }

    /// <summary>Прогоняет объект через миграции от версии <paramref name="from"/> до <paramref name="to"/>.</summary>
    internal static JsonObject Migrate(JsonObject o, int from, int to, IReadOnlyDictionary<int, Func<JsonObject, JsonObject>> migrations)
    {
        for (var v = from; v < to; v++)
        {
            if (!migrations.TryGetValue(v, out var step))
            {
                throw new JsonException($"Нет миграции модели дороги с версии {v}.");
            }

            o = step(o);
            o["schemaVersion"] = new JsonNumber(v + 1);
        }

        return o;
    }
}
