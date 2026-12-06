using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Serialization;

namespace DwgStreets.Core.Model;

/// <summary>
/// Шаблон присоединённого элемента (data/elements/*.json, SPEC v2 §6): ширина, отгоны, соседи, положение оси.
/// <see cref="Length"/> — длина полной ширины (карман); у доп. полосы она задаётся щелчками.
/// </summary>
public sealed record ElementTemplate(
    string Id,
    string Name,
    AttachKind Kind,
    double Width,
    double TaperIn,
    double TaperOut,
    double? Length,
    NeighborMode Neighbors,
    Justification Justification)
{
    /// <summary>Щелчок ближе этого к концу основной оси — элемент идёт до конца без отгона, м.</summary>
    public const double EndClickSnap = 1.0;

    public static ElementTemplate Parse(string json)
    {
        var o = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("Шаблон элемента: ожидается объект.");
        var t = new ElementTemplate(
            o.String("id"),
            o.OptString("name") ?? o.String("id"),
            ModelJson.ParseEnum<AttachKind>(o.String("kind"), "kind"),
            o.Number("width"),
            o.OptNumber("taperIn", 0),
            o.OptNumber("taperOut", 0),
            o.Has("length") ? o.Number("length") : null,
            ModelJson.ParseEnum<NeighborMode>(o.OptString("neighbors") ?? "Displace", "neighbors"),
            ModelJson.ParseEnum<Justification>(o.OptString("justification") ?? "Center", "justification"));
        if (t.Width <= 0 || t.TaperIn < 0 || t.TaperOut < 0 || t.Length is <= 0)
        {
            throw new JsonException($"Шаблон элемента {t.Id}: ширина и длины должны быть больше 0.");
        }

        if (t.Kind == AttachKind.Pocket && t.Length is null)
        {
            throw new JsonException($"Шаблон элемента {t.Id}: у кармана нужна длина площадки (length).");
        }

        return t;
    }

    /// <summary>Шаблоны из папок по порядку (более поздний с тем же id заменяет прежний); ошибки — в <paramref name="errors"/>.</summary>
    public static IReadOnlyList<ElementTemplate> Load(ICollection<string> errors, params string[] directories)
    {
        var result = new Dictionary<string, ElementTemplate>(StringComparer.Ordinal);
        foreach (var dir in directories.Where(Directory.Exists))
        {
            foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var t = Parse(File.ReadAllText(file));
                    result[t.Id] = t;
                }
                catch (JsonException ex)
                {
                    errors.Add($"{file}: {ex.Message}");
                }
            }
        }

        return result.Values.OrderBy(t => t.Kind).ThenBy(t => t.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>
    /// Новый элемент улицы. Доп. полоса — между <paramref name="s0"/> и <paramref name="s1"/> с отгонами внутри
    /// (щелчок у конца основной оси — до конца без отгона). Карман — от <paramref name="s0"/> по движению на своей
    /// стороне (правостороннее: справа — по ходу оси, слева — против). Не помещается — <see cref="GeometryException"/>.
    /// </summary>
    public StreetElement Create(Street street, Side side, double length, double s0, double? s1 = null)
    {
        var w = Width;
        List<ProfilePoint> points;
        bool fromStart = false, toEnd = false;
        if (Kind == AttachKind.ExtraLane)
        {
            var a = Math.Max(0, Math.Min(s0, s1 ?? s0));
            var b = Math.Min(length, Math.Max(s0, s1 ?? s0));
            fromStart = a <= EndClickSnap;
            toEnd = b >= length - EndClickSnap;
            a = fromStart ? 0 : a;
            b = toEnd ? length : b;
            var tin = fromStart ? 0 : TaperIn;
            var tout = toEnd ? 0 : TaperOut;
            if (b - a <= tin + tout + Tolerance.Eps)
            {
                throw new GeometryException($"{Name}: между точками {b - a:0.#} м, а отгоны — {tin + tout:0.#} м. Укажите точки дальше друг от друга.");
            }

            points = new List<ProfilePoint> { new(a, tin > 0 ? 0 : w), new(a + tin, w), new(b - tout, w), new(b, tout > 0 ? 0 : w) };
        }
        else
        {
            var dir = side == Side.Right ? 1.0 : -1.0;
            var full = Length ?? 0;
            var xs = new[] { s0, s0 + (dir * TaperIn), s0 + (dir * (TaperIn + full)), s0 + (dir * (TaperIn + full + TaperOut)) };
            if (xs.Any(x => x < -Tolerance.Eps || x > length + Tolerance.Eps))
            {
                throw new GeometryException($"{Name} длиной {TaperIn + full + TaperOut:0.#} м не помещается до конца улицы.");
            }

            points = new List<ProfilePoint> { new(xs[0], 0), new(xs[1], w), new(xs[2], w), new(xs[3], 0) };
        }

        var distinct = points.GroupBy(p => Math.Round(p.S, 9)).Select(g => g.First()).ToList();
        return new StreetElement(StreetTemplates.NextId(street.Elements, side), side, TemplateElement.Carriageway(new Lane(w)), new OffsetProfile(distinct, fromStart, toEnd))
        {
            Attach = Kind,
            Neighbors = Neighbors,
            Justification = Justification,
        };
    }
}
