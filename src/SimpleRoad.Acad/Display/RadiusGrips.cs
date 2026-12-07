using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using Autodesk.AutoCAD.Runtime;
using SimpleRoad.Acad.Commands;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Acad.Rebuild;
using SimpleRoad.Acad.Storage;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using Polyline = Autodesk.AutoCAD.DatabaseServices.Polyline;

namespace SimpleRoad.Acad.Display;

/// <summary>
/// Ручка радиуса Simple Road: пурпурный ромб вдоль биссектрисы (стандартные ручки — синие квадраты). Ходит по
/// биссектрисе угла; при перетаскивании рядом с курсором — новый радиус, у угла узла — ещё и дуга нового радиуса.
/// </summary>
internal abstract class RadiusGrip : GripData
{
    private const short NormalColor = 6; // пурпурный
    private const short HoverColor = 11;
    private const short HotColor = 1;

    protected RadiusGrip(FilletHandle handle, double radius, double step, double max, double elevation)
    {
        Handle = handle;
        Radius = radius;
        Step = step;
        Max = max;
        Elevation = elevation;
        GripPoint = handle.PointAt(radius).ToPoint3d(elevation);
        RubberBandLineDisabled = true;
        DrawAtDragImageGripPoint = true;
    }

    public FilletHandle Handle { get; }

    public double Radius { get; }

    public double Step { get; }

    public double Max { get; }

    /// <summary>Наименьший радиус ручки, м (поворот трамвая — 40).</summary>
    public double Min { get; init; }

    public double Elevation { get; }

    /// <summary>Рисовать дугу нового радиуса при перетаскивании (у оси её и так показывает AutoCAD).</summary>
    protected abstract bool PreviewArc { get; }

    /// <summary>Радиус для положения курсора: по биссектрисе, с шагом, в пределах.</summary>
    public double RadiusFor(Point3d point) => FilletHandle.Snap(Handle.RadiusAt(point.ToVec2()), Step, min: Min, max: Max);

    public override bool ViewportDraw(ViewportDraw worldDraw, ObjectId entityId, DrawType type, Point3d? imageGripPoint, int gripSizeInPixels)
    {
        try
        {
            var at = imageGripPoint ?? GripPoint;
            var pixels = worldDraw.Viewport.GetNumPixelsInUnitSquare(at);
            var size = gripSizeInPixels / Math.Max(Math.Abs(pixels.X), 1e-9);
            var dragging = imageGripPoint is not null && type == DrawType.DragImageGrip;

            var traits = worldDraw.SubEntityTraits;
            traits.Color = dragging || type == DrawType.HotGrip ? HotColor : type == DrawType.HoverGrip ? HoverColor : NormalColor;
            traits.FillType = FillType.FillAlways;
            worldDraw.Geometry.Polygon(Rhombus(at.ToVec2(), size));
            traits.FillType = FillType.FillNever;

            if (dragging)
            {
                var r = RadiusFor(at);
                if (PreviewArc)
                {
                    var arc = Handle.Arc(r);
                    var (start, sweep) = arc.Sweep > 0 ? (arc.StartAngle, arc.Sweep) : (arc.EndAngle, -arc.Sweep);
                    worldDraw.Geometry.CircularArc(arc.Center.ToPoint3d(Elevation), arc.Radius, Vector3d.ZAxis, new Vector3d(Math.Cos(start), Math.Sin(start), 0), sweep, ArcType.ArcSimple);
                }

                var label = at.ToVec2() + (new Vec2(1, 1).Normalized() * (size * 1.5));
                worldDraw.Geometry.Text(label.ToPoint3d(Elevation), Vector3d.ZAxis, Vector3d.XAxis, size * 1.4, 1.0, 0.0, "R " + r.ToString("0.##", CultureInfo.InvariantCulture));
            }

            return true;
        }
        catch (System.Exception)
        {
            return false; // нарисует AutoCAD стандартной ручкой
        }
    }

