using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

/// <summary>
/// Логический слой выходной геометрии (SPEC §6). Реальные имена и цвета слоёв задаёт layers.json в адаптере.
/// </summary>
public enum OutputLayer
{
    Carriageway,
    Lane,
    LaneBus,
    Median,
    Green,
    Sidewalk,
    Bike,
    Tram,
    Stop,
    Check,

    /// <summary>Кромки примыканий проездов и закругления.</summary>
    Driveway,

    /// <summary>Бортовой камень в створе примыкания — отделяет проезд от проезжей части.</summary>
    DrivewayCurb,

    /// <summary>Пунктир тротуара и велодорожки через въезд.</summary>
    Crossing,

    /// <summary>Разметка: зебра переходов, чёрточки велопереездов (линии с шириной).</summary>
    Marking,
}

public static class OutputLayers
{
    /// <summary>Слой контура элемента.</summary>
    public static OutputLayer EdgeOf(ElementType type) => type switch
    {
        ElementType.Carriageway => OutputLayer.Carriageway,
        ElementType.Median => OutputLayer.Median,
        ElementType.Green => OutputLayer.Green,
        ElementType.Sidewalk => OutputLayer.Sidewalk,
        ElementType.Bike => OutputLayer.Bike,
        ElementType.TramBed => OutputLayer.Tram,
        _ => OutputLayer.Green,
    };

    /// <summary>
    /// Приоритет при дедупликации: общая граница двух элементов уходит на слой более «важного».
    /// Проезжая часть важнее трамвая, далее разделительная, велодорожка, тротуар, газон.
    /// </summary>
    public static int Priority(ElementType type) => type switch
    {
        ElementType.Carriageway => 6,
        ElementType.TramBed => 5,
        ElementType.Median => 4,
        ElementType.Bike => 3,
        ElementType.Sidewalk => 2,
        ElementType.Green => 1,
        _ => 0,
    };
}
