using System;
using System.Collections.Generic;
using System.Globalization;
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

/// <summary>SF_ROAD — сделать полилинию осью дороги; SF_REBUILD — перестроить.</summary>
public sealed class RoadCommands
{
    [CommandMethod("DWGSTREETS", "SF_ROAD", CommandFlags.Modal)]
    public void Road()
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

        var library = Templates.Load();
        foreach (var error in library.Errors)
        {
            ed.WriteMessage("\nШаблон пропущен: " + error);
        }

        var templates = library.Templates;
        if (templates.Count == 0)
        {
            ed.WriteMessage($"\nНет шаблонов. Положите *.json в {DataPaths.UserTemplates}.");
            return;
        }

        ed.WriteMessage("\nШаблоны:");
        for (var i = 0; i < templates.Count; i++)
        {
            ed.WriteMessage(string.Format(CultureInfo.InvariantCulture, "\n  {0}. {1} — {2:0.##} м", i + 1, templates[i].Name, templates[i].TotalWidth));
        }

        var number = ed.GetInteger(new PromptIntegerOptions($"\nНомер шаблона <1>: ")
        {
            AllowNone = true,
            LowerLimit = 1,
            UpperLimit = templates.Count,
            DefaultValue = 1,
            UseDefaultValue = true,
        });
        if (number.Status != PromptStatus.OK)
        {
            return;
        }

        var template = templates[number.Value - 1];
        var nameResult = ed.GetString(new PromptStringOptions("\nНазвание улицы <Улица>: ") { AllowSpaces = true });
        if (nameResult.Status is not (PromptStatus.OK or PromptStatus.None))
        {
            return;
        }

        var name = string.IsNullOrWhiteSpace(nameResult.StringResult) ? "Улица" : nameResult.StringResult.Trim();
        var result = RoadService.Assign(doc, picked.Id, existing => existing is null
            ? new Road(Guid.NewGuid().ToString("D"), name, template)
            : existing with { Name = name, Template = template });
        if (result is not null)
        {
            ed.WriteMessage($"\nДорога «{result.Road.Name}»: шаблон «{template.Name}». Правка оси перестраивает план автоматически.");
        }
    }

    [CommandMethod("DWGSTREETS", "SF_REBUILD", CommandFlags.Modal | CommandFlags.UsePickSet)]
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