    /// <summary>Ромб вдоль биссектрисы: длина 2,6 размера ручки, ширина 1,4.</summary>
    private Point3dCollection Rhombus(Vec2 c, double size)
    {
        var u = Handle.Inward * (size * 1.3);
        var n = Handle.Inward.PerpLeft * (size * 0.7);
        return new Point3dCollection(new[] { c + u, c + n, c - u, c - n }.Select(p => p.ToPoint3d(Elevation)).ToArray());
    }
}

/// <summary>Ручка радиуса кривой на оси (основной или оси элемента): касание с соседними прямыми сохраняется.</summary>
internal sealed class AxisRadiusGrip : RadiusGrip
{
    public AxisRadiusGrip(int vertex, FilletHandle handle, double radius, double step, double max, double elevation)
        : base(handle, radius, step, max, elevation) => Vertex = vertex;

    /// <summary>Вершина полилинии, с которой начинается дуга.</summary>
    public int Vertex { get; }

    protected override bool PreviewArc => false;

    public override string GetTooltip() =>
        string.Format(CultureInfo.InvariantCulture, "Радиус кривой R {0:0.##} м — тяните к вершине угла или от неё; касание с прямыми сохраняется", Radius);
}

/// <summary>Ручка радиуса угла узла: меняет радиус только этого угла.</summary>
internal sealed class CornerRadiusGrip : RadiusGrip
{
    public CornerRadiusGrip(string junctionId, string cornerKey, FilletHandle handle, double radius, double step, double elevation)
        : base(handle, radius, step, double.PositiveInfinity, elevation)
    {
        JunctionId = junctionId;
        CornerKey = cornerKey;
    }

    public string JunctionId { get; }

    public string CornerKey { get; }

    protected override bool PreviewArc => true;

    public override string GetTooltip() =>
        string.Format(CultureInfo.InvariantCulture, "Радиус угла R {0:0.##} м — тяните к углу или от него. Общий радиус узла — SR_JUNCTION", Radius);
}

/// <summary>Ручка радиуса поворота трамвая в узле: не меньше 40 м (пользователь, 2026-12-07).</summary>
internal sealed class TramTurnGrip : RadiusGrip
{
    public TramTurnGrip(string junctionId, int turn, FilletHandle handle, double radius, double step, double elevation)
        : base(handle, radius, step, double.PositiveInfinity, elevation)
    {
        JunctionId = junctionId;
        Turn = turn;
        Min = TramTurn.MinRadius;
    }

    public string JunctionId { get; }

    /// <summary>Номер поворота в <see cref="Junction.TramTurns"/>.</summary>
    public int Turn { get; }

    protected override bool PreviewArc => true;

    public override string GetTooltip() =>
        string.Format(CultureInfo.InvariantCulture, "Поворот трамвая R {0:0.##} м — тяните; не меньше {1:0} м", Radius, TramTurn.MinRadius);
}

/// <summary>
/// Ручки Simple Road на осях и блоках узлов (SPEC v2 §5: «у каждого угла узла — ручка радиуса»):
/// дуги оси между прямыми — ручка радиуса (вместо стандартной средней ручки дуги); блок узла — ручки радиусов углов;
/// блоки плана улиц и узлов — без ручки вставки в 0,0 (блок всё равно перестраивается на месте).
/// </summary>
internal sealed class RadiusGripOverrule : GripOverrule
{
    private static RadiusGripOverrule? _instance;

    /// <summary>Узлы по handle блока, с углами; сбрасывается после каждой команды (узлы и улицы могли измениться).</summary>
    private static readonly Dictionary<Database, Dictionary<string, Junction>> Junctions = new();
    private static readonly Dictionary<string, (IReadOnlyList<JunctionCorner> Corners, IReadOnlyList<TramTurnArc> Turns, double Elevation)> Corners = new();
    private static double? _step;

    public static void Attach()
    {
        if (_instance is not null)
        {
            return;
        }

        _instance = new RadiusGripOverrule();
        AddOverrule(RXObject.GetClass(typeof(Polyline)), _instance, false);
        AddOverrule(RXObject.GetClass(typeof(BlockReference)), _instance, false);
        Overruling = true;

        foreach (Document doc in AcApp.DocumentManager)
        {
            Watch(doc);
        }

        AcApp.DocumentManager.DocumentCreated += (_, e) => Watch(e.Document);
        AcApp.DocumentManager.DocumentToBeDestroyed += (_, e) => Junctions.Remove(e.Document.Database);
    }

