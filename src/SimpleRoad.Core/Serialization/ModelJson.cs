using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Serialization;

/// <summary>Преобразование модели ↔ JSON. Перечисления пишутся строками (как в SPEC).</summary>
public static class ModelJson
{
    public static JsonObject Write(RoadTemplate t)
    {
        var o = new JsonObject
        {
            ["id"] = new JsonString(t.Id),
            ["name"] = new JsonString(t.Name),
            ["symmetric"] = new JsonBool(t.Symmetric),
            ["left"] = new JsonArray(t.Left.Select(Write)),
            ["minAxisRadius"] = t.MinAxisRadius is { } r ? new JsonNumber(r) : JsonNull.Instance,
        };
        if (!t.Symmetric)
        {
            o["right"] = new JsonArray(t.Right.Select(Write));
        }

        return o;
    }

    public static RoadTemplate ReadTemplate(JsonObject o)
    {
        var symmetric = o.OptBool("symmetric", true);
        return new RoadTemplate(
            o.String("id"),
            o.OptString("name") ?? o.String("id"),
            o.Array("left").Objects.Select(ReadElement).ToArray(),
            symmetric ? Array.Empty<TemplateElement>() : o.OptArray("right").Objects.Select(ReadElement).ToArray(),
            symmetric)
        {
            MinAxisRadius = o["minAxisRadius"] switch
            {
                JsonNumber n => n.Value,
                null or JsonNull => null,
                _ => throw new JsonException("Шаблон: minAxisRadius — ожидается число или null."),
            },
        };
    }

    public static JsonObject Write(TemplateElement e)
    {
        var o = new JsonObject { ["type"] = new JsonString(e.Type.ToString()) };
        if (e.Type == ElementType.Carriageway)
        {
            o["lanes"] = new JsonArray(e.Lanes.Select(l => (JsonNode)new JsonObject
            {
                ["width"] = new JsonNumber(l.Width),
                ["usage"] = new JsonString(l.Usage.ToString()),
            }));
        }
        else
        {
            o["width"] = new JsonNumber(e.Width);
        }

        if (e.Bidirectional)
        {
            o["bidirectional"] = new JsonBool(true);
        }

        if (e.TrackSpacing > 0)
        {
            o["trackSpacing"] = new JsonNumber(e.TrackSpacing);
        }

        return o;
    }

    public static TemplateElement ReadElement(JsonObject o)
    {
        var type = ParseEnum<ElementType>(o.String("type"), "type");
        var lanes = type == ElementType.Carriageway
            ? o.Array("lanes").Objects.Select(l => new Lane(l.Number("width"), ParseEnum<LaneUsage>(l.OptString("usage") ?? "General", "usage"))).ToArray()
            : null;
        return new TemplateElement(
            type,
            type == ElementType.Carriageway ? 0 : o.Number("width"),
            lanes,
            o.OptBool("bidirectional", false),
            o.OptNumber("trackSpacing", 0));
    }

    internal static T ParseEnum<T>(string value, string field)
        where T : struct
    {
        if (Enum.TryParse<T>(value, ignoreCase: false, out var result) && Enum.IsDefined(typeof(T), result))
        {
            return result;
        }

        throw new JsonException($"Поле \"{field}\": неизвестное значение \"{value}\". Допустимо: {string.Join(", ", Enum.GetNames(typeof(T)))}.");
    }

    internal static JsonNode Str(string? s) => s is null ? JsonNull.Instance : new JsonString(s);

    internal static IEnumerable<T> Each<T>(JsonArray array, Func<JsonObject, T> read) => array.Objects.Select(read);
}
