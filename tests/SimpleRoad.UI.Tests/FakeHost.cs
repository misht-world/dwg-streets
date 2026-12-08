using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.UI.Palette;

namespace SimpleRoad.UI.Tests;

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

    public (RoadTemplate Template, string? Section)? AppliedToLines { get; private set; }

    public List<(RoadTemplate Template, string Folder)> Saved { get; } = new();

    public string? DefaultId { get; set; }

    public void RequestPickRoad() => PickRequests++;

    public int StreetRequests { get; private set; }

    public void ShowStreet() => StreetRequests++;

    public List<string> Deleted { get; } = new();

    public void RequestDeleteElement(string elementId) => Deleted.Add(elementId);

    public void RequestApplyToLines(RoadTemplate template, string? section) => AppliedToLines = (template, section);

    public void RequestApply(string roadName, RoadTemplate template)
    {
        Applied = (roadName, template);
        ApplyCount++;
    }

    public int ApplyCount { get; private set; }

    /// <summary>Магистральные — «четыре», местные — «две» и сохранённые, проезды — пусто.</summary>
    public (IReadOnlyList<TemplateSection> Sections, IReadOnlyList<string> Errors) LoadLibrary() => (
        new[]
        {
            new TemplateSection("Магистральные", "1 Магистральные", new[] { Templates[1] }),
            new TemplateSection("Местные", "2 Местные", new[] { Templates[0] }.Concat(Saved.Where(s => s.Folder == "2 Местные").Select(s => s.Template)).ToList()),
            new TemplateSection("Проезды", "3 Проезды", new RoadTemplate[0]),
        },
        new List<string>());

    public string? LoadDefaultTemplateId() => DefaultId;

    public void SaveDefaultTemplate(string templateId) => DefaultId = templateId;

    public string SaveToLibrary(RoadTemplate template, string sectionFolder)
    {
        Saved.Add((template, sectionFolder));
        return "C:\\fake\\" + sectionFolder + "\\" + template.Id + ".json";
    }

    public List<ElementTemplate> Elements { get; } = new()
    {
        new ElementTemplate("extra_lane", "Доп. полоса", AttachKind.ExtraLane, 3.5, 30, 30, null, NeighborMode.Displace, Justification.Center),
        new ElementTemplate("pocket", "Карман", AttachKind.Pocket, 2.75, 20, 10, 20, NeighborMode.FillGreen, Justification.Center),
        new ElementTemplate("stop_platform", "Площадка", AttachKind.Platform, 4, 0, 0, 20, NeighborMode.Wrap, Justification.Center),
        new ElementTemplate("side_road", "Боковой проезд", AttachKind.SideRoad, 7, 0, 0, null, NeighborMode.Wrap, Justification.Center) { Island = 3, TurnoutAngle = 145 },
        new ElementTemplate("driveway", "Въезд", AttachKind.Driveway, 6, 0, 0, null, NeighborMode.Displace, Justification.Center) { CornerRadius = 6, Cut = 3 },
        new ElementTemplate("cross_sidewalk", "Поперечный тротуар", AttachKind.CrossSidewalk, 3, 0, 0, null, NeighborMode.Displace, Justification.Center) { Cut = 1 },
    };

    public ElementTemplate? Adding { get; private set; }

    public List<(string Id, Func<Street, Street> Change)> Edits { get; } = new();

    public (IReadOnlyList<ElementTemplate> Templates, IReadOnlyList<string> Errors) LoadElements() => (Elements, new List<string>());

    public void RequestAddElement(ElementTemplate template, ElementAddOptions? options = null) =>
        (Adding, AddingOptions) = (template, options);

    public ElementAddOptions? AddingOptions { get; private set; }

    public void RequestEditElement(string elementId, Func<Street, Street> change) => Edits.Add((elementId, change));

    public List<(string Id, Func<Junction, Junction> Change)> JunctionEdits { get; } = new();

    public void RequestJunctionEdit(string junctionId, Func<Junction, Junction> change) => JunctionEdits.Add((junctionId, change));

    public List<string> TramTurnRequests { get; } = new();

    public void RequestTramTurn(string junctionId) => TramTurnRequests.Add(junctionId);

    public List<string> DeletedJunctions { get; } = new();

    public void RequestDeleteJunction(string junctionId) => DeletedJunctions.Add(junctionId);

    public List<(string Id, string Corner)> Highlighted { get; } = new();

    public void HighlightCorner(string junctionId, string cornerKey) => Highlighted.Add((junctionId, cornerKey));

    public List<Vec2> Shown { get; } = new();

    public void ShowPlace(Vec2 at) => Shown.Add(at);
}
