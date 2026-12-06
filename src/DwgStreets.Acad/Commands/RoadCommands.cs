using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using DwgStreets.Acad.Layers;
using DwgStreets.Acad.Rebuild;
using DwgStreets.Acad.Storage;
using DwgStreets.Core.Model;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(DwgStreets.Acad.Commands.RoadCommands))]

namespace DwgStreets.Acad.Commands;

/// <summary>
/// DS_STREET — полилиния → улица по шаблону по умолчанию, без вопросов (шаблон и поперечник меняются в палитре);
/// DS_REBUILD — перестроить; DS_AXES — показать / скрыть оси элементов.
/// </summary>
public sealed class RoadCommands
{
    [CommandMethod("DWGSTREETS", "DS_STREET", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void Street()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var ed = doc.Editor;
        var picked = AxisPicker.Pick(doc, "\nВыберите полилинию оси улицы: ");
        if (picked is null)
        {
            return;
        }

        using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            var polyline = (Polyline)tr.GetObject(picked.Id, OpenMode.ForRead);
            if (AxisTag.Read(polyline) is not null)
            {
                ed.WriteMessage("\nЭто ось элемента улицы. Выберите основную ось.");
                return;
            }

            if (StreetStorage.HasRoad(tr, polyline))
            {
                ed.WriteMessage("\nЭто уже улица. Шаблон и поперечник меняются в палитре (DS_PALETTE).");
                return;
            }
        }

        var library = Templates.Load();
        foreach (var error in library.Errors)
        {
            ed.WriteMessage("\nШаблон пропущен: " + error);
        }

        var template = PresetStore.Load(m => ed.WriteMessage(m)).DefaultTemplate(library.Templates);
        if (template is null)
        {
            ed.WriteMessage($"\nНет шаблонов. Положите *.json в {DataPaths.UserTemplates}.");
            return;
        }

        var result = RoadService.Assign(doc, picked.Id, _ => StreetTemplates.NewStreet(Guid.NewGuid().ToString("D"), "Улица", template) with { CategoryId = library.SectionOf(template.Id) });
        if (result is not null)
        {
            ed.WriteMessage($"\nУлица по шаблону «{template.Name}». Шаблон и поперечник — в палитре (DS_PALETTE); правка любой оси перестраивает план.");
        }
    }

    [CommandMethod("DWGSTREETS", "DS_AXES", CommandFlags.Modal)]
    public void Axes()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var config = LayerManager.LoadConfig(m => doc.Editor.WriteMessage(m));
        using var tr = doc.Database.TransactionManager.StartTransaction();
        var layer = (LayerTableRecord)tr.GetObject(LayerManager.Ensure(tr, doc.Database, config.Axes), OpenMode.ForWrite);
        layer.IsOff = !layer.IsOff;
        tr.Commit();
        doc.Editor.WriteMessage(layer.IsOff ? "\nОси элементов скрыты." : "\nОси элементов показаны.");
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
