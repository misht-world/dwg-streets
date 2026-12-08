using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Serialization;

/// <summary>
/// Модель улицы в DWG — версионированный JSON (SPEC v2). Модели прототипа v1 хранились под другим ключом и не
/// читаются. Изменения схемы — через цепочку миграций (каждая — функция JsonObject vN → vN+1).
/// </summary>
public static class StreetSerializer
{
    public const int CurrentVersion = 1;

    /// <summary>Миграции: ключ — версия, ИЗ которой мигрируем.</summary>
    private static readonly Dictionary<int, Func<JsonObject, JsonObject>> Migrations = new();

    public static string Serialize(Street street)
    {
        var o = new JsonObject
        {
            ["schemaVersion"] = new JsonNumber(CurrentVersion),
            ["id"] = new JsonString(street.Id),
            ["name"] = new JsonString(street.Name),
            ["categoryId"] = ModelJson.Str(street.CategoryId),
            ["axisHandle"] = ModelJson.Str(street.AxisHandle),
            ["template"] = ModelJson.Write(street.Template),
            ["elements"] = new JsonArray(street.Elements.Select(e => (JsonNode)Write(e))),
            ["outputBlockHandle"] = ModelJson.Str(street.OutputBlockHandle),
            ["passage"] = new JsonBool(street.IsPassage),
            ["joinRadius"] = new JsonNumber(street.JoinRadius),
            ["joined"] = new JsonArray(street.Joined.Select(j => (JsonNode)new JsonString(j))),
            ["junctionZones"] = new JsonArray(street.JunctionZones.Select(z => (JsonNode)new JsonObject
            {
                ["from"] = new JsonNumber(z.From),
                ["at"] = new JsonNumber(z.At),
                ["to"] = new JsonNumber(z.To),
            })),
        };
        return o.ToJson(indented: false);
    }

    public static Street Deserialize(string json)
    {
        var o = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("Модель улицы: ожидается объект.");
        var version = (int)o.OptNumber("schemaVersion", 0);
        if (version < 1)
        {
            throw new JsonException("Модель улицы: нет schemaVersion.");
        }

        if (version > CurrentVersion)
        {
            throw new JsonException($"Модель улицы версии {version} создана более новой версией Simple Road (поддерживается до {CurrentVersion}). Обновите плагин.");
        }

        o = Migrate(o, version, CurrentVersion, Migrations);
        return new Street(o.String("id"), o.OptString("name") ?? string.Empty, ModelJson.ReadTemplate(o.Object("template")))
        {
            CategoryId = o.OptString("categoryId"),
            AxisHandle = o.OptString("axisHandle"),
            Elements = o.OptArray("elements").Objects.Select(ReadElement).ToArray(),
            OutputBlockHandle = o.OptString("outputBlockHandle"),
            IsPassage = o.OptBool("passage", false),
            JoinRadius = o.OptNumber("joinRadius", Street.DefaultJoinRadius) is var r && r > 0 ? r : Street.DefaultJoinRadius,
            Joined = o.OptArray("joined").Items.OfType<JsonString>().Select(j => j.Value).ToArray(),
            JunctionZones = o.OptArray("junctionZones").Objects
                .Select(z => new JunctionZone(z.OptNumber("from", 0), z.OptNumber("at", 0), z.OptNumber("to", 0))).ToArray(),
        };
    }

    private static JsonObject Write(StreetElement e) => new()
    {
        ["id"] = new JsonString(e.Id),
        ["side"] = new JsonString(e.Side.ToString()),
        ["element"] = ModelJson.Write(e.Element),
        ["justification"] = new JsonString(e.Justification.ToString()),
        ["neighbors"] = new JsonString(e.Neighbors.ToString()),
        ["axisHandle"] = ModelJson.Str(e.AxisHandle),
        ["attach"] = ModelJson.Str(e.Attach?.ToString()),
        ["bend"] = new JsonNumber(e.BendLength),
        ["cross"] = e.Cross is { } c ? WriteCross(c) : JsonNull.Instance,
        ["host"] = ModelJson.Str(e.HostId),
        ["profile"] = new JsonObject
        {
            ["fromStart"] = new JsonBool(e.Profile.FromStart),
            ["toEnd"] = new JsonBool(e.Profile.ToEnd),
            ["points"] = new JsonArray(e.Profile.Points.Select(WritePoint)),
        },
    };

