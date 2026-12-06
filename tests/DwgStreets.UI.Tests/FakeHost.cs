using System.Collections.Generic;
using System.Linq;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;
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

    public (RoadTemplate Template, string? Section)? AppliedToLines { get; private set; }

    public List<(RoadTemplate Template, string Folder)> Saved { get; } = new();

    public List<TemplateEditorViewModel> Editors { get; } = new();

    public string? DefaultId { get; set; }

    public void RequestPickRoad() => PickRequests++;

    public void RequestApplyToLines(RoadTemplate template, string? section) => AppliedToLines = (template, section);

    public void RequestApply(string roadName, RoadTemplate template) => Applied = (roadName, template);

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

    public void ShowEditor(TemplateEditorViewModel editor) => Editors.Add(editor);
}
