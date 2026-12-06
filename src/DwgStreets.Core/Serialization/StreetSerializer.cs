using System;
using System.Collections.Generic;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Serialization;

/// <summary>
/// Модель дороги в DWG — версионированный JSON. Схемы прототипа v1 (до 5-й) не мигрируются: чтение отклоняется
/// с сообщением, дорога пропускается. Участки и события схемы 5 игнорируются (в SPEC v2 их нет).
/// Новые изменения схемы — через цепочку миграций (каждая — функция JsonObject vN → vN+1).
/// </summary>
public static class StreetSerializer
{
    public const int CurrentVersion = 5;

    /// <summary>Первая версия схемы, которая читается (более старые — прототип v1).</summary>
    public const int MinVersion = 5;

    /// <summary>Миграции: ключ — версия, ИЗ которой мигрируем.</summary>
    private static readonly Dictionary<int, Func<JsonObject, JsonObject>> Migrations = new();

    public static string Serialize(Street road)
    {
        var o = new JsonObject
        {
            ["schemaVersion"] = new JsonNumber(CurrentVersion),
            ["id"] = new JsonString(road.Id),
            ["name"] = new JsonString(road.Name),
            ["categoryId"] = ModelJson.Str(road.CategoryId),
            ["axisHandle"] = ModelJson.Str(road.AxisHandle),
            ["template"] = ModelJson.Write(road.Template),
            ["outputBlockHandle"] = ModelJson.Str(road.OutputBlockHandle),
        };
        return o.ToJson(indented: false);
    }

    public static Street Deserialize(string json)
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

        if (version < MinVersion)
        {
            throw new JsonException($"Модель дороги версии {version} — из старого прототипа DwgStreets, не поддерживается: дорога пропущена.");
        }

        o = Migrate(o, version, CurrentVersion, Migrations);
        return new Street(o.String("id"), o.OptString("name") ?? string.Empty, ModelJson.ReadTemplate(o.Object("template")))
        {
            CategoryId = o.OptString("categoryId"),
            AxisHandle = o.OptString("axisHandle"),
            OutputBlockHandle = o.OptString("outputBlockHandle"),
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