    private static void Watch(Document doc)
    {
        doc.CommandEnded += (_, _) => Forget(doc.Database);
        doc.CommandCancelled += (_, _) => Forget(doc.Database);
    }

    private static void Forget(Database db)
    {
        Junctions.Remove(db);
        Corners.Clear();
        _step = null;
    }

    /// <summary>Шаг радиуса из presets.json (grips.radiusStep), м; не задан — без округления.</summary>
    private static double Step => _step ??= PresetStore.Load().Grips.RadiusStep ?? 0;

    public override void GetGripPoints(Entity entity, GripDataCollection grips, double curViewUnitSize, int gripSize, Vector3d curViewDir, GetGripPointsFlags bitFlags)
    {
        List<RadiusGrip>? ours = null;
        var hideAll = false;
        try
        {
            switch (entity)
            {
                case Polyline pl when IsAxis(pl):
                    ours = AxisGrips(pl);
                    break;
                case BlockReference block when RoadTag.Read(block) is not null:
                    hideAll = true;
                    break;
                case BlockReference block when JunctionOf(block) is { } junction:
                    hideAll = true;
                    ours = CornerGrips(block.Database, junction);
                    break;
            }
        }
        catch (System.Exception)
        {
            // Ручки Simple Road необязательны: при ошибке — стандартные.
            ours = null;
            hideAll = false;
        }

        if (!hideAll)
        {
            base.GetGripPoints(entity, grips, curViewUnitSize, gripSize, curViewDir, bitFlags);
        }

        if (ours is null)
        {
            return;
        }

        // Стандартная средняя ручка дуги (провести дугу через точку) ломала бы касание — её место занимает ручка радиуса.
        for (var i = grips.Count - 1; i >= 0; i--)
        {
            if (grips[i] is not RadiusGrip && ours.Any(g => g.GripPoint.DistanceTo(grips[i].GripPoint) <= 1e-6))
            {
                grips.Remove(grips[i]);
            }
        }

        foreach (var grip in ours)
        {
            grips.Add(grip);
        }
    }

    public override void MoveGripPointsAt(Entity entity, GripDataCollection grips, Vector3d offset, MoveGripPointsFlags bitFlags)
    {
        var grip = grips.OfType<RadiusGrip>().FirstOrDefault();
        if (grip is null)
        {
            base.MoveGripPointsAt(entity, grips, offset, bitFlags);
            return;
        }

        try
        {
            var radius = grip.RadiusFor(grip.GripPoint + offset);
            switch (grip)
            {
                case AxisRadiusGrip axis when entity is Polyline pl:
                    // И копия для показа при перетаскивании, и сама ось: ось изменена — перестроение после команды.
                    var arc = axis.Handle.Arc(radius);
                    pl.SetPointAt(axis.Vertex, new Point2d(arc.Start.X, arc.Start.Y));
                    pl.SetPointAt(axis.Vertex + 1, new Point2d(arc.End.X, arc.End.Y));
                    pl.SetBulgeAt(axis.Vertex, arc.Bulge);
                    break;
                case CornerRadiusGrip corner when !entity.ObjectId.IsNull && entity.Database is { } db:
                    // Блок узла не двигается; радиус записывается после команды (копия при перетаскивании — без записи).
                    RoadWatcher.Defer(db, doc => JunctionCommands.SetCornerRadius(doc, corner.JunctionId, corner.CornerKey, radius));
                    break;
                case TramTurnGrip turn when !entity.ObjectId.IsNull && entity.Database is { } db:
                    RoadWatcher.Defer(db, doc => JunctionCommands.SetTramTurnRadius(doc, turn.JunctionId, turn.Turn, radius));
                    break;
            }
        }
        catch (System.Exception)
        {
            // Не удалось — ось/узел остаются как были.
        }
    }

