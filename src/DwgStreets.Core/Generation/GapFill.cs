using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

/// <summary>
/// Заполнение промежутка между соседними элементами (SPEC v2 §2.3). Вычисляется, не хранится.
/// </summary>
public static class GapFill
{
    /// <summary>Промежуток меньше этого — элементы примыкают, заполнения нет, м.</summary>
    public const double MinGap = 0.1;

    /// <summary>Наименьший островок между полосами одного направления, м.</summary>
    public const double MinIsland = 0.75;

    /// <summary>
    /// Чем заполняется промежуток шириной <paramref name="width"/> между <paramref name="inner"/> (ближе к оси;
    /// <c>null</c> — ось) и <paramref name="outer"/>. <c>null</c> — без заполнения (примыкание или островок уже
    /// <see cref="MinIsland"/>).
    /// </summary>
    public static ElementType? Fill(ElementType? inner, ElementType? outer, double width)
    {
        if (width < MinGap)
        {
            return null;
        }

        if (inner == ElementType.Carriageway && outer == ElementType.Carriageway)
        {
            return width >= MinIsland ? ElementType.Median : null;
        }

        return ElementType.Green;
    }

    /// <summary>Наименьший отступ велодорожки от кромки проезжей части, м (SPEC §4).</summary>
    public const double MinBikeOffset = 0.75;

    /// <summary>Буфер двусторонней велодорожки до тротуара, м (SPEC §4: 2,5 = 1,0 + 1,0 + 0,5).</summary>
    public const double BikeBuffer = 0.5;

    /// <summary>Велодорожка ближе <see cref="MinBikeOffset"/> к проезжей части (но не наезжает) — предупреждение.</summary>
    public static bool IsBikeTooClose(ElementType? inner, ElementType? outer, double width) =>
        inner == ElementType.Carriageway && outer == ElementType.Bike && width > -MinGap && width < MinBikeOffset - Tolerance.Eps;

    /// <summary>Островок между полосами уже допустимого — предупреждение.</summary>
    public static bool IsNarrowIsland(ElementType? inner, ElementType? outer, double width) =>
        inner == ElementType.Carriageway && outer == ElementType.Carriageway && width >= MinGap && width < MinIsland;
}
