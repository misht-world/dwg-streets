using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Serialization;

/// <summary>Узел в DWG — версионированный JSON (своя версия схемы, независимо от модели дороги).</summary>
public static class JunctionSerializer
{
    public const int CurrentVersion = 1;

    /// <summary>Миграции: ключ — версия, ИЗ которой мигрируем. Пока версия одна.</summary>
    private static readonly Dictionary<int, Func<JsonObject, JsonObject>> Migrations = new();

    public static string Serialize(Junction junction)
    {
        var radii = new JsonObject();
        foreach (var pair in junction.CornerRadii.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            radii[pair.Key] = new JsonNumber(pair.Value);
        }

        var o = new JsonObject
        {
            ["schemaVersion"] = new JsonNumber(CurrentVersion),
            ["id"] = new JsonString(junction.Id),
            ["kind"] = new JsonString("atGrade"),
            ["point"] = new JsonArray(new JsonNode[] { new JsonNumber(junction.Point.X), new JsonNumber(junction.Point.Y) }),
            ["roads"] = new JsonArray(junction.RoadIds.Select(id => (JsonNode)new JsonString(id))),
            ["cornerRadius"] = new JsonNumber(junction.CornerRadius),
            ["cornerRadii"] = radii,
            ["tramTurns"] = new JsonArray(junction.TramTurns.Select(t => (JsonNode)new JsonObject
            {
                ["from"] = WriteTrack(t.From),
                ["to"] = WriteTrack(t.To),
                ["radius"] = new JsonNumber(t.Radius),
            })),
            ["outputBlockHandle"] = ModelJson.Str(junction.OutputBlockHandle),
            ["auto"] = new JsonBool(junction.IsAuto),
        };
        return o.ToJson(indented: false);
    }

    public static Junction Deserialize(string json)
    {
        var o = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("Узел: ожидается объект.");
        var version = (int)o.OptNumber("schemaVersion", 0);
        if (version < 1)
        {
            throw new JsonException("Узел: нет schemaVersion.");
        }

        if (version > CurrentVersion)
        {
            throw new JsonException($"Узел версии {version} создан более новой версией Simple Road (поддерживается до {CurrentVersion}). Обновите плагин.");
        }

        o = StreetSerializer.Migrate(o, version, CurrentVersion, Migrations);
        var kind = o.OptString("kind") ?? "atGrade";
        if (kind != "atGrade")
        {
            throw new JsonException($"Узел: тип «{kind}» не поддерживается.");
        }

        var point = o.Array("point").Items.Select(n => n is JsonNumber x ? x.Value : throw new JsonException("Узел: точка — два числа.")).ToArray();
        if (point.Length != 2)
        {
            throw new JsonException("Узел: точка — два числа.");
        }

        var radii = new Dictionary<string, double>();
        if (o["cornerRadii"] is JsonObject r)
        {
            foreach (var pair in r.Items)
            {
                radii[pair.Key] = pair.Value is JsonNumber n ? n.Value : throw new JsonException("Узел: радиус угла — число.");
            }
        }

        return new Junction(
            o.String("id"),
            new Vec2(point[0], point[1]),
            o.Array("roads").Items.Select(n => n is JsonString s ? s.Value : throw new JsonException("Узел: id дороги — строка.")).ToArray(),
            o.Number("cornerRadius"))
        {
            CornerRadii = radii,
            TramTurns = (o["tramTurns"] as JsonArray)?.Objects
                .Select(t => new TramTurn(ReadTrack(t.Object("from")), ReadTrack(t.Object("to")), Math.Max(TramTurn.MinRadius, t.OptNumber("radius", TramTurn.DefaultRadius))))
                .ToList() ?? new List<TramTurn>(),
            OutputBlockHandle = o.OptString("outputBlockHandle"),
            IsAuto = o.OptBool("auto", false),
        };
    }

    private static JsonObject WriteTrack(TrackRef t) => new()
    {
        ["road"] = new JsonNumber(t.Road),
        ["dir"] = new JsonNumber(t.Direction),
        ["track"] = new JsonNumber(t.Track),
    };

    private static TrackRef ReadTrack(JsonObject o) => new((int)o.Number("road"), o.Number("dir") >= 0 ? 1 : -1, (int)o.Number("track"));
}
