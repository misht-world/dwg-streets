using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Core.Geometry;

namespace SimpleRoad.Acad.Commands;

/// <summary>Выбранная полилиния-ось: её id, геометрия Core и отметка.</summary>
internal sealed record PickedAxis(ObjectId Id, Path2 Path, double Elevation);

/// <summary>Общий выбор полилинии-оси для команд.</summary>
internal static class AxisPicker
{
    public static PickedAxis? Pick(Document doc, string prompt)
    {
        var ed = doc.Editor;
        var options = new PromptEntityOptions(prompt);
        options.SetRejectMessage("\nНужна полилиния (LWPOLYLINE).");
        options.AddAllowedClass(typeof(Polyline), true);
        var picked = ed.GetEntity(options);
        if (picked.Status != PromptStatus.OK)
        {
            return null;
        }

        using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
        var polyline = (Polyline)tr.GetObject(picked.ObjectId, OpenMode.ForRead);
        try
        {
            var result = new PickedAxis(picked.ObjectId, GeometryConvert.ToPath2(polyline), polyline.Elevation);
            tr.Commit();
            return result;
        }
        catch (GeometryException ex)
        {
            ed.WriteMessage("\nОшибка: " + ex.Message);
            return null;
        }
    }
}
