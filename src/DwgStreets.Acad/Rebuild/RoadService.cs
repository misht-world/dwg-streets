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
    /// <summary>Перестроить дороги по id осей. Сообщения — в командную строку.</summary>
    public static void Rebuild(Document doc, IEnumerable<ObjectId> axisIds)
    {
        var ed = doc.Editor;
        var config = LayerManager.LoadConfig(m => ed.WriteMessage(m));
        using var pause = RoadWatcher.Pause();
        using var tr = doc.Database.TransactionManager.StartTransaction();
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
                var road = RoadStorage.Read(tr, axis);
                if (road is null)
                {
                    continue;
                }

                axis.UpgradeOpen();
                Report(ed, RoadBuilder.Build(tr, axis, road, config));
            }
            catch (Exception ex) when (ex is GeometryException or JsonException)
            {
                ed.WriteMessage($"\nDwgStreets: ось {axis.Handle}: {ex.Message}");
            }
        }

        tr.Commit();
    }

    /// <summary>Создать дорогу на оси или заменить её шаблон.</summary>
    public static BuildResult? Assign(Document doc, ObjectId axisId, Func<Road?, Road> make)
    {
        var ed = doc.Editor;
        var config = LayerManager.LoadConfig(m => ed.WriteMessage(m));
        using var pause = RoadWatcher.Pause();
        using var tr = doc.Database.TransactionManager.StartTransaction();
        var axis = (Polyline)tr.GetObject(axisId, OpenMode.ForWrite);
        Road? existing = null;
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
            var result = RoadBuilder.Build(tr, axis, make(existing), config);
            tr.Commit();
            Report(ed, result);
            return result;
        }
        catch (GeometryException ex)
        {
            ed.WriteMessage("\nОшибка: " + ex.Message);
            return null;
        }
    }

    /// <summary>Удалить результат стёртых осей (сама модель остаётся в стёртой оси — для Undo).</summary>
    public static void RemoveOutputs(Document doc, IEnumerable<ObjectId> erasedAxisIds)
    {
        using var pause = RoadWatcher.Pause();
        using var tr = doc.Database.TransactionManager.StartTransaction();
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
                }
            }
            catch (JsonException)
            {
                // Модель не читается — блок найти нельзя, пропускаем.
            }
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

    private static void Report(Editor ed, BuildResult result)
    {
        if (result.IsCopy)
        {
            ed.WriteMessage($"\nDwgStreets: копия оси — создана новая дорога «{result.Road.Name}».");
        }

        foreach (var w in result.Warnings)
        {
            ed.WriteMessage($"\nDwgStreets: «{result.Road.Name}»: {w}");
        }
    }
}
