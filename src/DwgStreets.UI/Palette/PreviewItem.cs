using System.Collections.Generic;
using System.Linq;
using DwgStreets.Core.Model;

namespace DwgStreets.UI.Palette;

/// <summary>Прямоугольник схемы поперечника.</summary>
public sealed record PreviewItem(double Width, string Color, string Label, bool IsAxis)
{
    /// <summary>
    /// Схема шаблона шириной <paramref name="width"/> px: левая сторона слева (снаружи → ось), ось 2 px,
    /// правая сторона (ось → наружу). Ширины — из элементов шаблона в масштабе.
    /// </summary>
    public static IReadOnlyList<PreviewItem> Of(RoadTemplate t, double width)
    {
        var result = new List<PreviewItem>();
        var total = t.TotalWidth;
        if (!(total > 0))
        {
            return result;
        }

        var scale = (width - 2) / total;
        foreach (var e in t.On(Side.Left).Reverse())
        {
            result.Add(new PreviewItem(e.TotalWidth * scale, Labels.ColorOf(e.Type), Labels.Of(e.Type), false));
        }

        result.Add(new PreviewItem(2, "#C0392B", "Ось", true));
        foreach (var e in t.On(Side.Right))
        {
            result.Add(new PreviewItem(e.TotalWidth * scale, Labels.ColorOf(e.Type), Labels.Of(e.Type), false));
        }

        return result;
    }
}
