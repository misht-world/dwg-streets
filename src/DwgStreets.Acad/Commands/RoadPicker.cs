using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using DwgStreets.Acad.Convert;
using DwgStreets.Acad.Rebuild;
using DwgStreets.Acad.Storage;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;
using CoreAlignment = DwgStreets.Core.Geometry.Alignment;

namespace DwgStreets.Acad.Commands;

/// <summary>Выбранная дорога: ось, модель, пикетаж и поперечник по длине.</summary>
internal sealed record PickedRoad(ObjectId AxisId, Road Road, CoreAlignment Alignment, CrossSection Section, double Elevation)
{
    /// <summary>Расстояние от начала оси для пикета.</summary>
    public double Distance(double station) => station - Road.StationStart;
}

/// <summary>Выбор дороги: по оси или по её плану (блоку результата).</summary>
internal static class RoadPicker
{
    public static PickedRoad? Pick(Document doc, string prompt = "\nВыберите ось дороги или её план: ")
    {
        var ed = doc.Editor;
        var options = new PromptEntityOptions(prompt);
        options.SetRejectMessage("\nНужна ось дороги (полилиния) или план дороги (блок).");
        options.AddAllowedClass(typeof(Polyline), true);
        options.AddAllowedClass(typeof(BlockReference), true);
        var picked = ed.GetEntity(options);
        if (picked.Status != PromptStatus.OK)
        {
            return null;
        }

        var axisId = picked.ObjectId;
        using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
        var entity = tr.GetObject(picked.ObjectId, OpenMode.ForRead);
        if (entity is BlockReference block)
        {
            var handle = block.Handle.ToString();
            axisId = RoadService.AllAxes(doc.Database).FirstOrDefault(id =>
            {
                try
                {
                    return RoadStorage.Read(tr, tr.GetObject(id, OpenMode.ForRead))?.OutputBlockHandle == handle;
                }
                catch (JsonException)
                {
                    return false;
                }
            });
            if (axisId.IsNull)
            {
                ed.WriteMessage("\nЭтот блок не является планом дороги DwgStreets.");
                return null;
            }
        }

        try
        {
            var axis = (Polyline)tr.GetObject(axisId, OpenMode.ForRead);
            var road = RoadStorage.Read(tr, axis);
            if (road is null)
            {
                ed.WriteMessage("\nЭто не ось дороги. Сначала SF_ROAD.");
                return null;
            }

            var path = GeometryConvert.ToPath2(axis);
            var result = new PickedRoad(axisId, road, new CoreAlignment(path, road.StationStart), CrossSection.Build(road, path.Length), axis.Elevation);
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
