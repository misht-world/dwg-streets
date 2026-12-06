using System;
using System.Collections.Generic;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

/// <summary>
/// Вспомогательные оси элементов: построение по профилю на основной оси и обратная проекция отредактированной оси
/// в профиль (SPEC v2 §3.1). Смещение профиля — от основной кромки проезжей части своей стороны, наружу — плюс.
/// </summary>
public static class ElementAxes
{
    /// <summary>Знаковое смещение основной кромки стороны от основной оси.</summary>
    public static double SignedEdge(Street street, Side side) =>
        (side == Side.Left ? 1 : -1) * StreetTemplates.EdgeOf(street.Template, side);

    /// <summary>Ось элемента на плане; <c>null</c> — элемент за пределами основной оси.</summary>
    public static Path2? Build(Path2 main, Street street, StreetElement element)
    {
        if (element.Profile.On(main.Length) is not { } span)
        {
            return null;
        }

        var sign = element.Side == Side.Left ? 1.0 : -1.0;
        var signed = (span.Offset * sign) + PiecewiseLinear.Constant(SignedEdge(street, element.Side));
        return VariableOffset.Build(main, signed, span.From, span.To);
    }

    /// <summary>Оси всех элементов улицы (id элемента → путь).</summary>
    public static IReadOnlyDictionary<string, Path2> BuildAll(Path2 main, Street street)
    {
        var result = new Dictionary<string, Path2>(StringComparer.Ordinal);
        foreach (var e in street.Elements)
        {
            if (Build(main, street, e) is { } path)
            {
                result[e.Id] = path;
            }
        }

        return result;
    }

    /// <summary>
    /// Профиль элемента по его оси <paramref name="drawn"/>, отредактированной на чертеже.
    /// Вырожденная ось — <see cref="GeometryException"/>.
    /// </summary>
    public static OffsetProfile ProfileFrom(Path2 main, Street street, StreetElement element, Path2 drawn)
    {
        var sign = element.Side == Side.Left ? 1.0 : -1.0;
        var edge = SignedEdge(street, element.Side);
        var samples = OffsetProfile.Sample(main, drawn).Select(p => new ProfilePoint(p.S, (p.Offset - edge) * sign));
        return OffsetProfile.FromSamples(samples, main.Length);
    }

    /// <summary>Улица с новым профилем элемента <paramref name="id"/>.</summary>
    public static Street WithProfile(Street street, string id, OffsetProfile profile) =>
        street with { Elements = street.Elements.Select(e => e.Id == id ? e with { Profile = profile } : e).ToList() };

    /// <summary>
    /// Улица после правки осей элементов на чертеже: id элемента → ось. Ось, которую нельзя спроецировать
    /// на основную, не меняет профиль — в <paramref name="warnings"/> сообщение.
    /// </summary>
    public static Street ApplyEdits(Path2 main, Street street, IReadOnlyDictionary<string, Path2> drawn, ICollection<string> warnings)
    {
        var result = street;
        foreach (var e in street.Elements)
        {
            if (!drawn.TryGetValue(e.Id, out var path))
            {
                continue;
            }

            try
            {
                result = WithProfile(result, e.Id, ProfileFrom(main, street, e, path));
            }
            catch (GeometryException ex)
            {
                warnings.Add($"ось элемента {e.Id} не легла на основную ось ({ex.Message}) — элемент не изменён");
            }
        }

        return result;
    }

    /// <summary>Улица без элементов <paramref name="ids"/>.</summary>
    public static Street Without(Street street, ICollection<string> ids) =>
        street with { Elements = street.Elements.Where(e => !ids.Contains(e.Id)).ToList() };

    /// <summary>Элементы без связи с осями на чертеже (копия улицы получает свои оси).</summary>
    public static Street Unlinked(Street street) =>
        street with { Elements = street.Elements.Select(e => e with { AxisHandle = null }).ToList() };
}
