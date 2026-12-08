using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Acad.Storage;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;

namespace SimpleRoad.Acad.Rebuild;

/// <summary>Дорога чертежа: ось, модель, геометрия оси.</summary>
internal sealed record RoadEntry(ObjectId AxisId, ObjectId SpaceId, Street Street, Path2 Path, double Elevation);

/// <summary>
/// Улицы и узлы вместе: перестроение дорог с обрезкой узлами и блоков узлов. Всё — в транзакции вызывающего, пакетно.
/// Дорога зависит от всех своих узлов, узел — от всех своих дорог; проезд и улица, к которой он примыкает (сейчас
/// или при прошлом перестроении, <see cref="Street.Joined"/>), — друг от друга. Дальше зависимость не распространяется.
/// </summary>
internal static class Network
{
    /// <summary>
    /// Перестраивает дороги <paramref name="targets"/> (их модели могут быть новыми, ещё не записанными),
    /// а также узлы, куда они входят, и остальные дороги этих узлов.
    /// <paramref name="rethrow"/> — ошибки геометрии самих <paramref name="targets"/> пробрасываются (для команд).
    /// </summary>
    public static List<BuildResult> Rebuild(
        Transaction tr, Database db, Editor ed, LayerConfig config, IEnumerable<(Polyline Axis, Street Street)> targets, bool rethrow = false)
    {
        var list = targets.ToList();
        var ownCount = list.Count;
        var errors = new List<string>();
        var junctions = JunctionStorage.ReadAll(tr, db, errors);
        foreach (var e in errors)
        {
            ed.WriteMessage($"\nSimple Road: {e}");
        }

        // Индекс всех дорог нужен всегда: к любой улице может примыкать проезд.
        var index = Index(tr, db);
        var ids = new HashSet<string>();
        foreach (var (axis, road) in list)
        {
            if (RoadBuilder.IsCopy(axis, road))
            {
                continue;
            }

            ids.Add(road.Id);
            try
            {
                index[road.Id] = new RoadEntry(axis.ObjectId, axis.OwnerId, road, GeometryConvert.ToPath2(axis), axis.Elevation);
            }
            catch (GeometryException)
            {
                index.Remove(road.Id);
            }
        }

        // Автоматические перекрёстки — до примыканий (узел на конце проезда важнее): по всем осям улиц без проездов.
        var touched = AutoJunctionsSync(tr, db, index, junctions);

        var roads = index.ToDictionary(p => p.Key, p => new JunctionRoad(p.Value.Path, p.Value.Street));
        // Примыкания; их проблемы — в блок проезда (маркер и сообщение вместе с ним).
        var adjoinings = new List<AdjoiningGeometry>();
        var found = new List<Adjoining>();
        var passageIssues = new Dictionary<string, List<Issue>>();
        if (roads.Values.Any(r => r.Street.IsPassage))
        {
            found = Adjoinings.Find(roads, junctions);
            foreach (var a in found)
            {
                if (!passageIssues.TryGetValue(a.PassageId, out var issues))
                {
                    issues = new List<Issue>();
                    passageIssues[a.PassageId] = issues;
                }

                if (Adjoinings.Generate(a, roads, issues) is { } g)
                {
                    adjoinings.Add(g);
                }
            }
        }

        void Add(string rid)
        {
            if (ids.Add(rid) && index.TryGetValue(rid, out var entry))
            {
                list.Add(((Polyline)tr.GetObject(entry.AxisId, OpenMode.ForRead), entry.Street));
            }
        }

        // Примыкания: соседи по примыканию сейчас и при прошлом перестроении (проезд отодвинули — улица без выреза).
        var own = new HashSet<string>(ids);
        foreach (var a in found.Where(a => own.Contains(a.PassageId) || own.Contains(a.HostId)))
        {
            Add(a.PassageId);
            Add(a.HostId);
        }

        foreach (var rid in own.Where(index.ContainsKey).SelectMany(rid => index[rid].Street.Joined).ToList())
        {
            Add(rid);
        }

        // Улицы появившихся, сдвинутых и исчезнувших автоматических узлов.
        foreach (var rid in touched)
        {
            Add(rid);
        }

        var affected = junctions.Where(j => j.RoadIds.Any(ids.Contains)).ToList();
        foreach (var rid in affected.SelectMany(j => j.RoadIds).Distinct().ToList())
        {
            Add(rid);
        }

        var cache = new Dictionary<string, JunctionGeometry>();
        JunctionGeometry Geometry(Junction j)
        {
            if (!cache.TryGetValue(j.Id, out var g))
            {
                g = JunctionGenerator.Generate(j, roads);
                cache[j.Id] = g;
            }

            return g;
        }

        // Зоны перекрёстков на осях (обход остановки у узла — до него без изгиба). Узлы считаются по прежним зонам;
        // у улицы зоны изменились — она обновляется, узлы пересчитываются уже с ней (сдвинутый тротуар у угла).
        var rezoned = false;
        for (var i = 0; i < list.Count; i++)
        {
            var (axis, street) = list[i];
            if (!index.TryGetValue(street.Id, out var entry) || entry.AxisId != axis.ObjectId)
            {
                continue;
            }

            var zones = JunctionZone.Of(street.Id, entry.Path.Length, junctions.Where(j => j.RoadIds.Contains(street.Id)).Select(Geometry));
            if (JunctionZone.Same(zones, street.JunctionZones))
            {
                continue;
            }

            street = street with { JunctionZones = zones };
            list[i] = (axis, street);
            index[street.Id] = entry with { Street = street };
            roads[street.Id] = new JunctionRoad(entry.Path, street);
            rezoned = true;
        }

        if (rezoned)
        {
            cache.Clear();
        }

        var results = new List<BuildResult>();
        for (var i = 0; i < list.Count; i++)
        {
            var (axis, road) = list[i];
            try
            {
                if (!axis.IsWriteEnabled)
                {
                    axis.UpgradeOpen();
                }

                var near = junctions.Where(j => j.RoadIds.Contains(road.Id)).Select(Geometry).ToList();
                var mouths = adjoinings.Where(a => a.Adjoining.HostId == road.Id).ToList();
                var ends = adjoinings.Where(a => a.Adjoining.PassageId == road.Id).ToList();
                var result = RoadBuilder.Build(tr, axis, road, config, near, mouths, ends, passageIssues.TryGetValue(road.Id, out var pi) ? pi : null);
                RoadService.Report(ed, result);
                results.Add(result);
            }
            catch (Exception ex) when (ex is GeometryException or JsonException)
            {
                if (rethrow && i < ownCount)
                {
                    throw;
                }

                ed.WriteMessage($"\nSimple Road: ось {axis.Handle}: {ex.Message}");
            }
        }

        var forJunctions = results.Where(r => r.ForJunctions is not null && !r.IsCopy).ToDictionary(r => r.Street.Id, r => r.ForJunctions!);
        var junctionBlocks = new List<string>();
        foreach (var j in affected)
        {
            if (BuildJunction(tr, db, ed, config, j, Geometry(j), index, forJunctions) is { } block)
            {
                junctionBlocks.Add(block);
            }
        }

        AxesOnTop(tr, db, junctionBlocks, list.Select(t => t.Axis), results);
        return results;
    }

