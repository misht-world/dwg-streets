using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using SimpleRoad.Acad.Layers;
using SimpleRoad.Acad.Rebuild;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(SimpleRoad.Acad.Commands.CheckCommands))]

namespace SimpleRoad.Acad.Commands;

/// <summary>
/// SR_CHECK — перестроить все улицы с проверками и маркерами, показать все проблемы (номер — показать место); обычное
/// перестроение проверок не делает и маркеры улицы убирает. SR_CHECKCLEAR — скрыть маркеры (слой проверок выключается).
/// </summary>
public sealed class CheckCommands
{
    /// <summary>Высота вида при показе места, м.</summary>
    private const double ViewHeight = 40;

    [CommandMethod("SIMPLEROAD", "SR_CHECK", CommandFlags.Modal)]
    public void Check()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var ed = doc.Editor;
        IssueLog.Clear(doc.Database);
        using (IssueLog.Check())
        {
            RoadService.Rebuild(doc, RoadService.AllAxes(doc.Database));
        }

        SetLayerOn(doc, true);

        var rows = IssueLog.All(doc.Database)
            .SelectMany(e => e.Issues.OrderBy(i => i.Level).Select(i => (e.Title, Issue: i)))
            .ToList();
        var warnings = rows.Count(r => r.Issue.Level == IssueLevel.Warning);
        ed.WriteMessage($"\nПроверка: предупреждений {warnings}, сведений {rows.Count - warnings}.");
        for (var k = 0; k < rows.Count; k++)
        {
            var mark = rows[k].Issue.Level == IssueLevel.Info ? "i" : "!";
            ed.WriteMessage($"\n{k + 1,3}. [{mark}] {rows[k].Title}: {rows[k].Issue.Message}");
        }

        // Номер — показать место; Enter — выход.
        while (rows.Count > 0)
        {
            var options = new PromptIntegerOptions($"\nНомер, чтобы показать место (1–{rows.Count}) <выход>: ")
            {
                AllowNone = true,
                LowerLimit = 1,
                UpperLimit = rows.Count,
            };
            var answer = ed.GetInteger(options);
            if (answer.Status != PromptStatus.OK)
            {
                break;
            }

            if (rows[answer.Value - 1].Issue.At is { } at)
            {
                ShowPlace(doc, at);
            }
        }
    }

    [CommandMethod("SIMPLEROAD", "SR_CHECKCLEAR", CommandFlags.Modal)]
    public void Clear()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        SetLayerOn(doc, false);
        doc.Editor.WriteMessage("\nМаркеры проверок скрыты (SR_CHECK — показать снова).");
    }

    /// <summary>Вид по центру <paramref name="at"/> (высота 40 м), слой проверок включён.</summary>
    internal static void ShowPlace(Document doc, Vec2 at)
    {
        SetLayerOn(doc, true);
        var ed = doc.Editor;
        using var view = ed.GetCurrentView();
        var ratio = view.Height > 0 ? view.Width / view.Height : 1;
        // Мир → координаты вида (DCS): с учётом цели и поворота вида.
        var dcs = Matrix3d.Rotation(-view.ViewTwist, view.ViewDirection, view.Target)
                  * Matrix3d.Displacement(view.Target - Point3d.Origin)
                  * Matrix3d.PlaneToWorld(view.ViewDirection);
        var center = new Point3d(at.X, at.Y, 0).TransformBy(dcs.Inverse());
        view.CenterPoint = new Point2d(center.X, center.Y);
        view.Height = ViewHeight;
        view.Width = ViewHeight * ratio;
        ed.SetCurrentView(view);
    }

    private static void SetLayerOn(Document doc, bool on)
    {
        var config = LayerManager.LoadConfig(m => doc.Editor.WriteMessage(m));
        using var tr = doc.Database.TransactionManager.StartTransaction();
        var layer = (LayerTableRecord)tr.GetObject(LayerManager.Ensure(tr, doc.Database, config[OutputLayer.Check]), OpenMode.ForRead);
        if (layer.IsOff == on)
        {
            layer.UpgradeOpen();
            layer.IsOff = !on;
        }

        tr.Commit();
    }
}