    private static JsonObject WriteCross(CrossPlacement c) => new()
    {
        ["s"] = new JsonNumber(c.S),
        ["angle"] = new JsonNumber(c.Angle),
        ["length"] = new JsonNumber(c.Length),
        ["corners"] = new JsonString(c.Corners.ToString()),
        ["radius"] = new JsonNumber(c.Radius),
        ["cut"] = new JsonNumber(c.Cut),
        ["boundary"] = ModelJson.Str(c.Boundary),
        ["start"] = new JsonNumber(c.Start),
        ["zebra"] = new JsonBool(c.Zebra),
        ["zebraOnBike"] = new JsonBool(c.ZebraOnBike),
        ["maneuvers"] = new JsonArray(c.Maneuvers.Select(m => (JsonNode)new JsonObject
        {
            ["side"] = new JsonString(m.Side.ToString()),
            ["index"] = new JsonNumber(m.Index),
            ["kinds"] = new JsonString(Maneuvers.Write(m.Kinds)),
        })),
    };

    private static CrossPlacement? ReadCross(JsonObject? c) => c is null
        ? null
        : new CrossPlacement(c.Number("s"), c.OptNumber("angle", 90), Math.Max(c.OptNumber("start", 0), c.OptNumber("length", 0)))
        {
            Corners = ModelJson.ParseEnum<CornerKind>(c.OptString("corners") ?? "Radius", "corners"),
            Radius = Math.Max(0, c.OptNumber("radius", 0)),
            Cut = Math.Max(0, c.OptNumber("cut", 0)),
            Boundary = c.OptString("boundary"),
            Start = c.OptNumber("start", 0),
            Zebra = c.OptBool("zebra", true),
            ZebraOnBike = c.OptBool("zebraOnBike", true),
            Maneuvers = (c["maneuvers"] as JsonArray)?.Objects
                .Select(m => new LaneManeuver(ModelJson.ParseEnum<Side>(m.String("side"), "side"), (int)m.Number("index"), Maneuvers.Parse(m.String("kinds"))))
                .ToList() ?? new List<LaneManeuver>(),
        };

    /// <summary>Точка профиля; радиус дуги — только если есть.</summary>
    private static JsonNode WritePoint(ProfilePoint p)
    {
        var o = new JsonObject
        {
            ["s"] = new JsonNumber(p.S),
            ["offset"] = new JsonNumber(p.Offset),
        };
        if (p.Radius > 0)
        {
            o["r"] = new JsonNumber(p.Radius);
        }

        return o;
    }

    private static StreetElement ReadElement(JsonObject o)
    {
        var profile = o.Object("profile");
        var points = profile.Array("points").Objects.Select(p => new ProfilePoint(p.Number("s"), p.Number("offset"), Math.Max(0, p.OptNumber("r", 0)))).ToArray();
        if (points.Length < 2)
        {
            throw new JsonException($"Элемент {o.OptString("id")}: в профиле меньше двух точек.");
        }

        return new StreetElement(
            o.String("id"),
            ModelJson.ParseEnum<Side>(o.String("side"), "side"),
            ModelJson.ReadElement(o.Object("element")),
            new OffsetProfile(points, profile.OptBool("fromStart", true), profile.OptBool("toEnd", true)))
        {
            Justification = ModelJson.ParseEnum<Justification>(o.OptString("justification") ?? "Center", "justification"),
            Neighbors = ModelJson.ParseEnum<NeighborMode>(o.OptString("neighbors") ?? "Displace", "neighbors"),
            AxisHandle = o.OptString("axisHandle"),
            Attach = o.OptString("attach") is { } attach ? ModelJson.ParseEnum<AttachKind>(attach, "attach") : null,
            BendLength = Math.Max(0, o.OptNumber("bend", ElementTemplate.DefaultBendLength)),
            Cross = ReadCross(o["cross"] as JsonObject),
            HostId = o.OptString("host"),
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
