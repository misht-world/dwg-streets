using DwgStreets.Core.Model;

namespace DwgStreets.Core.Tests.Generation;

/// <summary>Шаблоны для тестов. Ширины условные, это не нормы.</summary>
internal static class SampleTemplates
{
    /// <summary>Разделительная 4 м (по 2 на сторону), 2 полосы (вторая — выделенная ОТ), газон, велодорожка, тротуар.</summary>
    public static RoadTemplate FourLane() => new(
        "4lane",
        "4 полосы",
        new[]
        {
            TemplateElement.Of(ElementType.Median, 2),
            TemplateElement.Carriageway(new Lane(3.5), new Lane(3.5, LaneUsage.BusDedicated)),
            TemplateElement.Of(ElementType.Green, 3),
            new TemplateElement(ElementType.Bike, 2.5, bidirectional: true),
            TemplateElement.Of(ElementType.Sidewalk, 3),
        });

    /// <summary>По полосе в каждую сторону без разделительной, газон, тротуар.</summary>
    public static RoadTemplate TwoLane() => new(
        "2lane",
        "2 полосы",
        new[]
        {
            TemplateElement.Carriageway(new Lane(3.5)),
            TemplateElement.Of(ElementType.Green, 2),
            TemplateElement.Of(ElementType.Sidewalk, 2.25),
        });

    /// <summary>Несимметричный: слева трамвайное полотно и проезжая часть, справа проезжая часть с трамваем на полосе и отступ.</summary>
    public static RoadTemplate Asymmetric() => new(
        "asym",
        "Несимметричный",
        new[]
        {
            new TemplateElement(ElementType.TramBed, 7, trackSpacing: 3),
            TemplateElement.Carriageway(new Lane(3.5), new Lane(3.5)),
            TemplateElement.Of(ElementType.Sidewalk, 4),
        },
        new[]
        {
            TemplateElement.Carriageway(new Lane(3.5, LaneUsage.TramShared), new Lane(3.5)),
            TemplateElement.Of(ElementType.Gap, 1.5),
            TemplateElement.Of(ElementType.Sidewalk, 3),
        },
        symmetric: false);
}