    /// <summary>
    /// Автоматические перекрёстки (если включены): сверка узлов с осями всех улиц, запись изменений в чертёж,
    /// <paramref name="junctions"/> — уже с ними. Возвращает id улиц изменившихся узлов (их надо перестроить).
    /// </summary>
    private static HashSet<string> AutoJunctionsSync(Transaction tr, Database db, Dictionary<string, RoadEntry> index, List<Junction> junctions)
    {
        var touched = new HashSet<string>();
        var settings = AutoJunctionStore.Read(tr, db);
        if (!settings.Enabled)
        {
            return touched;
        }

        var axes = index.Where(p => !p.Value.Street.IsPassage).ToDictionary(p => p.Key, p => p.Value.Path);
        var changes = AutoJunctions.Sync(axes, junctions, settings.Suppressed, Commands.Prompts.LastOr("junction.radius", DefaultCornerRadius), () => Guid.NewGuid().ToString("D"));
        foreach (var j in changes.Added.Concat(changes.Updated))
        {
            junctions.RemoveAll(x => x.Id == j.Id);
            junctions.Add(j);
            JunctionStorage.Write(tr, db, j);
            touched.UnionWith(j.RoadIds);
        }

        foreach (var j in changes.Removed)
        {
            junctions.RemoveAll(x => x.Id == j.Id);
            OutputBlock.Remove(tr, db, j.OutputBlockHandle);
            JunctionStorage.Remove(tr, db, j.Id);
            touched.UnionWith(j.RoadIds);
        }

        if (changes.Suppressed.Count != settings.Suppressed.Count
            || changes.Suppressed.Zip(settings.Suppressed, (x, y) => x.Point == y.Point && x.RoadIds.SequenceEqual(y.RoadIds)).Any(same => !same))
        {
            AutoJunctionStore.Write(tr, db, settings with { Suppressed = changes.Suppressed });
        }

        return touched;
    }

