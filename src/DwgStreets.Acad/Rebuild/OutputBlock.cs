using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DwgStreets.Acad.Layers;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Serialization;

namespace DwgStreets.Acad.Rebuild;

/// <summary>
/// Анонимный блок с результатом (дороги или узла): одна вставка в начале координат, геометрия — в мировых координатах.
/// Вызывается внутри транзакции вызывающего.
/// </summary>
internal static class OutputBlock
{
    /// <summary>
    /// Заменяет содержимое блока с вставкой <paramref name="handle"/> (или создаёт новый в <paramref name="spaceId"/>); возвращает handle вставки.
    /// <paramref name="axisHandle"/> — для плана дороги: метка оси на вставке (для ручек).
    /// </summary>
    public static string Write(Transaction tr, Database db, ObjectId spaceId, string? handle, IEnumerable<OutputCurve> curves, double elevation, LayerConfig config, string? axisHandle = null)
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

        foreach (var curve in curves)
        {
            var polyline = ToPolyline(curve.Path, elevation);
            polyline.LayerId = layers[curve.Layer];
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
        if (string.IsNullOrEmpty(handle)
            || !long.TryParse(handle, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            || !db.TryGetObjectId(new Handle(value), out var id)
            || id.IsNull || id.IsErased)
        {
            return null;
        }

        return tr.GetObject(id, OpenMode.ForRead) as BlockReference;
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
