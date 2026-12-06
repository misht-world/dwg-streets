using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using DwgStreets.Acad.Convert;
using DwgStreets.Acad.Storage;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;

namespace DwgStreets.Acad.Rebuild;

/// <summary>Результат перестроения одной дороги.</summary>
internal sealed record BuildResult(Street Street, IReadOnlyList<string> Warnings, bool IsCopy);

/// <summary>
/// Перестроение дороги: геометрия из Core (с обрезкой узлами) → содержимое анонимного блока (одна вставка на дорогу).
/// Вызывается внутри транзакции вызывающего; сам транзакций не открывает.
/// </summary>
internal static class RoadBuilder
{
    /// <summary>Копия оси (COPY): handle оси не совпадает с записанным в модели.</summary>
    public static bool IsCopy(Polyline axis, Street road) => road.AxisHandle is not null && road.AxisHandle != axis.Handle.ToString();

    /// <summary>
    /// Перестраивает дорогу по оси <paramref name="axis"/> (открыта на чтение или запись) и сохраняет модель.
    /// Если handle оси не совпадает с записанным — это копия оси (COPY): новая дорога со своим блоком (в узлы она не входит).
    /// </summary>
    public static BuildResult Build(Transaction tr, Polyline axis, Street road, LayerConfig config, IEnumerable<JunctionGeometry>? junctions = null)
    {
        var db = axis.Database;
        var isCopy = IsCopy(axis, road);
        if (isCopy)
        {
            road = road with { Id = Guid.NewGuid().ToString("D"), OutputBlockHandle = null };
            junctions = null;
        }

        road = road with { AxisHandle = axis.Handle.ToString() };

        var path = GeometryConvert.ToPath2(axis);
        var geometry = RoadGenerator.Generate(path, road);
        var curves = junctions is null ? geometry.Curves : JunctionGeometry.TrimRoad(road.Id, geometry.Curves, junctions.ToList());

        var handle = OutputBlock.Write(tr, db, axis.OwnerId, road.OutputBlockHandle, curves, axis.Elevation, config, road.AxisHandle);
        road = road with { OutputBlockHandle = handle };
        RoadStorage.Write(tr, axis, road);
        return new BuildResult(road, geometry.Warnings, isCopy);
    }

    /// <summary>Удаляет вставку и содержимое блока дороги (при стирании оси).</summary>
    public static void RemoveOutput(Transaction tr, Database db, Street road) => OutputBlock.Remove(tr, db, road.OutputBlockHandle);
}
