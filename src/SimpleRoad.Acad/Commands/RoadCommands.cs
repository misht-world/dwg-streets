using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using SimpleRoad.Acad.Layers;
using SimpleRoad.Acad.Rebuild;
using SimpleRoad.Acad.Storage;
using SimpleRoad.Core.Model;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(SimpleRoad.Acad.Commands.RoadCommands))]

namespace SimpleRoad.Acad.Commands;

/// <summary>
/// SR_STREET — нарисовать ось (как PLINE) или выбрать полилинию → улица по шаблону по умолчанию, без вопросов (шаблон и
/// поперечник меняются в палитре);
/// SR_REBUILD — перестроить; SR_AXES — показать / скрыть оси элементов.
/// </summary>
public sealed class RoadCommands
{
    [CommandMethod("SIMPLEROAD", "SR_STREET", CommandFlags.Modal | CommandFlags.UsePickSet | CommandFlags.Redraw)]
    public void Street()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var ed = doc.Editor;

        // Выделенная заранее полилиния — она и станет улицей.
        var implied = ed.SelectImplied();
        if (implied.Status == PromptStatus.OK && implied.Value.GetObjectIds().FirstOrDefault(IsPolyline) is { IsNull: false } pre)
        {
            Assign(doc, pre);
            return;
        }

        // Иначе — рисовать ось сразу (как PLINE: дуги, привязки, «Отменить»), «Выбрать» — готовую полилинию.
        var start = new PromptPointOptions("\nНачальная точка оси улицы или [Выбрать]: ", "Выбрать") { AllowNone = false };
        var first = ed.GetPoint(start);
        if (first.Status == PromptStatus.Keyword)
        {
            var picked = AxisPicker.Pick(doc, "\nВыберите полилинию оси улицы: ");
            if (picked is not null)
            {
                Assign(doc, picked.Id);
            }

            return;
        }

        if (first.Status != PromptStatus.OK || Draw(doc, first.Value) is not { IsNull: false } drawn)
        {
            return;
        }

        Assign(doc, drawn);
    }

    /// <summary>
    /// Ось рисуется обычной командой PLINE от точки <paramref name="from"/> (координаты ПСК); возвращает новую
    /// полилинию или <c>ObjectId.Null</c>, если ничего не нарисовано (меньше двух точек, отмена).
    /// </summary>
    private static ObjectId Draw(Document doc, Point3d from)
    {
        var ed = doc.Editor;
        var before = Autodesk.AutoCAD.Internal.Utils.EntLast();
        try
        {
            ed.Command("_.PLINE", from);
            while (((short)AcApp.GetSystemVariable("CMDACTIVE") & 1) == 1)
            {
                ed.Command(Editor.PauseToken);
            }
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            // Esc посреди PLINE: нарисованное остаётся, проверяем ниже.
        }

        var last = Autodesk.AutoCAD.Internal.Utils.EntLast();
        return last != before && IsPolyline(last) ? last : ObjectId.Null;
    }

    private static bool IsPolyline(ObjectId id) => !id.IsNull && id.ObjectClass.IsDerivedFrom(RXObject.GetClass(typeof(Polyline)));

    /// <summary>Полилиния → улица по шаблону по умолчанию; затем она выделена (палитра показывает улицу).</summary>
    private static void Assign(Document doc, ObjectId id)
    {
        var ed = doc.Editor;
        using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            var polyline = (Polyline)tr.GetObject(id, OpenMode.ForRead);
            if (AxisTag.Read(polyline) is not null)
            {
                ed.WriteMessage("\nЭто ось элемента улицы. Выберите основную ось.");
                return;
            }

            if (StreetStorage.HasRoad(tr, polyline))
            {
                ed.WriteMessage("\nЭто уже улица. Шаблон и поперечник меняются в палитре (SR_PALETTE).");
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

        var result = RoadService.Assign(doc, id, _ => StreetTemplates.NewStreet(Guid.NewGuid().ToString("D"), "Улица", template) with { CategoryId = library.SectionOf(template.Id), IsPassage = library.IsPassage(template.Id) });
        if (result is not null)
        {
            ed.WriteMessage($"\nУлица по шаблону «{template.Name}». Шаблон и поперечник — в палитре (SR_PALETTE); правка любой оси перестраивает план.");
            ed.SetImpliedSelection(new[] { id });
        }
    }

    [CommandMethod("SIMPLEROAD", "SR_AXES", CommandFlags.Modal)]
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

    [CommandMethod("SIMPLEROAD", "SR_REBUILD", CommandFlags.Modal | CommandFlags.UsePickSet)]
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
