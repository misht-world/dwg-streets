using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;

namespace SimpleRoad.Core.Serialization;

/// <summary>Автоматические перекрёстки в чертеже: включены ли и где пользователь удалил автоматический узел.</summary>
public sealed record AutoJunctionSettings(bool Enabled, IReadOnlyList<SuppressedJunction> Suppressed)
{
    /// <summary>По умолчанию включены (пользователь, 2026-12-08), подавленных нет.</summary>
    public static AutoJunctionSettings Default { get; } = new(true, new List<SuppressedJunction>());
}

/// <summary>Настройки автоматических перекрёстков — версионированный JSON.</summary>
public static class AutoJunctionSerializer
{
    public const int CurrentVersion = 1;

    public static string Serialize(AutoJunctionSettings settings) => new JsonObject
    {
        ["schemaVersion"] = new JsonNumber(CurrentVersion),
        ["enabled"] = new JsonBool(settings.Enabled),
        ["suppressed"] = new JsonArray(settings.Suppressed.Select(g => (JsonNode)new JsonObject
        {
            ["roads"] = new JsonArray(g.RoadIds.Select(id => (JsonNode)new JsonString(id))),
            ["point"] = new JsonArray(new JsonNode[] { new JsonNumber(g.Point.X), new JsonNumber(g.Point.Y) }),
        })),
    }.ToJson(indented: false);

    public static AutoJunctionSettings Deserialize(string json)
    {
        var o = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("Автоперекрёстки: ожидается объект.");
        var version = (int)o.OptNumber("schemaVersion", 0);
        if (version < 1 || version > CurrentVersion)
        {
            throw new JsonException($"Автоперекрёстки: версия {version} не поддерживается (до {CurrentVersion}).");
        }

        var suppressed = (o["suppressed"] as JsonArray)?.Objects.Select(g =>
        {
            var p = g.Array("point").Items.Select(n => n is JsonNumber x ? x.Value : throw new JsonException("Автоперекрёстки: точка — два числа.")).ToArray();
            if (p.Length != 2)
            {
                throw new JsonException("Автоперекрёстки: точка — два числа.");
            }

            return new SuppressedJunction(
                g.Array("roads").Items.Select(n => n is JsonString s ? s.Value : throw new JsonException("Автоперекрёстки: id улицы — строка.")).ToArray(),
                new Vec2(p[0], p[1]));
        }).ToList() ?? new List<SuppressedJunction>();
        return new AutoJunctionSettings(o.OptBool("enabled", true), suppressed);
    }
}
