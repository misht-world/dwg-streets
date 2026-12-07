using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Acad.Rebuild;
using SimpleRoad.Core.Geometry;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace SimpleRoad.Acad.Display;

/// <summary>
/// Подсказка у курсора, когда тянут ручку вершины оси элемента: длина отгона вдоль основной оси, уклон и угол
/// до соседних вершин (SPEC v2 §3.1). Только отображение — модель меняется как обычно, после команды.
/// </summary>
internal static class GripTips
{
    /// <summary>Наибольшее число выделенных осей, для которых ищется вершина.</summary>
    private const int MaxAxes = 20;

    private static readonly Dictionary<Document, List<ObjectId>> Selected = new();
    private static readonly Dictionary<ObjectId, Path2> MainCache = new();

    /// <summary>Ось — поперечного элемента (въезда): подсказка — длина и угол, а не отгон.</summary>
    private static readonly Dictionary<ObjectId, bool> CrossCache = new();

    public static void Attach()
    {
        foreach (Document doc in AcApp.DocumentManager)
        {
            Attach(doc);
        }

        AcApp.DocumentManager.DocumentCreated += (_, e) => Attach(e.Document);
        AcApp.DocumentManager.DocumentToBeDestroyed += (_, e) => Selected.Remove(e.Document);
    }

    private static void Attach(Document doc)
    {
        if (Selected.ContainsKey(doc))
        {
            return;
        }

        Selected[doc] = new List<ObjectId>();
        doc.ImpliedSelectionChanged += (_, _) => Remember(doc);
        doc.Editor.PointMonitor += (_, e) => OnPointMonitor(doc, e);
    }

    /// <summary>Выделенные (с ручками) оси элементов улиц.</summary>
    private static void Remember(Document doc)
    {
        var ids = new List<ObjectId>();
        MainCache.Clear();
        CrossCache.Clear();
        try
        {
            var implied = doc.Editor.SelectImplied();
            if (implied.Status == PromptStatus.OK)
            {
                using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
                foreach (var id in implied.Value.GetObjectIds().Take(200))
                {
                    if (ids.Count < MaxAxes && tr.GetObject(id, OpenMode.ForRead) is Polyline pl && AxisTag.Read(pl) is not null)
                    {
                        ids.Add(id);
                    }
                }

                tr.Commit();
            }
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            // Подсказка необязательна: при любой ошибке её просто нет.
        }

        Selected[doc] = ids;
    }

    private static void OnPointMonitor(Document doc, PointMonitorEventArgs e)
    {
        if (!Selected.TryGetValue(doc, out var ids) || ids.Count == 0
            || doc.CommandInProgress.IndexOf("GRIP_STRETCH", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return;
        }

        try
        {
            var grip = e.Context.LastPoint.ToVec2();
            var cursor = e.Context.ComputedPoint.ToVec2();
            using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
            foreach (var id in ids.Where(i => !i.IsErased))
            {
                var axis = (Polyline)tr.GetObject(id, OpenMode.ForRead);
                var vertex = Enumerable.Range(0, axis.NumberOfVertices).Where(i => axis.GetPoint2dAt(i).ToVec2().DistanceTo(grip) <= 1e-3).DefaultIfEmpty(-1).First();
                if (vertex < 0 || AxisTag.Read(axis) is not { } link || Main(tr, doc.Database, link.MainHandle) is not { } main)
                {
                    continue;
                }

                Vec2? Vertex(int i) => i >= 0 && i < axis.NumberOfVertices ? axis.GetPoint2dAt(i).ToVec2() : null;
                if (IsCross(tr, doc.Database, id, link) && vertex == axis.NumberOfVertices - 1 && vertex > 0)
                {
                    e.AppendToolTipText(TaperInfo.CrossText(main, Vertex(0)!.Value, cursor));
                    break;
                }

                var lines = TaperInfo.Text(main, Vertex(vertex - 1), cursor, Vertex(vertex + 1));
                if (lines.Count > 0)
                {
                    e.AppendToolTipText(string.Join("\n", lines));
                    break;
                }
            }

            tr.Commit();
        }
        catch (System.Exception ex) when (ex is Autodesk.AutoCAD.Runtime.Exception or GeometryException or InvalidCastException or Core.Serialization.JsonException)
        {
            // Подсказка необязательна.
        }
    }

    private static bool IsCross(Transaction tr, Database db, ObjectId axisId, AxisLink link)
    {
        if (!CrossCache.TryGetValue(axisId, out var cross))
        {
            var mainId = Handles.Find(db, link.MainHandle);
            cross = !mainId.IsNull && Storage.StreetStorage.Read(tr, (Polyline)tr.GetObject(mainId, OpenMode.ForRead))?
                .Elements.Any(x => x.Id == link.ElementId && x.Attach == SimpleRoad.Core.Model.AttachKind.Driveway) == true;
            CrossCache[axisId] = cross;
        }

        return cross;
    }

    private static Path2? Main(Transaction tr, Database db, string handle)
    {
        var id = Handles.Find(db, handle);
        if (id.IsNull || id.IsErased)
        {
            return null;
        }

        if (!MainCache.TryGetValue(id, out var path))
        {
            path = GeometryConvert.ToPath2((Polyline)tr.GetObject(id, OpenMode.ForRead));
            MainCache[id] = path;
        }

        return path;
    }
}
