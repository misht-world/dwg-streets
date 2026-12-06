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
        var signed = (FromEdge(street, element, span, main.Length) * sign) + PiecewiseLinear.Constant(SignedEdge(street, element.Side));
        return VariableOffset.Build(main, signed, span.From, span.To);
    }

    /// <summary>
    /// Смещение оси от основной кромки наружу: обычный элемент — профиль плюс сдвиг от доп. полос; присоединённый —
    /// ширина нижележащих присоединённых плюс доля своей ширины (<see cref="StreetElement.OutwardFraction"/>).
    /// </summary>
    private static PiecewiseLinear FromEdge(Street street, StreetElement element, ProfileSpan span, double length) =>
        element.IsAttached
            ? Attached.Below(street, element, length) + (span.Offset * element.OutwardFraction)
            : Attached.Displacement(street, element.Side, length) + span.Offset;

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
        var length = main.Length;
        var samples = OffsetProfile.Sample(main, drawn);
        if (!element.IsAttached)
        {
            var shift = Attached.Displacement(street, element.Side, length);
            return OffsetProfile.FromSamples(samples.Select(p => new ProfilePoint(p.S, ((p.Offset - edge) * sign) - shift.At(p.S))), length);
        }

        var below = Attached.Below(street, element, length);
        var f = element.OutwardFraction;
        if (f > 0)
        {
            // Погрешность на чертеже — та же, что у обычных осей: в ширине она делится на долю f.
            return OffsetProfile.FromSamples(
                samples.Select(p => new ProfilePoint(p.S, Math.Max(0, (((p.Offset - edge) * sign) - below.At(p.S)) / f))),
                length,
                OffsetProfile.SimplifyTolerance / f);
        }

        // Ось по внутренней кромке лежит на кромке проезжей части: ширину по ней не узнать. Берутся только концы оси —
        // профиль сдвигается и растягивается между ними, длины отгонов сохраняются.
        return Stretched(element.Profile, length, samples.Min(p => p.S), samples.Max(p => p.S));
    }

    /// <summary>
    /// Профиль присоединённого элемента с новыми концами [<paramref name="from"/>, <paramref name="to"/>]: отгоны у концов
    /// сохраняют длину, средний участок растягивается.
    /// </summary>
    public static OffsetProfile Stretched(OffsetProfile profile, double length, double from, double to)
    {
        var old = profile.On(length) ?? throw new GeometryException("Элемент за пределами основной оси.");
        var pts = profile.Points.Select(p => p with { S = Math.Min(Math.Max(p.S, old.From), old.To) }).ToList();
        pts[0] = pts[0] with { S = old.From };
        pts[pts.Count - 1] = pts[pts.Count - 1] with { S = old.To };
        if (to - from <= Tolerance.Eps)
        {
            throw new GeometryException("Ось элемента вырождена.");
        }

        // Первый и последний отгоны (до первой и после последней точки полной ширины) — на месте у своих концов.
        var max = pts.Max(p => p.Offset);
        var firstFull = pts.FindIndex(p => p.Offset >= max - Tolerance.Eps);
        var lastFull = pts.FindLastIndex(p => p.Offset >= max - Tolerance.Eps);
        var result = new List<ProfilePoint>();
        for (var i = 0; i < pts.Count; i++)
        {
            var s = i <= firstFull ? from + (pts[i].S - old.From)
                : i >= lastFull ? to - (old.To - pts[i].S)
                : from + ((pts[i].S - old.From) * (to - from) / (old.To - old.From));
            result.Add(pts[i] with { S = Math.Min(Math.Max(s, from), to) });
        }

        var anchoredStart = profile.FromStart && from <= OffsetProfile.EndSnap;
        var anchoredEnd = profile.ToEnd && to >= length - OffsetProfile.EndSnap;
        return new OffsetProfile(result, anchoredStart, anchoredEnd);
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
