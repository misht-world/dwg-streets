using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DwgStreets.Acad.Convert;
using DwgStreets.Acad.Layers;
using DwgStreets.Acad.Storage;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;

namespace DwgStreets.Acad.Rebuild;

/// <summary>Результат перестроения одной дороги.</summary>
internal sealed record BuildResult(Road Road, IReadOnlyList<string> Warnings, bool IsCopy);

/// <summary>
/// Перестроение дороги: геометрия из Core → содержимое анонимного блока (одна вставка на дорогу).
/// Вызывается внутри транзакции вызывающего; сам транзакций не открывает.
/// </summary>
internal static class RoadBuilder
{
    /// <summary>
    /// Перестраивает дорогу по оси <paramref name="axis"/> (открыта на чтение или запись) и сохраняет модель.
    /// Если handle оси не совпадает с записанным — это копия оси (COPY): новая дорога со своим блоком.
    /// </summary>
    public static BuildResult Build(Transaction tr, Polyline axis, Road road, LayerConfig config)
    {
        var db = axis.Database;
        var handle = axis.Handle.ToString();
        var isCopy = road.AxisHandle is not null && road.AxisHandle != handle;
        if (isCopy)
        {
            road = road with { Id = Guid.NewGuid().ToString("D"), OutputBlockHandle = null };
        }

        road = road with { AxisHandle = handle };

        var path = GeometryConvert.ToPath2(axis);
        var geometry = RoadGenerator.Generate(path, road.Template);

        var (layers, roadLayer) = LayerManager.Ensure(tr, db, config);
        var reference = FindReference(tr, db, road.OutputBlockHandle);
        BlockTableRecord block;
        if (reference is null)
        {
            block = new BlockTableRecord { Name = "*U", Origin = Point3d.Origin };
            var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
            var blockId = table.Add(block);
            tr.AddNewlyCreatedDBObject(block, true);

            var space = (BlockTableRecord)tr.GetObject(axis.OwnerId, OpenMode.ForWrite);
            reference = new BlockReference(Point3d.Origin, blockId) { LayerId = roadLayer };
            space.AppendEntity(reference);
            tr.AddNewlyCreatedDBObject(reference, true);
        }
        else
        {
            reference.UpgradeOpen();

            // Геометрия блока — в мировых координатах. Если вставку сдвинули/повернули (например, MOVE оси вместе с блоком),
            // возвращаем её на место, иначе план сместится дважды.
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

        foreach (var curve in geometry.Curves)
        {
            var polyline = ToPolyline(curve.Path, axis.Elevation);
            polyline.LayerId = layers[curve.Layer];
            block.AppendEntity(polyline);
            tr.AddNewlyCreatedDBObject(polyline, true);
        }

        reference.RecordGraphicsModified(true);
        road = road with { OutputBlockHandle = reference.Handle.ToString() };
        RoadStorage.Write(tr, axis, road);
        return new BuildResult(road, geometry.Warnings, isCopy);
    }

    /// <summary>Удаляет вставку и содержимое блока дороги (при стирании оси).</summary>
    public static void RemoveOutput(Transaction tr, Database db, Road road)
    {
        var reference = FindReference(tr, db, road.OutputBlockHandle);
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

    private static BlockReference? FindReference(Transaction tr, Database db, string? handle)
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
