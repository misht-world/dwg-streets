using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Acad.Storage;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;

namespace SimpleRoad.Acad.Rebuild;

/// <summary>Результат перестроения одной дороги; <see cref="ForJunctions"/> — её линии для заливок узлов.</summary>
internal sealed record BuildResult(Street Street, IReadOnlyList<Issue> Warnings, bool IsCopy, FillRoad? ForJunctions = null);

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
    /// <paramref name="mouths"/> — проезды, примыкающие к этой улице; <paramref name="ends"/> — концы этого проезда у улиц.
    /// </summary>
    public static BuildResult Build(
        Transaction tr, Polyline axis, Street road, LayerConfig config, IEnumerable<JunctionGeometry>? junctions = null,
        IReadOnlyList<AdjoiningGeometry>? mouths = null, IReadOnlyList<AdjoiningGeometry>? ends = null, IEnumerable<Issue>? extra = null)
    {
        var db = axis.Database;
        var isCopy = IsCopy(axis, road);
        Street? previous = null;
        if (isCopy)
        {
            // Копия улицы получает свои оси элементов; оси оригинала не трогаются.
            road = ElementAxes.Unlinked(road with { Id = Guid.NewGuid().ToString("D"), OutputBlockHandle = null });
            junctions = null;
            mouths = null;
            ends = null;
        }
        else
        {
            previous = TryRead(tr, axis);
        }

        mouths ??= Array.Empty<AdjoiningGeometry>();
        ends ??= Array.Empty<AdjoiningGeometry>();
        road = road with
        {
            AxisHandle = axis.Handle.ToString(),
            Joined = mouths.Select(m => m.Adjoining.PassageId).Concat(ends.Select(e => e.Adjoining.HostId)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray(),
        };

        var path = GeometryConvert.ToPath2(axis);
        var warnings = new List<Issue>();
        var parcels = Parcels(tr, axis, path, ref road, warnings);
        road = ElementAxisWriter.Sync(tr, axis, path, road, previous, config, warnings);
        var own = junctions?.ToList() ?? new List<JunctionGeometry>();
        var arms = own.Select(j => JunctionArms.Of(j, road.Id)).ToList();
        var geometry = RoadGenerator.Generate(path, road, parcels, Storage.PresetStore.Load().Markings, arms, mouths, checks: IssueLog.Checking);
        warnings.AddRange(geometry.Warnings);
        IReadOnlyList<OutputCurve> curves = JunctionGeometry.TrimRoad(road.Id, geometry.Curves, own);
        foreach (var end in ends)
        {
            curves = end.TrimPassage(curves);
        }

        var fills = Fills(road.Id, path, geometry, curves, own, ends, warnings);
        warnings.AddRange(extra ?? Enumerable.Empty<Issue>());

        // Маркеры проблем (только при SR_CHECK) — в том же блоке, на непечатаемом слое проверок; без места — у начала оси.
        var marked = IssueLog.Checking ? curves.Concat(IssueMarkers.Draw(warnings, path, path.Start)).ToList() : curves.ToList();
        var handle = OutputBlock.Write(tr, db, axis.OwnerId, road.OutputBlockHandle, marked, axis.Elevation, config, road.AxisHandle, fills, warnings);
        road = road with { OutputBlockHandle = handle };
        StreetStorage.Write(tr, axis, road);
        // Места проблем — в координатах чертежа (для палитры и SR_CHECK); без места — начало оси.
        var placed = IssueLog.Visible(warnings.Select(w => w.At is null ? w with { At = w.Place(path) ?? path.Start } : w).ToList());
        return new BuildResult(road, placed, isCopy, new FillRoad(geometry, curves));
    }

    /// <summary>Заливки улицы; сбой — предупреждение, улица строится без заливок.</summary>
    private static List<Fill>? Fills(
        string id, Path2 path, RoadGeometry geometry, IReadOnlyList<OutputCurve> curves, List<JunctionGeometry> junctions, IReadOnlyList<AdjoiningGeometry> ends, List<Issue> warnings)
    {
        try
        {
            return Core.Generation.Fills.Road(id, path, geometry, curves, junctions, ends);
        }
        catch (Exception ex) when (ex is GeometryException or InvalidOperationException or ArgumentException)
        {
            warnings.Add($"заливки не построены ({ex.Message})");
            return null;
        }
    }

    /// <summary>
    /// Границы участков для въездов (handle → путь); въезды дотягиваются до них. Граница стёрта или не полилиния —
    /// снимается с въезда (длина остаётся последней), сообщение.
    /// </summary>
    private static Dictionary<string, Path2> Parcels(Transaction tr, Polyline axis, Path2 path, ref Street road, ICollection<Issue> warnings)
    {
        var result = new Dictionary<string, Path2>(StringComparer.Ordinal);
        var elements = new List<StreetElement>();
        foreach (var e in road.Elements)
        {
            if (e.Cross?.Boundary is not { } handle)
            {
                elements.Add(e);
                continue;
            }

            var id = Handles.Find(axis.Database, handle);
            if (id.IsNull || tr.GetObject(id, OpenMode.ForRead) is not Polyline boundary)
            {
                warnings.Add($"въезд {e.Id}: граница участка стёрта — въезд с последней длиной");
                elements.Add(e with { Cross = e.Cross with { Boundary = null } });
                continue;
            }

            try
            {
                if (!result.TryGetValue(handle, out var parcel))
                {
                    parcel = GeometryConvert.ToPath2(boundary);
                    result[handle] = parcel;
                    BoundaryTag.Add(tr, axis.Database, boundary, axis.Handle.ToString());
                }

                elements.Add(Crossings.FitToBoundary(path, road, e, parcel, warnings));
            }
            catch (GeometryException ex)
            {
                warnings.Add($"въезд {e.Id}: граница не читается ({ex.Message})");
                elements.Add(e);
            }
        }

        road = road with { Elements = elements };
        return result;
    }

    /// <summary>Записанная модель; не читается — <c>null</c>.</summary>
    private static Street? TryRead(Transaction tr, Polyline axis)
    {
        try
        {
            return StreetStorage.Read(tr, axis);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Удаляет план улицы и оси её элементов (при стирании основной оси).</summary>
    public static void RemoveOutput(Transaction tr, Database db, Polyline axis, Street road)
    {
        OutputBlock.Remove(tr, db, road.OutputBlockHandle);
        foreach (var e in road.Elements)
        {
            ElementAxisWriter.Erase(tr, db, e.AxisHandle, axis.Handle.ToString());
        }
    }
}
