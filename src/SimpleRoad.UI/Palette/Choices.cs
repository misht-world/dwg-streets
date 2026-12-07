using System.Collections.Generic;
using SimpleRoad.Core.Model;

namespace SimpleRoad.UI.Palette;

/// <summary>Значение со подписью для выпадающих списков.</summary>
public sealed record Choice<T>(T Value, string Label);

/// <summary>Русские подписи и цвета элементов.</summary>
public static class Labels
{
    public static readonly IReadOnlyList<Choice<ElementType>> ElementTypes = new[]
    {
        new Choice<ElementType>(ElementType.Carriageway, "Проезжая часть"),
        new Choice<ElementType>(ElementType.Median, "Разделительная"),
        new Choice<ElementType>(ElementType.Green, "Газон"),
        new Choice<ElementType>(ElementType.Sidewalk, "Тротуар"),
        new Choice<ElementType>(ElementType.Bike, "Велодорожка"),
        new Choice<ElementType>(ElementType.TramBed, "Трамвайное полотно"),
        new Choice<ElementType>(ElementType.Gap, "Отступ"),
    };

    public static readonly IReadOnlyList<Choice<LaneUsage>> LaneUsages = new[]
    {
        new Choice<LaneUsage>(LaneUsage.General, "Общая"),
        new Choice<LaneUsage>(LaneUsage.BusDedicated, "Выделенная ОТ"),
        new Choice<LaneUsage>(LaneUsage.BusShared, "Совмещённая ОТ"),
        new Choice<LaneUsage>(LaneUsage.TramShared, "Трамвай на полосе"),
    };

    public static string Of(ElementType type) => type switch
    {
        ElementType.Carriageway => "Проезжая часть",
        ElementType.Median => "Разделительная",
        ElementType.Green => "Газон",
        ElementType.Sidewalk => "Тротуар",
        ElementType.Bike => "Велодорожка",
        ElementType.TramBed => "Трамвай",
        _ => "Отступ",
    };

    /// <summary>Цвет элемента на схеме поперечника (как в SVG-снапшотах).</summary>
    public static string ColorOf(ElementType type) => type switch
    {
        ElementType.Carriageway => "#B3B6BA",
        ElementType.Median => "#A9D8B8",
        ElementType.Green => "#7FD39B",
        ElementType.Sidewalk => "#F2CFAE",
        ElementType.Bike => "#EE9A92",
        ElementType.TramBed => "#C39BD3",
        _ => "#FFFFFF",
    };
}
