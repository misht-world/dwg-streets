using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Acad.Layers;
using SimpleRoad.Acad.Rebuild;
using SimpleRoad.Acad.Storage;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using static SimpleRoad.Acad.Commands.Prompts;

[assembly: CommandClass(typeof(SimpleRoad.Acad.Commands.JunctionCommands))]

namespace SimpleRoad.Acad.Commands;

/// <summary>
/// SR_JUNCTION — перекрёсток в одном уровне: создать (улицы + радиус), изменить радиусы (общий или отдельного угла), удалить.
/// </summary>
public sealed class JunctionCommands
{
    /// <summary>Как далеко от точки узла можно указать узел при правке, м.</summary>
    private const double PickDistance = 50;

    [CommandMethod("SIMPLEROAD", "SR_JUNCTION", CommandFlags.Modal)]
    public void Junction()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var ed = doc.Editor;
        var action = Keyword(ed, "Узел", "Create", ("Create", "Создать"), ("Edit", "Изменить"), ("Delete", "Удалить"));
        switch (action)
        {
            case "Create":
                Create(doc);
                break;
            case "Edit":
                Edit(doc);
                break;
            case "Delete":
                Delete(doc);
                break;
        }
    }

    private static void Create(Document doc)
    {
        var ed = doc.Editor;
        var picked = new List<PickedRoad>();
        while (true)
        {
            var prompt = picked.Count switch
            {
                0 => "\nПервая улица узла (ось или план): ",
                1 => "\nВторая улица: ",
                _ => "\nЕщё улица (Enter — достаточно): ",
            };
            var road = RoadPicker.Pick(doc, prompt);
            if (road is null)
            {
                if (picked.Count < 2)
                {
                    return;
                }

                break;
            }

            if (picked.Any(p => p.Street.Id == road.Street.Id))
            {
                ed.WriteMessage("\nЭта улица уже выбрана.");
                continue;
            }

            picked.Add(road);
        }

        var candidates = JunctionGenerator.IntersectionPoints(picked[0].Alignment.Path, picked[1].Alignment.Path);
        if (candidates.Count == 0)
        {
            ed.WriteMessage(Invariant("\nОси первых двух улиц не пересекаются и не примыкают (допуск {0} м). Узел не создан.", JunctionGenerator.PointTolerance));
            return;
        }

        var point = candidates[0];
        if (candidates.Count > 1)
        {
            var near = ed.GetPoint(new PromptPointOptions($"\nОси пересекаются в {candidates.Count} местах. Укажите точку у нужного пересечения: "));
            if (near.Status != PromptStatus.OK)
            {
                return;
            }

            var p = near.Value.TransformBy(ed.CurrentUserCoordinateSystem).ToVec2();
            point = candidates.OrderBy(c => c.DistanceTo(p)).First();
        }

        foreach (var other in picked.Skip(2))
        {
            if (other.Alignment.Path.PointAt(other.Alignment.Path.ClosestParameter(point)).DistanceTo(point) > JunctionGenerator.PointTolerance)
            {
                ed.WriteMessage($"\nОсь улицы «{other.Street.Name}» не проходит через точку пересечения первых двух. Узел не создан.");
                return;
            }
        }

        var radius = Number(ed, "Радиус сопряжения кромок проезжей части, м", "junction.radius", allowZero: false);
        if (radius is null)
        {
            return;
        }

        var junction = new Junction(Guid.NewGuid().ToString("D"), point, picked.Select(p => p.Street.Id).ToArray(), radius.Value);
        Apply(doc, tr =>
        {
            var existing = JunctionStorage.ReadAll(tr, doc.Database)
                .FirstOrDefault(j => j.Point.DistanceTo(point) <= JunctionGenerator.PointTolerance && junction.RoadIds.All(j.RoadIds.Contains));
            if (existing is not null)
            {
                ed.WriteMessage("\nЗдесь уже есть узел этих улиц — радиус обновлён.");
                junction = existing with { CornerRadius = radius.Value };
            }

            JunctionStorage.Write(tr, doc.Database, junction);
            return junction;
        });
    }

    private static void Edit(Document doc)
    {
        var ed = doc.Editor;
        if (PickJunction(doc, "\nУкажите точку у узла: ") is not { } junction)
        {
            return;
        }

        while (true)
        {
            var choice = Keyword(
                ed,
                Invariant("Радиус {0:0.##} м{1}. Изменить", junction.CornerRadius, junction.CornerRadii.Count > 0 ? ", у отдельных углов свои" : string.Empty),
                "Exit",
                ("Radius", "Радиус"),
                ("Corner", "Угол"),
                ("Reset", "Сброс"),
                ("Exit", "Выход"));
            switch (choice)
            {
                case "Radius":
                    if (Number(ed, "Радиус сопряжения на всех углах, м", "junction.radius", junction.CornerRadius, allowZero: false) is { } r)
                    {
                        junction = Save(doc, junction with { CornerRadius = r });
                    }

                    break;
                case "Corner":
                    if (CornerRadius(doc, junction) is { } changed)
                    {
                        junction = Save(doc, changed);
                    }

                    break;
                case "Reset":
                    junction = Save(doc, junction with { CornerRadii = new Dictionary<string, double>() });
                    ed.WriteMessage("\nСвои радиусы углов сброшены — везде общий.");
                    break;
                default:
                    return;
            }
        }
    }

    /// <summary>Радиус одного угла: точка внутри угла → радиус (Enter — текущий).</summary>
    private static Junction? CornerRadius(Document doc, Junction junction)
    {
        var ed = doc.Editor;
        var inside = ed.GetPoint(new PromptPointOptions("\nТочка внутри угла (между улицами): "));
        if (inside.Status != PromptStatus.OK)
        {
            return null;
        }

        JunctionGeometry geometry;
        using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            var roads = Network.Index(tr, doc.Database).ToDictionary(p => p.Key, p => new JunctionRoad(p.Value.Path, p.Value.Street));
            geometry = JunctionGenerator.Generate(junction, roads);
            tr.Commit();
        }

        var corner = geometry.CornerAt(inside.Value.TransformBy(ed.CurrentUserCoordinateSystem).ToVec2());
        if (corner is null || corner.Radius <= 0)
        {
            ed.WriteMessage("\nВ этом месте нет угла с сопряжением.");
            return null;
        }

        var r = Number(ed, "Радиус этого угла, м", "junction.corner", junction.RadiusAt(corner.Key), allowZero: false);
        return r is null ? null : WithCornerRadius(junction, corner.Key, r.Value);
    }

    /// <summary>Узел с радиусом угла <paramref name="cornerKey"/>; равный общему — свой радиус угла снимается.</summary>
    private static Junction WithCornerRadius(Junction junction, string cornerKey, double radius)
    {
        var radii = junction.CornerRadii.ToDictionary(p => p.Key, p => p.Value);
        if (Tolerance.AreEqual(radius, junction.CornerRadius))
        {
            radii.Remove(cornerKey);
        }
        else
        {
            radii[cornerKey] = radius;
        }

        return junction with { CornerRadii = radii };
    }

    /// <summary>
    /// Ручка угла узла отпущена: записать радиус угла и перестроить узел с его улицами (вызывается после команды
    /// перетаскивания, см. <see cref="RoadWatcher.Defer"/>).
    /// </summary>
    internal static void SetCornerRadius(Document doc, string junctionId, string cornerKey, double radius)
    {
        Junction? junction;
        using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            junction = JunctionStorage.ReadAll(tr, doc.Database).FirstOrDefault(j => j.Id == junctionId);
            tr.Commit();
        }

        if (junction is null || Tolerance.AreEqual(junction.RadiusAt(cornerKey), radius))
        {
            return;
        }

        Save(doc, WithCornerRadius(junction, cornerKey, radius));
        doc.Editor.WriteMessage(Invariant("\nУгол узла: R {0:0.##} м (общий радиус узла — {1:0.##} м, SR_JUNCTION).", radius, junction.CornerRadius));
    }

    private static void Delete(Document doc)
    {
        if (PickJunction(doc, "\nУкажите точку у удаляемого узла: ") is not { } junction)
        {
            return;
        }

        var ed = doc.Editor;
        var config = LayerManager.LoadConfig(m => ed.WriteMessage(m));
        using var pause = RoadWatcher.Pause();
        using var tr = doc.Database.TransactionManager.StartTransaction();
        OutputBlock.Remove(tr, doc.Database, junction.OutputBlockHandle);
        JunctionStorage.Remove(tr, doc.Database, junction.Id);
        Network.RebuildJunction(tr, doc.Database, ed, config, junction);
        tr.Commit();
        ed.WriteMessage("\nУзел удалён, улицы перестроены без него.");
    }

    private static Junction? PickJunction(Document doc, string message)
    {
        var ed = doc.Editor;
        List<Junction> all;
        using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            all = JunctionStorage.ReadAll(tr, doc.Database);
            tr.Commit();
        }

        if (all.Count == 0)
        {
            ed.WriteMessage("\nВ чертеже нет узлов. Создать — SR_JUNCTION → Создать.");
            return null;
        }

        var picked = ed.GetPoint(new PromptPointOptions(message));
        if (picked.Status != PromptStatus.OK)
        {
            return null;
        }

        var p = picked.Value.TransformBy(ed.CurrentUserCoordinateSystem).ToVec2();
        var nearest = all.OrderBy(j => j.Point.DistanceTo(p)).First();
        if (nearest.Point.DistanceTo(p) > PickDistance)
        {
            ed.WriteMessage(Invariant("\nРядом нет узла (ближайший в {0:0} м).", nearest.Point.DistanceTo(p)));
            return null;
        }

        return nearest;
    }

    private static Junction Save(Document doc, Junction junction) => Apply(doc, tr =>
    {
        JunctionStorage.Write(tr, doc.Database, junction);
        return junction;
    });

    /// <summary>Записать узел и перестроить его и его улицы — одна транзакция.</summary>
    private static Junction Apply(Document doc, Func<Transaction, Junction> write)
    {
        var ed = doc.Editor;
        var config = LayerManager.LoadConfig(m => ed.WriteMessage(m));
        using var pause = RoadWatcher.Pause();
        using var tr = doc.Database.TransactionManager.StartTransaction();
        var junction = write(tr);
        Network.RebuildJunction(tr, doc.Database, ed, config, junction);

        // Перестроение уточняет точку и handle блока — возвращаем записанное.
        var stored = JunctionStorage.ReadAll(tr, doc.Database).FirstOrDefault(j => j.Id == junction.Id) ?? junction;
        tr.Commit();
        return stored;
    }
}
