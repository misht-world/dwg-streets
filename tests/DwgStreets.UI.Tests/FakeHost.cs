using System.Collections.Generic;
using DwgStreets.Core.Model;
using DwgStreets.UI.Palette;

namespace DwgStreets.UI.Tests;

internal sealed class FakeHost : IPaletteHost
{
    public List<RoadTemplate> Templates { get; } = new()
    {
        new RoadTemplate("two", "Две полосы", new[]
        {
            TemplateElement.Carriageway(new Lane(3.5)),
            TemplateElement.Of(ElementType.Sidewalk, 2),
        }),
        new RoadTemplate("four", "Четыре полосы", new[]
        {
            TemplateElement.Of(ElementType.Median, 2),
            TemplateElement.Carriageway(new Lane(3.5), new Lane(3.5, LaneUsage.BusDedicated)),
            TemplateElement.Of(ElementType.Green, 3),
            new TemplateElement(ElementType.Bike, 2.5, bidirectional: true),
            TemplateElement.Of(ElementType.Sidewalk, 3),
        }),
    };

    public int PickRequests { get; private set; }

    public (string Name, RoadTemplate Template)? Applied { get; private set; }

    public List<RoadTemplate> Saved { get; } = new();

    public (IReadOnlyList<Region> Regions, IReadOnlyList<RoadEvent> Events)? AppliedEvents { get; private set; }

    public int ApplyEventsCount { get; private set; }

    public (double From, double To)? Shown { get; private set; }

    public void RequestPickRoad() => PickRequests++;

    public void RequestApplyEvents(IReadOnlyList<Region> regions, IReadOnlyList<RoadEvent> events)
    {
        AppliedEvents = (regions, events);
        ApplyEventsCount++;
    }

    public void RequestShow(double fromStation, double toStation) => Shown = (fromStation, toStation);

    public void RequestApply(string roadName, RoadTemplate template) => Applied = (roadName, template);

    public (IReadOnlyList<RoadTemplate> Templates, IReadOnlyList<string> Errors) LoadLibrary() => (Templates, new List<string>());

    public string SaveToLibrary(RoadTemplate template)
    {
        Saved.Add(template);
        return "C:\\fake\\" + template.Id + ".json";
    }
}