    /// <summary>Основная ось (модель улицы в словаре расширений) или ось элемента (метка XData).</summary>
    private static bool IsAxis(Polyline pl)
    {
        if (pl.Database is null || pl.Closed || pl.NumberOfVertices < 4)
        {
            return false;
        }

        if (AxisTag.Read(pl) is not null)
        {
            return true;
        }

        if (pl.ExtensionDictionary.IsNull)
        {
            return false;
        }

        using var tr = pl.Database.TransactionManager.StartOpenCloseTransaction();
        var has = StreetStorage.HasRoad(tr, pl);
        tr.Commit();
        return has;
    }

    /// <summary>Ручки дуг полилинии, у которых с обеих сторон — касательные прямые.</summary>
    private static List<RadiusGrip> AxisGrips(Polyline pl)
    {
        var result = new List<RadiusGrip>();
        for (var i = 1; i + 2 < pl.NumberOfVertices; i++)
        {
            var bulge = pl.GetBulgeAt(i);
            if (Math.Abs(bulge) < 1e-9 || Math.Abs(pl.GetBulgeAt(i - 1)) > 1e-9 || Math.Abs(pl.GetBulgeAt(i + 1)) > 1e-9)
            {
                continue;
            }

            var before = pl.GetPoint2dAt(i - 1).ToVec2();
            var after = pl.GetPoint2dAt(i + 2).ToVec2();
            var arc = ArcSeg.FromBulge(pl.GetPoint2dAt(i).ToVec2(), pl.GetPoint2dAt(i + 1).ToVec2(), bulge);
            if (FilletHandle.OfPolylineArc(before, arc, after) is { } handle)
            {
                result.Add(new AxisRadiusGrip(i, handle, arc.Radius, Step, handle.MaxRadius(before, after), pl.Elevation));
            }
        }

        return result;
    }

    private static Junction? JunctionOf(BlockReference block)
    {
        if (block.Database is not { } db)
        {
            return null;
        }

        if (!Junctions.TryGetValue(db, out var byHandle))
        {
            using var tr = db.TransactionManager.StartOpenCloseTransaction();
            byHandle = JunctionStorage.ReadAll(tr, db)
                .Where(j => j.OutputBlockHandle is not null)
                .GroupBy(j => j.OutputBlockHandle!)
                .ToDictionary(g => g.Key, g => g.First());
            tr.Commit();
            Junctions[db] = byHandle;
        }

        return byHandle.TryGetValue(block.Handle.ToString(), out var junction) ? junction : null;
    }

    /// <summary>Ручки углов узла с сопряжением (по дуге кромки проезжей части).</summary>
    private static List<RadiusGrip> CornerGrips(Database db, Junction junction)
    {
        if (!Corners.TryGetValue(junction.Id, out var data))
        {
            using var tr = db.TransactionManager.StartOpenCloseTransaction();
            var index = Network.Index(tr, db);
            tr.Commit();
            var roads = index.ToDictionary(p => p.Key, p => new JunctionRoad(p.Value.Path, p.Value.Street));
            var elevation = junction.RoadIds.Where(index.ContainsKey).Select(id => index[id].Elevation).DefaultIfEmpty(0).First();
            var geometry = JunctionGenerator.Generate(junction, roads);
            data = (geometry.Corners, geometry.TramTurnArcs, elevation);
            Corners[junction.Id] = data;
        }

        var result = new List<RadiusGrip>();
        foreach (var corner in data.Corners)
        {
            if (corner.Radius > 0 && corner.Curb is { } curb && FilletHandle.Of(curb) is { } handle)
            {
                result.Add(new CornerRadiusGrip(junction.Id, corner.Key, handle, curb.Radius, Step, data.Elevation));
            }
        }

        foreach (var turn in data.Turns)
        {
            if (FilletHandle.Of(turn.Arc) is { } handle)
            {
                result.Add(new TramTurnGrip(junction.Id, turn.Index, handle, turn.Arc.Radius, Step, data.Elevation));
            }
        }

        return result;
    }
}
