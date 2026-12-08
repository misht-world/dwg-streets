using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Acad.Layers;
using SimpleRoad.Acad.Storage;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;

namespace SimpleRoad.Acad.Rebuild;

/// <summary>
/// Операции над дорогами чертежа: создание, перестроение, удаление результата. Каждая операция — одна транзакция.
/// Во время собственных изменений наблюдатель приостановлен, чтобы не было вложенных пересчётов.
/// </summary>
internal static class RoadService
{
    /// <summary>
    /// Перестроить улицы по изменённым осям — основным и вспомогательным (и узлы, в которые они входят).
    /// Основная ось → оси элементов заново из профилей. Ось элемента → обратная проекция в профиль; если в том же
    /// пакете менялась и основная ось, главнее она. Копия оси элемента отвязывается (или стирается, если скопирована
    /// и основная ось: копия улицы строит свои оси). Сообщения — в командную строку.
    /// </summary>
    public static void Rebuild(Document doc, IEnumerable<ObjectId> axisIds)
    {
        var ed = doc.Editor;
        var db = doc.Database;
        var config = LayerManager.LoadConfig(m => ed.WriteMessage(m));
        using var pause = RoadWatcher.Pause();
        using var tr = db.TransactionManager.StartTransaction();
        var mains = new Dictionary<ObjectId, (Polyline Axis, Street Street)>();
        var edits = new Dictionary<ObjectId, Dictionary<string, Path2>>();
        var copies = new List<(Polyline Axis, AxisLink Link)>();
        var prototypes = 0;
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

            if (StreetStorage.HasRoad(tr, axis))
            {
                try
                {
                    mains[id] = (axis, StreetStorage.Read(tr, axis)!);
                }
                catch (JsonException ex)
                {
                    ed.WriteMessage($"\nSimple Road: ось {axis.Handle}: {ex.Message}");
                }

                continue;
            }

            if (StreetStorage.HasPrototype(tr, axis))
            {
                prototypes++;
                continue;
            }

            // Граница въездов: улицы, чьи въезды дотянуты до неё, перестраиваются (длина — по новой границе).
            if (BoundaryTag.Read(axis) is { Count: > 0 } streets)
            {
                AddMains(tr, db, streets, mains);
                continue;
            }

            if (AxisTag.Read(axis) is not { } link)
            {
                continue;
            }

            var mainId = Handles.Find(db, link.MainHandle);
            var element = ReadStreet(tr, mainId)?.Elements.FirstOrDefault(e => e.Id == link.ElementId);
            if (element is null)
            {
                AxisTag.Remove(axis);
                ed.WriteMessage($"\nSimple Road: ось {axis.Handle} — элемента улицы больше нет, связь снята.");
            }
            else if (element.AxisHandle != axis.Handle.ToString())
            {
                copies.Add((axis, link));
            }
            else
            {
                try
                {
                    if (!edits.TryGetValue(mainId, out var drawn))
                    {
                        drawn = new Dictionary<string, Path2>(StringComparer.Ordinal);
                        edits[mainId] = drawn;
                    }

                    drawn[element.Id] = GeometryConvert.ToPath2(axis);
                }
                catch (GeometryException ex)
                {
                    ed.WriteMessage($"\nSimple Road: ось элемента {axis.Handle}: {ex.Message}");
                }
            }
        }

        foreach (var pair in edits.Where(p => !mains.ContainsKey(p.Key)))
        {
            var main = (Polyline)tr.GetObject(pair.Key, OpenMode.ForRead);
            var street = StreetStorage.Read(tr, main)!;
            try
            {
                var warnings = new List<Issue>();
                street = ElementAxes.ApplyEdits(GeometryConvert.ToPath2(main), street, pair.Value, warnings);
                foreach (var w in warnings)
                {
                    ed.WriteMessage($"\nSimple Road: «{street.Name}»: {w}");
                }
            }
            catch (GeometryException ex)
            {
                ed.WriteMessage($"\nSimple Road: ось {main.Handle}: {ex.Message}");
            }

            mains[pair.Key] = (main, street);
        }

        var copiedStreets = new HashSet<string>(mains.Values.Where(m => RoadBuilder.IsCopy(m.Axis, m.Street)).Select(m => m.Street.AxisHandle!));
        foreach (var (axis, link) in copies)
        {
            if (copiedStreets.Contains(link.MainHandle))
            {
                axis.UpgradeOpen();
                axis.Erase();
            }
            else
            {
                AxisTag.Remove(axis);
                ed.WriteMessage($"\nSimple Road: копия оси элемента ({axis.Handle}) — связь с улицей снята, это обычная полилиния.");
            }
        }

        if (prototypes > 0)
        {
            ed.WriteMessage($"\nSimple Road: осей прототипа v1 — {prototypes}: модель SF_ROAD не поддерживается, пропущено.");
        }

