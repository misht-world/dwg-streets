using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Acad.Layers;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Serialization;

namespace SimpleRoad.Acad.Rebuild;

/// <summary>
/// Анонимный блок с результатом (дороги или узла): одна вставка в начале координат, геометрия — в мировых координатах.
/// Вызывается внутри транзакции вызывающего.
/// </summary>
internal static class OutputBlock
{
    /// <summary>
    /// Заменяет содержимое блока с вставкой <paramref name="handle"/> (или создаёт новый в <paramref name="spaceId"/>); возвращает handle вставки.
    /// <paramref name="axisHandle"/> — для плана дороги: метка оси на вставке (для ручек).
    /// <paramref name="fills"/> — заливки (штриховки SOLID), в блоке первыми — под линиями.
    /// </summary>
    public static string Write(
        Transaction tr, Database db, ObjectId spaceId, string? handle, IEnumerable<OutputCurve> curves, double elevation, LayerConfig config,
        string? axisHandle = null, IEnumerable<Fill>? fills = null, ICollection<Issue>? warnings = null)
    {
        var (layers, roadLayer) = LayerManager.Ensure(tr, db, config);
        var reference = Find(tr, db, handle);
        BlockTableRecord block;
        if (reference is null)
        {
            block = new BlockTableRecord { Name = "*U", Origin = Point3d.Origin };
            var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
            var blockId = table.Add(block);
            tr.AddNewlyCreatedDBObject(block, true);

            var space = (BlockTableRecord)tr.GetObject(spaceId, OpenMode.ForWrite);
            reference = new BlockReference(Point3d.Origin, blockId) { LayerId = roadLayer };
            space.AppendEntity(reference);
            tr.AddNewlyCreatedDBObject(reference, true);
        }
        else
        {
            reference.UpgradeOpen();

            // Если вставку сдвинули/повернули (например, MOVE оси вместе с блоком), возвращаем её на место, иначе план сместится дважды.
            if (!reference.BlockTransform.IsEqualTo(Matrix3d.Identity))
            {
                reference.BlockTransform = Matrix3d.Identity;
            }

            block = (BlockTableRecord)tr.GetObject(reference.BlockTableRecord, OpenMode.ForWrite);
            foreach (ObjectId id in block)
            {
                tr.GetObject(id, OpenMode.ForWrite).Erase();
            }
        }

        if (fills is not null)
        {
            var fillLayers = LayerManager.EnsureFills(tr, db, config);
            var failed = 0;
            foreach (var fill in fills)
            {
                if (!fillLayers.TryGetValue(fill.Type, out var layer) || !AddHatch(tr, db, block, fill, layer, elevation))
                {
                    failed++;
                }
            }

            if (failed > 0)
            {
                warnings?.Add($"не построено заливок: {failed}");
            }
        }

        // Порядок вывода — по важности слоя: совпадающие линии не закрывают кромку проезжей части.
        foreach (var curve in OutputLayers.InDrawOrder(curves))
        {
            var polyline = ToPolyline(curve.Path, elevation);
            polyline.LayerId = layers[curve.Layer];
            if (curve.Width > 0 && curve.EndWidth is { } end)
            {
                // Наконечник стрелки: ширина сужается от начала к концу по всей длине.
                var total = curve.Path.Length;
                var done = 0.0;
                for (var i = 0; i < curve.Path.Segments.Count && i < polyline.NumberOfVertices; i++)
                {
                    var length = curve.Path.Segments[i].Length;
                    polyline.SetStartWidthAt(i, curve.Width + ((end - curve.Width) * done / total));
                    done += length;
                    polyline.SetEndWidthAt(i, curve.Width + ((end - curve.Width) * done / total));
                }
            }
            else if (curve.Width > 0)
            {
                // Разметка (зебра, чёрточки велопереезда, стержни стрелок) — полилиния с шириной, как в образце.
                polyline.ConstantWidth = curve.Width;
            }
            block.AppendEntity(polyline);
            tr.AddNewlyCreatedDBObject(polyline, true);
        }

        if (axisHandle is not null)
        {
            RoadTag.Write(tr, db, reference, axisHandle);
        }

        reference.RecordGraphicsModified(true);
        return reference.Handle.ToString();
    }

    /// <summary>Удаляет вставку и содержимое блока.</summary>
    public static void Remove(Transaction tr, Database db, string? handle)
    {
        var reference = Find(tr, db, handle);
        if (reference is null)
        {
            return;
        }

        var block = (BlockTableRecord)tr.GetObject(reference.BlockTableRecord, OpenMode.ForRead);
        reference.UpgradeOpen();
        reference.Erase();

        // Анонимный блок без вставок AutoCAD удалит сам при сохранении; содержимое чистим, чтобы не висело.
        block.UpgradeOpen();
        foreach (ObjectId id in block)
        {
            tr.GetObject(id, OpenMode.ForWrite).Erase();
        }
    }

    public static BlockReference? Find(Transaction tr, Database db, string? handle)
    {
        var id = Handles.Find(db, handle);
        return id.IsNull ? null : tr.GetObject(id, OpenMode.ForRead) as BlockReference;
    }

    /// <summary>Сплошная штриховка по контуру и дырам заливки; AutoCAD не принял контур — штриховка удаляется.</summary>
    private static bool AddHatch(Transaction tr, Database db, BlockTableRecord block, Fill fill, ObjectId layer, double elevation)
    {
        var hatch = new Hatch();
        hatch.SetDatabaseDefaults(db);
        hatch.LayerId = layer;
        block.AppendEntity(hatch);
        tr.AddNewlyCreatedDBObject(hatch, true);
        try
        {
            hatch.Normal = Vector3d.ZAxis;
            hatch.Elevation = elevation;
            hatch.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
            hatch.Associative = false;
            hatch.HatchStyle = HatchStyle.Normal;
            var (points, bulges) = Loop(fill.Outer);
            hatch.AppendLoop(HatchLoopTypes.External | HatchLoopTypes.Polyline, points, bulges);
            foreach (var hole in fill.Holes)
            {
                (points, bulges) = Loop(hole);
                hatch.AppendLoop(HatchLoopTypes.Polyline, points, bulges);
            }

            hatch.EvaluateHatch(true);
            return true;
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            hatch.Erase();
            return false;
        }
    }

    /// <summary>Замкнутый контур как вершины с bulge (последняя вершина — снова первая, bulge 0).</summary>
    private static (Point2dCollection Points, DoubleCollection Bulges) Loop(Path2 path)
    {
        var (vertices, bulges) = path.ToBulgeVertices();
        var points = new Point2dCollection();
        var values = new DoubleCollection();
        for (var i = 0; i < vertices.Count; i++)
        {
            points.Add(new Point2d(vertices[i].X, vertices[i].Y));
            values.Add(bulges[i]);
        }

        return (points, values);
    }

    private static Polyline ToPolyline(Path2 path, double elevation)
    {
        var (vertices, bulges) = path.ToBulgeVertices();
        var polyline = new Polyline(vertices.Count);
        for (var i = 0; i < vertices.Count; i++)
        {
            polyline.AddVertexAt(i, new Point2d(vertices[i].X, vertices[i].Y), bulges[i], 0, 0);
        }

        polyline.Elevation = elevation;
        return polyline;
    }
}
