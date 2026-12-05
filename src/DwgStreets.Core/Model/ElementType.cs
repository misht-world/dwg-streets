namespace DwgStreets.Core.Model;

/// <summary>Тип элемента поперечника (SPEC §4.1).</summary>
public enum ElementType
{
    /// <summary>Проезжая часть из полос.</summary>
    Carriageway,

    /// <summary>Разделительная полоса.</summary>
    Median,

    /// <summary>Газон / технический.</summary>
    Green,

    /// <summary>Тротуар.</summary>
    Sidewalk,

    /// <summary>Велодорожка.</summary>
    Bike,

    /// <summary>Обособленное трамвайное полотно.</summary>
    TramBed,

    /// <summary>Пустой отступ без контура.</summary>
    Gap,
}

/// <summary>Назначение полосы (SPEC §4.2).</summary>
public enum LaneUsage
{
    General,
    BusDedicated,
    BusShared,
    TramShared,
}

/// <summary>Сторона от оси по ходу пикетажа.</summary>
public enum Side
{
    Left,
    Right,
}