        Network.Rebuild(tr, db, ed, config, mains.Values.ToList());
        tr.Commit();
    }

    /// <summary>Основные оси по handle (ещё не в списке) — в <paramref name="mains"/> для перестроения.</summary>
    private static void AddMains(Transaction tr, Database db, IEnumerable<string> handles, Dictionary<ObjectId, (Polyline Axis, Street Street)> mains)
    {
        foreach (var handle in handles)
        {
            var mainId = Handles.Find(db, handle);
            if (!mainId.IsNull && !mains.ContainsKey(mainId) && ReadStreet(tr, mainId) is { } street)
            {
                mains[mainId] = ((Polyline)tr.GetObject(mainId, OpenMode.ForRead), street);
            }
        }
    }

    /// <summary>Основная ось для выбранной полилинии: сама она или, если это ось элемента, основная ось её улицы.</summary>
    public static ObjectId MainAxisOf(Transaction tr, ObjectId id)
    {
        if (id.IsNull || tr.GetObject(id, OpenMode.ForRead) is not Polyline polyline || AxisTag.Read(polyline) is not { } link)
        {
            return id;
        }

        var main = Handles.Find(id.Database, link.MainHandle);
        return main.IsNull ? id : main;
    }

    /// <summary>Модель улицы основной оси <paramref name="mainId"/>; нет или не читается — <c>null</c>.</summary>
    private static Street? ReadStreet(Transaction tr, ObjectId mainId)
    {
        if (mainId.IsNull || tr.GetObject(mainId, OpenMode.ForRead) is not Polyline main)
        {
            return null;
        }

        try
        {
            return StreetStorage.Read(tr, main);
        }
        catch (JsonException)
        {
            return null;
        }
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
            existing = StreetStorage.Read(tr, axis);
        }
        catch (JsonException ex)
        {
            ed.WriteMessage($"\nСтарая модель не читается ({ex.Message}) — будет заменена.");
        }

        // Ось становится улицей — на слой основных осей (не печатается).
        if (existing is null)
        {
            axis.LayerId = LayerManager.Ensure(tr, doc.Database, config.StreetAxis);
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
    /// Стёртые оси. Основная — удаляются план и оси элементов (модель остаётся в стёртой оси — для Undo); узлы,
    /// в которые входила улица, и их остальные улицы перестраиваются. Ось элемента — элемент удаляется из улицы.
    /// </summary>
    public static void RemoveOutputs(Document doc, IEnumerable<ObjectId> erasedAxisIds)
    {
        var ed = doc.Editor;
        var db = doc.Database;
        var config = LayerManager.LoadConfig(m => ed.WriteMessage(m));
        using var pause = RoadWatcher.Pause();
        using var tr = db.TransactionManager.StartTransaction();
        var erasedRoads = new HashSet<string>();
        var erasedMains = new HashSet<string>(StringComparer.Ordinal);
        var erasedElements = new List<(Polyline Axis, AxisLink Link)>();
        var erasedBoundaries = new List<string>();
        foreach (var id in erasedAxisIds.Distinct())
        {
            if (id.IsNull || tr.GetObject(id, OpenMode.ForRead, openErased: true) is not Polyline axis || !axis.IsErased)
            {
                continue;
            }

            if (AxisTag.Read(axis) is { } link)
            {
                erasedElements.Add((axis, link));
                continue;
            }

            if (BoundaryTag.Read(axis) is { Count: > 0 } streets)
            {
                erasedBoundaries.AddRange(streets);
                continue;
            }

            try
            {
                if (StreetStorage.Read(tr, axis) is { } road && !RoadBuilder.IsCopy(axis, road))
                {
                    RoadBuilder.RemoveOutput(tr, db, axis, road);
                    erasedRoads.Add(road.Id);
                    erasedMains.Add(axis.Handle.ToString());
                }
            }
            catch (JsonException)
            {
                // Модель не читается — блок найти нельзя, пропускаем.
            }
        }

        var targets = new Dictionary<ObjectId, (Polyline Axis, Street Street)>();
        foreach (var (axis, link) in erasedElements.Where(e => !erasedMains.Contains(e.Link.MainHandle)))
        {
            var mainId = Handles.Find(db, link.MainHandle);
            var street = targets.TryGetValue(mainId, out var t) ? t.Street : ReadStreet(tr, mainId);
            if (street is null || !street.Elements.Any(e => e.Id == link.ElementId && e.AxisHandle == axis.Handle.ToString()))
            {
                continue;
            }

            targets[mainId] = ((Polyline)tr.GetObject(mainId, OpenMode.ForRead), ElementAxes.Without(street, new[] { link.ElementId }));
        }

        // Стёрта граница въездов — её улицы перестраиваются (въезд остаётся с последней длиной, граница снимается).
        AddMains(tr, db, erasedBoundaries.Where(h => !erasedMains.Contains(h)), targets);

        // Сначала улицы без стёртых элементов (модель записывается), потом узлы вокруг стёртых улиц.
        if (targets.Count > 0)
        {
            Network.Rebuild(tr, db, ed, config, targets.Values.ToList());
        }

        if (erasedRoads.Count > 0)
        {
            Network.RebuildAround(tr, db, ed, config, erasedRoads);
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
                && StreetStorage.HasRoad(tr, tr.GetObject(id, OpenMode.ForRead)))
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
            ed.WriteMessage($"\nSimple Road: копия оси — создана новая улица «{result.Street.Name}».");
        }

        if (IssueLog.Checking)
        {
            IssueLog.Remember(ed.Document.Database, result.Street.Id, $"«{result.Street.Name}»", result.Warnings);
        }

        foreach (var w in result.Warnings)
        {
            ed.WriteMessage($"\nSimple Road: «{result.Street.Name}»: {w}");
        }
    }
}
