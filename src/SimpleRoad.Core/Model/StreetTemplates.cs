using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimpleRoad.Core.Geometry;

namespace SimpleRoad.Core.Model;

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

    /// <summary>
    /// Номинальные смещения осей обычных элементов улицы от основной кромки (id → смещение): по шаблону, с учётом
    /// положения оси элемента. Элемент не из шаблона — смещение начала его профиля.
    /// </summary>
    public static Dictionary<string, double> NominalOffsets(Street street)
    {
        var own = street.Elements.Where(e => !e.IsAttached && !e.IsCross).ToList();
        var defaults = Match(own, ElementsOf(street.Template));
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var e in own)
        {
            result[e.Id] = defaults.TryGetValue(e, out var d) ? d.Profile.Points[0].Offset + e.AxisFromCenter : e.Profile.Points[0].Offset;
        }

        return result;
    }

    /// <summary>Улица по шаблону: основная часть и элементы с осями по шаблону.</summary>
    public static Street NewStreet(string id, string name, RoadTemplate template) =>
        new(id, name, template) { Elements = ElementsOf(template) };

    /// <summary>
    /// Улица с другим шаблоном. Элементы сопоставляются по стороне и типу по порядку от оси: сопоставленный сохраняет
    /// id, ось на чертеже, выравнивание и режим соседей; профиль, изменённый пользователем, сохраняется, нетронутый —
    /// берётся из нового шаблона. Несопоставленные элементы старого шаблона удаляются, нового — добавляются.
    /// </summary>
    public static Street Reapply(Street street, RoadTemplate template)
    {
        var oldDefaults = Match(street.Elements, ElementsOf(street.Template));
        var fresh = ElementsOf(template);
        var pool = street.Elements.Where(e => !e.IsAttached && !e.IsCross).ToList();
        var result = new List<StreetElement>();
        foreach (var e in fresh)
        {
            var match = pool.FirstOrDefault(o => o.Side == e.Side && o.Type == e.Type);
            if (match is null)
            {
                result.Add(e with { Id = string.Empty });
                continue;
            }

            pool.Remove(match);
            var untouched = oldDefaults.TryGetValue(match, out var d) && SameProfile(d.Profile, match.Profile);
            result.Add(match with { Element = e.Element, Profile = untouched ? e.Profile : match.Profile });
        }

        // Доп. полосы и карманы не из шаблона — остаются.
        result.AddRange(street.Elements.Where(e => e.IsAttached || e.IsCross));
        for (var i = 0; i < result.Count; i++)
        {
            if (result[i].Id.Length == 0)
            {
                result[i] = result[i] with { Id = NextId(result, result[i].Side) };
            }
        }

        return street with { Template = template, Elements = result };
    }

    /// <summary>Элемент улицы → элемент шаблона той же стороны и типа (по порядку от оси).</summary>
    private static Dictionary<StreetElement, StreetElement> Match(IEnumerable<StreetElement> elements, IEnumerable<StreetElement> defaults)
    {
        var pool = defaults.ToList();
        var result = new Dictionary<StreetElement, StreetElement>();
        foreach (var e in elements)
        {
            if (pool.FirstOrDefault(d => d.Side == e.Side && d.Type == e.Type) is { } d)
            {
                pool.Remove(d);
                result[e] = d;
            }
        }

        return result;
    }

    /// <summary>Профили совпадают в пределах допуска геометрии.</summary>
    public static bool SameProfile(OffsetProfile a, OffsetProfile b) =>
        a.FromStart == b.FromStart && a.ToEnd == b.ToEnd && a.Points.Count == b.Points.Count
        && a.Points.Zip(b.Points, (x, y) => Math.Abs(x.S - y.S) <= Tolerance.Eps && Math.Abs(x.Offset - y.Offset) <= Tolerance.Eps
            && Math.Abs(x.Radius - y.Radius) <= Tolerance.Eps).All(v => v);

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