    /// <summary>Радиус сопряжения нового автоматического узла, пока в SR_JUNCTION ничего не вводили (SPEC §4), м.</summary>
    private const double DefaultCornerRadius = 12;

    /// <summary>Перестраивает узлы, в которые входили дороги <paramref name="roadIds"/> (например, стёртые), и их остальные дороги.</summary>
    public static void RebuildAround(Transaction tr, Database db, Editor ed, LayerConfig config, ICollection<string> roadIds)
    {
        var junctions = JunctionStorage.ReadAll(tr, db).Where(j => j.RoadIds.Any(roadIds.Contains)).ToList();
        var index = Index(tr, db);

        // Соседи по примыканию: стёрли проезд — улица без выреза, стёрли улицу — проезд с обычным концом.
        var joined = index.Values.Where(e => e.Street.Joined.Any(roadIds.Contains)).Select(e => e.Street.Id);
        var targets = new List<(Polyline, Street)>();
        foreach (var rid in junctions.SelectMany(j => j.RoadIds).Concat(joined).Distinct())
        {
            if (index.TryGetValue(rid, out var entry))
            {
                targets.Add(((Polyline)tr.GetObject(entry.AxisId, OpenMode.ForRead), entry.Street));
            }
        }

        // Узлы, у которых не осталось ни одной дороги, гасим (запись остаётся — для Undo).
        foreach (var j in junctions.Where(j => !j.RoadIds.Any(index.ContainsKey)))
        {
            OutputBlock.Remove(tr, db, j.OutputBlockHandle);
        }

        if (targets.Count > 0)
        {
            Rebuild(tr, db, ed, config, targets);
        }
    }

    /// <summary>Перестраивает узел и все его дороги (после создания или правки узла).</summary>
    public static void RebuildJunction(Transaction tr, Database db, Editor ed, LayerConfig config, Junction junction)
    {
        var index = Index(tr, db);
        var targets = junction.RoadIds
            .Where(index.ContainsKey)
            .Select(rid => ((Polyline)tr.GetObject(index[rid].AxisId, OpenMode.ForRead), index[rid].Street))
            .ToList();
        Rebuild(tr, db, ed, config, targets);
    }

    /// <summary>Ветви узлов, в которые входит дорога <paramref name="roadId"/> (стрелки манёвров в палитре).</summary>
    public static List<JunctionArms> ArmsOf(Transaction tr, Database db, string roadId)
    {
        var junctions = JunctionStorage.ReadAll(tr, db).Where(j => j.RoadIds.Contains(roadId)).ToList();
        if (junctions.Count == 0)
        {
            return new List<JunctionArms>();
        }

        var roads = Index(tr, db).ToDictionary(p => p.Key, p => new JunctionRoad(p.Value.Path, p.Value.Street));
        return junctions.Select(j => JunctionArms.Of(JunctionGenerator.Generate(j, roads), roadId)).ToList();
    }

