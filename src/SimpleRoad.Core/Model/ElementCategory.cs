using System.Collections.Generic;

namespace SimpleRoad.Core.Model;

/// <summary>
/// Категория элемента для ленты и палитры (пользователь, 2026-12-08): у каждой — своя кнопка и команда.
/// </summary>
public enum ElementCategory
{
    /// <summary>Доп. полоса, боковой проезд, полоса ОТ, карман.</summary>
    Lanes,

    /// <summary>Остановка, площадка, платформа трамвая.</summary>
    Stops,

    /// <summary>Поперечный тротуар (переход), велопереезд.</summary>
    Crossings,

    /// <summary>Стрелки манёвров.</summary>
    Arrows,

    /// <summary>Въезд с территории.</summary>
    Driveways,
}

public static class ElementCategories
{
    /// <summary>Порядок кнопок и групп палитры.</summary>
    public static readonly IReadOnlyList<ElementCategory> Order = new[]
    {
        ElementCategory.Lanes, ElementCategory.Stops, ElementCategory.Crossings, ElementCategory.Arrows, ElementCategory.Driveways,
    };

    public static ElementCategory Of(AttachKind kind) => kind switch
    {
        AttachKind.Stop or AttachKind.Platform or AttachKind.TramPlatform => ElementCategory.Stops,
        AttachKind.CrossSidewalk or AttachKind.BikeCrossing => ElementCategory.Crossings,
        AttachKind.Arrows => ElementCategory.Arrows,
        AttachKind.Driveway => ElementCategory.Driveways,
        _ => ElementCategory.Lanes,
    };

    /// <summary>Название категории (лента, палитра).</summary>
    public static string Title(ElementCategory category) => category switch
    {
        ElementCategory.Lanes => "Полосы",
        ElementCategory.Stops => "Остановки",
        ElementCategory.Crossings => "Переходы",
        ElementCategory.Arrows => "Стрелки",
        _ => "Въезд",
    };
}
