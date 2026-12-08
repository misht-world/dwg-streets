using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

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

    /// <summary>
    /// Порядок вывода линий в блоке (снизу вверх): совпадающая граница видна на слое важнее — кромка проезжей части
    /// не прячется под линией газона, если газон между ней и велодорожкой почти нулевой. Маркеры проверок — сверху.
    /// </summary>
    public static int DrawRank(OutputLayer layer) => layer switch
    {
        OutputLayer.Green => 0,
        OutputLayer.Median => 1,
        OutputLayer.Tram => 2,
        OutputLayer.Sidewalk => 3,
        OutputLayer.Bike => 4,
        OutputLayer.Crossing => 5,
        OutputLayer.Stop => 6,
        OutputLayer.Lane or OutputLayer.LaneBus => 7,
        OutputLayer.Marking => 8,
        OutputLayer.Driveway or OutputLayer.DrivewayCurb => 9,
        OutputLayer.Carriageway => 10,
        OutputLayer.Check => 11,
        _ => 5,
    };

    /// <summary>Линии в порядке вывода (<see cref="DrawRank"/>); внутри слоя — исходный порядок.</summary>
    public static IEnumerable<OutputCurve> InDrawOrder(IEnumerable<OutputCurve> curves) => curves.OrderBy(c => DrawRank(c.Layer));
}
