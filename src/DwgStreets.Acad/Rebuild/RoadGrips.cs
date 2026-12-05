using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using DwgStreets.Acad.Convert;
using DwgStreets.Acad.Storage;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace DwgStreets.Acad.Rebuild;

/// <summary>Ручка события на плане дороги.</summary>
internal sealed class RoadGrip : GripData
{
    public RoadGrip(ObjectId axisId, EditHandle handle, double elevation)
    {
        AxisId = axisId;
        Handle = handle;
        GripPoint = handle.Point.ToPoint3d(elevation);
    }

    public ObjectId AxisId { get; }

    public EditHandle Handle { get; }

    public override string GetTooltip() => Handle.Tip;
}

/// <summary>
/// Ручки событий на вставке блока плана дороги (вставки с меткой <see cref="RoadTag"/>). Вставка показывает только
/// эти ручки. Во время drag ничего не пересчитывается: перенос запоминается при отпускании ручки, модель дороги
/// меняется и план перестраивается после окончания команды (<see cref="RoadWatcher.Defer"/>).
/// </summary>
internal sealed class RoadGrips : GripOverrule
{
    private static RoadGrips? _instance;

    public static void Register()
    {
        if (_instance is not null)
        {
            return;
        }

        _instance = new RoadGrips();
        AddOverrule(RXObject.GetClass(typeof(BlockReference)), _instance, false);
        _instance.SetXDataFilter(RoadTag.App);
        Overruling = true;
    }

    public override void GetGripPoints(Entity entity, GripDataCollection grips, double curViewUnitSize, int gripSize, Vector3d curViewDir, GetGripPointsFlags bitFlags)
    {
        var handles = Handles(entity);
        if (handles is null)
        {
            base.GetGripPoints(entity, grips, curViewUnitSize, gripSize, curViewDir, bitFlags);
            return;
        }

        foreach (var grip in handles)
        {
            grips.Add(grip);
        }
    }

    public override void MoveGripPointsAt(Entity entity, GripDataCollection grips, Vector3d offset, MoveGripPointsFlags bitFlags)
    {
        var ours = grips.OfType<RoadGrip>().ToList();
        if (ours.Count == 0)
        {
            base.MoveGripPointsAt(entity, grips, offset, bitFlags);
            return;
        }

        // Копия для изображения при перетаскивании — не в базе: план не трогаем (никаких пересчётов во время drag).
        if (entity.ObjectId.IsNull || entity.Database is not { } db)
        {
            return;
        }

        var moves = ours
            .Select(g => (g.AxisId, g.Handle, Target: new Vec2(g.GripPoint.X + offset.X, g.GripPoint.Y + offset.Y)))
            .ToList();
        RoadWatcher.Defer(db, doc => Apply(doc, moves));
    }

    /// <summary>Ручки вставки или <c>null</c>, если вставка — не план дороги (или модель не читается).</summary>
    private static List<RoadGrip>? Handles(Entity entity)
    {
        if (entity.Database is not { } db || RoadTag.Read(entity) is not { } axisHandle)
        {
            return null;
        }

        try
        {
            if (!long.TryParse(axisHandle, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
                || !db.TryGetObjectId(new Handle(value), out var axisId) || axisId.IsErased)
            {
                return null;
            }

            using var tr = db.TransactionManager.StartOpenCloseTransaction();
            if (tr.GetObject(axisId, OpenMode.ForRead) is not Polyline axis
                || RoadStorage.Read(tr, axis) is not { } road

                // Скопированная вместе с осью вставка несёт метку оригинала — у неё ручек нет.
                || road.OutputBlockHandle != entity.Handle.ToString())
            {
                return null;
            }

            var result = EditHandles.For(road, GeometryConvert.ToPath2(axis))
                .Select(h => new RoadGrip(axisId, h, axis.Elevation))
                .ToList();
            tr.Commit();
            return result;
        }
        catch (System.Exception)
        {
            // Ручки — удобство: при любой ошибке чтения просто обычное поведение блока.
            return null;
        }
    }

    private static void Apply(Document doc, List<(ObjectId AxisId, EditHandle Handle, Vec2 Target)> moves)
    {
        foreach (var group in moves.GroupBy(m => m.AxisId))
        {
            if (group.Key.IsErased)
            {
                continue;
            }

            // Ось читается до записи: в транзакции записи она уже открыта на запись.
            var path = AxisPath(doc, group.Key);
            var result = RoadService.Assign(doc, group.Key, existing => group.Aggregate(
                existing ?? throw new GeometryException("модель дороги на оси не читается"),
                (road, m) => EditHandles.Move(road, path, m.Handle, m.Target)));
            if (result is null)
            {
                continue;
            }

            foreach (var m in group)
            {
                if (m.Handle.EventIndex < result.Road.Events.Count)
                {
                    doc.Editor.WriteMessage("\n" + Describe(result.Road.Events[m.Handle.EventIndex]));
                }
            }

            foreach (var warning in result.Warnings)
            {
                doc.Editor.WriteMessage("\nDwgStreets: " + warning);
            }

            Commands.PaletteCommands.RoadChanged(group.Key);
        }
    }

    private static Path2 AxisPath(Document doc, ObjectId axisId)
    {
        using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
        var path = GeometryConvert.ToPath2((Polyline)tr.GetObject(axisId, OpenMode.ForRead));
        tr.Commit();
        return path;
    }

    private static string Describe(RoadEvent e) => e switch
    {
        Widening w => Invariant("{0}: {1} … {2}, ширина {3:0.##} м, отгоны {4:0.##} / {5:0.##} м.", w.Title, StationFormat.Format(w.From), StationFormat.Format(w.To), w.Width, w.TransitionIn, w.TransitionOut),
        BusPocket p => Invariant("{0}: {1} … {2}, въезд {3:0.##} м, площадка {4:0.##} м, выезд {5:0.##} м, ширина {6:0.##} м.", p.Title, StationFormat.Format(p.StartStation), StationFormat.Format(p.EndStation), p.Approach, p.Platform, p.Exit, p.Width),
        BusStopOnLane s => Invariant("{0}: {1} … {2}, длина {3:0.##} м.", s.Title, StationFormat.Format(s.StartStation), StationFormat.Format(s.EndStation), s.Length),
        SideRoad r when r.StartEnd != SideRoadEnd.Taper || r.EndEnd != SideRoadEnd.Taper =>
            Invariant("{0}: островок {1} … {2}, угол заезда {3:0.#}°.", r.Title, StationFormat.Format(r.From), StationFormat.Format(r.To), r.EntryAngle),
        SideRoad r => Invariant("{0}: {1} … {2}, отгоны {3:0.##} / {4:0.##} м.", r.Title, StationFormat.Format(r.From), StationFormat.Format(r.To), r.TransitionIn, r.TransitionOut),
        Driveway d => Invariant("{0}: {1}.", d.Title, StationFormat.Format(d.Station)),
        _ => e.Title,
    };

    private static string Invariant(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
}
