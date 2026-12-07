using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Acad.Rebuild;
using SimpleRoad.Acad.Storage;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using CoreAlignment = SimpleRoad.Core.Geometry.Alignment;

namespace SimpleRoad.Acad.Commands;

/// <summary>Выбранная дорога: ось, модель и поперечник по длине.</summary>
internal sealed record PickedRoad(ObjectId AxisId, Street Street, CoreAlignment Alignment, CrossSection Section, double Elevation);

/// <summary>Выбор дороги: по оси или по её плану (блоку результата).</summary>
internal static class RoadPicker
{
    public static PickedRoad? Pick(Document doc, string prompt = "\nВыберите ось улицы или её план: ")
    {
        var ed = doc.Editor;
        var options = new PromptEntityOptions(prompt);
        options.SetRejectMessage("\nНужна ось улицы (полилиния) или план улицы (блок).");
        options.AddAllowedClass(typeof(Polyline), true);
        options.AddAllowedClass(typeof(BlockReference), true);
        var picked = ed.GetEntity(options);
        if (picked.Status != PromptStatus.OK)
        {
            return null;
        }

        using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
        var axisId = RoadService.MainAxisOf(tr, picked.ObjectId);
        var entity = tr.GetObject(picked.ObjectId, OpenMode.ForRead);
        if (entity is BlockReference block)
        {
            var handle = block.Handle.ToString();
            axisId = RoadService.AllAxes(doc.Database).FirstOrDefault(id =>
            {
                try
                {
                    return StreetStorage.Read(tr, tr.GetObject(id, OpenMode.ForRead))?.OutputBlockHandle == handle;
                }
                catch (JsonException)
                {
                    return false;
                }
            });
            if (axisId.IsNull)
            {
                ed.WriteMessage("\nЭтот блок не является планом дороги SimpleRoad.");
                return null;
            }
        }

        try
        {
            var axis = (Polyline)tr.GetObject(axisId, OpenMode.ForRead);
            var road = StreetStorage.Read(tr, axis);
            if (road is null)
            {
                ed.WriteMessage("\nЭто не ось дороги. Сначала SR_STREET.");
                return null;
            }

            var path = GeometryConvert.ToPath2(axis);
            var result = new PickedRoad(axisId, road, new CoreAlignment(path), CrossSection.Build(road, path.Length), axis.Elevation);
            tr.Commit();
            return result;
        }
        catch (System.Exception ex) when (ex is GeometryException or JsonException)
        {
            ed.WriteMessage("\nОшибка: " + ex.Message);
            return null;
        }
    }
}