    /// <summary>Все дороги пространства модели по id (копии осей с чужим id пропускаются).</summary>
    public static Dictionary<string, RoadEntry> Index(Transaction tr, Database db)
    {
        var result = new Dictionary<string, RoadEntry>();
        var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        foreach (ObjectId id in space)
        {
            if (!id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Polyline))))
            {
                continue;
            }

            var axis = (Polyline)tr.GetObject(id, OpenMode.ForRead);
            try
            {
                if (StreetStorage.Read(tr, axis) is not { } road || RoadBuilder.IsCopy(axis, road))
                {
                    continue;
                }

                result[road.Id] = new RoadEntry(id, axis.OwnerId, road, GeometryConvert.ToPath2(axis), axis.Elevation);
            }
            catch (Exception ex) when (ex is GeometryException or JsonException)
            {
                // Ось не читается — в узлах её нет; ошибку покажет перестроение самой дороги.
            }
        }

        return result;
    }

    /// <summary>
    /// Планы узлов — поверх планов улиц (заливки улиц не закрывают кромки углов), оси улиц и элементов — поверх всего.
    /// </summary>
    private static void AxesOnTop(Transaction tr, Database db, IEnumerable<string> junctionBlocks, IEnumerable<Polyline> axes, List<BuildResult> results)
    {
        var bySpace = new Dictionary<ObjectId, ObjectIdCollection>();
        void Add(ObjectId id)
        {
            if (id.IsNull || id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not Entity entity)
            {
                return;
            }

            var space = entity.OwnerId;

            if (!bySpace.TryGetValue(space, out var ids))
            {
                ids = new ObjectIdCollection();
                bySpace[space] = ids;
            }

            ids.Add(id);
        }

        foreach (var handle in junctionBlocks)
        {
            Add(Handles.Find(db, handle));
        }

        foreach (var axis in axes.Where(a => !a.IsErased))
        {
            Add(axis.ObjectId);
            var street = results.FirstOrDefault(r => r.Street.AxisHandle == axis.Handle.ToString())?.Street;
            foreach (var handle in street?.Elements.Select(e => e.AxisHandle).OfType<string>() ?? Enumerable.Empty<string>())
            {
                Add(Handles.Find(axis.Database, handle));
            }
        }

        foreach (var pair in bySpace)
        {
            var space = (BlockTableRecord)tr.GetObject(pair.Key, OpenMode.ForRead);
            var order = (DrawOrderTable)tr.GetObject(space.DrawOrderTableId, OpenMode.ForWrite);
            order.MoveToTop(pair.Value);
        }
    }

    /// <summary>Строит план узла; возвращает handle вставки (узел без улиц — <c>null</c>, план удалён).</summary>
    private static string? BuildJunction(
        Transaction tr, Database db, Editor ed, LayerConfig config, Junction junction, JunctionGeometry geometry, Dictionary<string, RoadEntry> index,
        IReadOnlyDictionary<string, FillRoad> roads)
    {
        var first = junction.RoadIds.Where(index.ContainsKey).Select(rid => index[rid]).FirstOrDefault();
        if (first is null)
        {
            OutputBlock.Remove(tr, db, junction.OutputBlockHandle);
            return null;
        }

        var warnings = new List<Issue>();
        List<Fill>? fills = null;
        try
        {
            fills = Fills.Junction(geometry, roads);
        }
        catch (Exception ex) when (ex is GeometryException or InvalidOperationException or ArgumentException)
        {
            warnings.Add($"заливки узла не построены ({ex.Message})");
        }

        // Маркеры проблем узла; без места — в точке узла.
        var curves = IssueLog.Checking
            ? geometry.Curves.Concat(IssueMarkers.Draw(geometry.Warnings.Concat(warnings), null, geometry.Point)).ToList()
            : geometry.Curves.ToList();
        var handle = OutputBlock.Write(tr, db, first.SpaceId, junction.OutputBlockHandle, curves, first.Elevation, config, fills: fills, warnings: warnings);
        JunctionStorage.Write(tr, db, junction with { Point = geometry.Point, OutputBlockHandle = handle });
        var issues = IssueLog.Visible(geometry.Warnings.Concat(warnings).Select(w => w.At is null ? w with { At = geometry.Point } : w).ToList());
        if (IssueLog.Checking)
        {
            IssueLog.Remember(db, "junction:" + junction.Id, Describe(junction, index), issues);
        }

        foreach (var w in issues)
        {
            ed.WriteMessage($"\nSimple Road: {Describe(junction, index)}: {w}");
        }

        return handle;
    }

    /// <summary>«Узел ул. А × ул. Б» для сообщений.</summary>
    public static string Describe(Junction junction, IReadOnlyDictionary<string, RoadEntry> index) =>
        "узел " + string.Join(" × ", junction.RoadIds.Select(rid => index.TryGetValue(rid, out var e) && !string.IsNullOrEmpty(e.Street.Name) ? "«" + e.Street.Name + "»" : "?"));
}
