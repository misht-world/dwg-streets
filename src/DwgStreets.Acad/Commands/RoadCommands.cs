using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using DwgStreets.Acad.Rebuild;
using DwgStreets.Acad.Storage;
using DwgStreets.Core.Model;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(DwgStreets.Acad.Commands.RoadCommands))]

namespace DwgStreets.Acad.Commands;

/// <summary>DS_STREET — сделать полилинию осью дороги; DS_REBUILD — перестроить.</summary>
public sealed class RoadCommands
{
    [CommandMethod("DWGSTREETS", "DS_STREET", CommandFlags.Modal)]
    public void Street()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var ed = doc.Editor;
        var picked = AxisPicker.Pick(doc, "\nВыберите полилинию оси: ");
        if (picked is null)
        {
            return;
        }

        var template = TemplatePicker.Pick(ed);
        if (template is null)
        {
            return;
        }

        var nameResult = ed.GetString(new PromptStringOptions("\nНазвание улицы <Улица>: ") { AllowSpaces = true });
        if (nameResult.Status is not (PromptStatus.OK or PromptStatus.None))
        {
            return;
        }

        var name = string.IsNullOrWhiteSpace(nameResult.StringResult) ? "Улица" : nameResult.StringResult.Trim();
        var result = RoadService.Assign(doc, picked.Id, existing => existing is null
            ? new Street(Guid.NewGuid().ToString("D"), name, template)
            : existing with { Name = name, Template = template });
        if (result is not null)
        {
            ed.WriteMessage($"\nДорога «{result.Street.Name}»: шаблон «{template.Name}». Правка оси перестраивает план автоматически.");
        }
    }

    [CommandMethod("DWGSTREETS", "DS_REBUILD", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void Rebuild()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var ed = doc.Editor;
        var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "LWPOLYLINE") });
        var options = new PromptSelectionOptions { MessageForAdding = "\nВыберите оси дорог или Enter — все: " };
        var selection = ed.GetSelection(options, filter);
        IEnumerable<ObjectId> ids = selection.Status switch
        {
            PromptStatus.OK => selection.Value.GetObjectIds(),
            PromptStatus.Error or PromptStatus.None => RoadService.AllAxes(doc.Database),
            _ => Array.Empty<ObjectId>(),
        };
        var list = ids.ToList();
        if (selection.Status is PromptStatus.Cancel)
        {
            return;
        }

        RoadService.Rebuild(doc, list);
        ed.WriteMessage($"\nПерестроено осей: {list.Count}.");
    }
}
