using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DwgStreets.Core.Geometry;

namespace DwgStreets.Core.Model;

/// <summary>Шаблон поперечника как стартовая раскладка улицы (SPEC v2 §2.1).</summary>
public static class StreetTemplates
{
    /// <summary>
    /// Основная часть стороны: элементы шаблона от оси до крайней проезжей части включительно
    /// (без проезжей части — пусто, основная кромка — ось).
    /// </summary>
    public static IReadOnlyList<TemplateElement> CoreOf(RoadTemplate template, Side side)
    {
        var elements = template.On(side);
        var last = -1;
        for (var i = 0; i < elements.Count; i++)
        {
            if (elements[i].Type == ElementType.Carriageway)
            {
                last = i;
            }
        }

        return elements.Take(last + 1).ToList();
    }

    /// <summary>Расстояние от оси до основной кромки проезжей части, м.</summary>
    public static double EdgeOf(RoadTemplate template, Side side) => CoreOf(template, side).Sum(e => e.TotalWidth);

    /// <summary>Типы, которые в v2 не элементы, а заполнение промежутков.</summary>
    public static bool IsFill(ElementType type) => type is ElementType.Green or ElementType.Gap or ElementType.Median;

    /// <summary>
    /// Элементы со своими осями по шаблону: всё снаружи основной части, кроме заполнения. Ось — по центру элемента,
    /// с постоянным смещением по всей основной оси (концы привязаны к концам оси).
    /// </summary>
    public static IReadOnlyList<StreetElement> ElementsOf(RoadTemplate template)
    {
        var result = new List<StreetElement>();
        foreach (var side in new[] { Side.Left, Side.Right })
        {
            var elements = template.On(side);
            var distance = 0.0;
            for (var i = CoreOf(template, side).Count; i < elements.Count; i++)
            {
                var e = elements[i];
                if (!IsFill(e.Type))
                {
                    var id = string.Format(CultureInfo.InvariantCulture, "{0}{1}", side == Side.Left ? "L" : "R", result.Count(r => r.Side == side) + 1);
                    result.Add(new StreetElement(id, side, e, OffsetProfile.Constant(distance + (e.Width / 2))));
                }

                distance += e.TotalWidth;
            }
        }

        return result;
    }

    /// <summary>Улица по шаблону: основная часть и элементы с осями по шаблону.</summary>
    public static Street NewStreet(string id, string name, RoadTemplate template) =>
        new(id, name, template) { Elements = ElementsOf(template) };

    /// <summary>Новый id элемента стороны, не занятый в <paramref name="existing"/>.</summary>
    public static string NextId(IEnumerable<StreetElement> existing, Side side)
    {
        var prefix = side == Side.Left ? "L" : "R";
        var used = new HashSet<string>(existing.Select(e => e.Id), StringComparer.Ordinal);
        for (var n = 1; ; n++)
        {
            var id = prefix + n.ToString(CultureInfo.InvariantCulture);
            if (!used.Contains(id))
            {
                return id;
            }
        }
    }
}
