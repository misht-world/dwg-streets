using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using DwgStreets.Acad.Layers;
using DwgStreets.Acad.Storage;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;

namespace DwgStreets.Acad.Rebuild;

/// <summary>
/// Операции над дорогами чертежа: создание, перестроение, удаление результата. Каждая операция — одна транзакция.
/// Во время собственных изменений наблюдатель приостановлен, чтобы не было вложенных пересчётов.
/// </summary>
internal static class RoadService
{
    /// <summary>Перестроить дороги по id осей (и узлы, в которые они входят). Сообщения — в командную строку.</summary>
    public static void Rebuild(Document doc, IEnumerable<ObjectId> axisIds)
    {
        var ed = doc.Editor;
        var config = LayerManager.LoadConfig(m => ed.WriteMessage(m));
        using var pause = RoadWatcher.Pause();
        using var tr = doc.Database.TransactionManager.StartTransaction();
        var targets = new List<(Polyline Axis, Street Street)>();
        foreach (var id in axisIds.Distinct())
        {
            if (id.IsNull || id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not Polyline axis)
            {
                continue;
            }

            // Только оси в пространстве модели/листа; полилинии внутри определений блоков не трогаем.
            if (tr.GetObject(axis.OwnerId, OpenMode.ForRead) is not BlockTableRecord { IsLayout: true })
            {
                continue;
            }

            try
            {
                if (RoadStorage.Read(tr, axis) is { } road)
                {
                    targets.Add((axis, road));
                }
            }
            catch (JsonException ex)
            {
                ed.WriteMessage($"\nDwgStreets: ось {axis.Handle}: {ex.Message}");
            }
        }

        Network.Rebuild(tr, doc.Database, ed, config, targets);
        tr.Commit();
    }

    /// <summary>Создать дорогу на оси или заменить её модель (шаблон, участки, события); узлы дороги перестраиваются.</summary>
    public static BuildResult? Assign(Document doc, ObjectId axisId, Func<Street?, Street> make)
    {
        var ed = doc.Editor;
        var config = LayerManager.LoadConfig(m => ed.WriteMessage(m));
        using var pause = RoadWatcher.Pause();
        using var tr = doc.Database.TransactionManager.StartTransaction();
        var axis = (Polyline)tr.GetObject(axisId, OpenMode.ForWrite);
        Street? existing = null;
        try
        {
            existing = RoadStorage.Read(tr, axis);
        }
        catch (JsonException ex)
        {
            ed.WriteMessage($"\nСтарая модель не читается ({ex.Message}) — будет заменена.");
        }

        try
        {
            var results = Network.Rebuild(tr, doc.Database, ed, config, new[] { (axis, make(existing)) }, rethrow: true);
            tr.Commit();
            return results.FirstOrDefault(r => r.Street.AxisHandle == axis.Handle.ToString());
        }
        catch (GeometryException ex)
        {
            ed.WriteMessage("\nОшибка: " + ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Удалить результат стёртых осей (сама модель остаётся в стёртой оси — для Undo).
    /// Узлы, в которые входили эти дороги, и остальные их дороги перестраиваются.
    /// </summary>
    public static void RemoveOutputs(Document doc, IEnumerable<ObjectId> erasedAxisIds)
    {
        var ed = doc.Editor;
        var config = LayerManager.LoadConfig(m => ed.WriteMessage(m));
        using var pause = RoadWatcher.Pause();
        using var tr = doc.Database.TransactionManager.StartTransaction();
        var erasedRoads = new HashSet<string>();
        foreach (var id in erasedAxisIds.Distinct())
        {
            if (id.IsNull || tr.GetObject(id, OpenMode.ForRead, openErased: true) is not Polyline axis || !axis.IsErased)
            {
                continue;
            }

            try
            {
                if (RoadStorage.Read(tr, axis) is { } road)
                {
                    RoadBuilder.RemoveOutput(tr, doc.Database, road);
                    erasedRoads.Add(road.Id);
                }
            }
            catch (JsonException)
            {
                // Модель не читается — блок найти нельзя, пропускаем.
            }
        }

        if (erasedRoads.Count > 0)
        {
            Network.RebuildAround(tr, doc.Database, ed, config, erasedRoads);
        }

        tr.Commit();
    }

    /// <summary>Все оси с моделью дороги в пространстве модели.</summary>
    public static List<ObjectId> AllAxes(Database db)
    {
        var result = new List<ObjectId>();
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        foreach (ObjectId id in space)
        {
            if (id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Polyline)))
                && RoadStorage.HasRoad(tr, tr.GetObject(id, OpenMode.ForRead)))
            {
                result.Add(id);
            }
        }

        tr.Commit();
        return result;
    }

    internal static void Report(Editor ed, BuildResult result)
    {
        if (result.IsCopy)
        {
            ed.WriteMessage($"\nDwgStreets: копия оси — создана новая дорога «{result.Street.Name}».");
        }

        foreach (var w in result.Warnings)
        {
            ed.WriteMessage($"\nDwgStreets: «{result.Street.Name}»: {w}");
        }
    }
}
