using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Acad.Rebuild;
using SimpleRoad.Acad.Storage;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(SimpleRoad.Acad.Commands.ElementCommands))]

namespace SimpleRoad.Acad.Commands;

/// <summary>
/// SR_ADD — доп. полоса, карман, площадка остановки, боковой проезд, въезд, поперечный тротуар или велопереезд
/// щелчками (SPEC v2 §3.4). Улица — ближайшая к первой точке, сторона — по первой точке; для поперечного тротуара и
/// велопереезда — улица, основную ось которой пересекает их ось. Доп. полоса: начало отгона и конец возврата; боковой
/// проезд: начало съезда и конец въезда; карман: начало заезда; площадка: её начало; поперечные — начало и конец оси.
/// </summary>
public sealed class ElementCommands
{
    /// <summary>Наибольшее расстояние от щелчка до кромки проезжей части, при котором улица находится, м.</summary>
    private const double PickDistance = 15;

    /// <summary>Шаблон, выбранный плиткой палитры (иначе SR_ADD спрашивает).</summary>
    internal static ElementTemplate? Pending { get; set; }

    /// <summary>
    /// Доп. полоса: отгоны у первой и второй точки из строки подсказки палитры — читаются, когда полоса создаётся
    /// (пользователь может поменять их, пока щёлкает); <c>null</c> — оба отгона.
    /// </summary>
    internal static Func<(bool First, bool Second)>? PendingTapers { get; set; }

    /// <summary>Точка доп. полосы ближе этого к оси другой улицы — у неё нет отгона (полоса до узла), м.</summary>
    private const double AxisSnap = 2;

    [CommandMethod("SIMPLEROAD", "SR_ADD", CommandFlags.Modal)]
    public void Add()
    {
        try
        {
            AddCore();
        }
        finally
        {
            PaletteCommands.ActionEnded();
        }
    }

    private void AddCore()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var ed = doc.Editor;
        var template = Pending ?? Ask(ed);
        var tapers = Pending is null ? null : PendingTapers;
        Pending = null;
        PendingTapers = null;
        if (template is null)
        {
            return;
        }

        var first = template.Kind switch
        {
            AttachKind.ExtraLane => $"\n{template.Name}: начало полосы у кромки проезжей части (на оси другой улицы или проезда — без отгона): ",
            AttachKind.Platform => $"\n{template.Name}: начало площадки у кромки (в кармане — щёлкните в нём): ",
            AttachKind.TramPlatform => $"\n{template.Name}: начало платформы — щёлкните на трамвайном полотне со стороны платформы: ",
            AttachKind.SideRoad => $"\n{template.Name}: начало съезда у кромки проезжей части: ",
            AttachKind.Driveway => $"\n{template.Name}: место въезда у кромки проезжей части: ",
            AttachKind.CrossSidewalk or AttachKind.BikeCrossing => $"\n{template.Name}: начало оси (по одну сторону улицы): ",
            AttachKind.Arrows => $"\n{template.Name}: начало линии поперёк полос (стрелки встанут хвостом на линию): ",
            _ => $"\n{template.Name}: начало заезда у кромки проезжей части: ",
        };
        if (Point(ed, first, null) is not { } p0)
        {
            return;
        }

        var strip = template.Kind is AttachKind.CrossSidewalk or AttachKind.BikeCrossing or AttachKind.Arrows;
        if (template.Kind == AttachKind.Driveway)
        {
            AddDriveway(doc, template, p0);
            return;
        }

        (ObjectId Id, Path2 Path) target = (ObjectId.Null, null!); // поперечные полосы — улица по оси, ниже
        if (!strip)
        {
            if (Nearest(doc.Database, p0) is not { } near)
            {
                ed.WriteMessage($"\nРядом с точкой нет улицы (дальше {PickDistance:0} м от кромки) — щёлкните у кромки проезжей части.");
                return;
            }

            target = near;
        }

        Vec2? p1 = null;
        if (template.Kind is AttachKind.ExtraLane or AttachKind.SideRoad || strip)
        {
            var second = template.Kind switch
            {
                AttachKind.SideRoad => $"\n{template.Name}: конец въезда (у конца улицы — до конца): ",
                AttachKind.CrossSidewalk or AttachKind.BikeCrossing => $"\n{template.Name}: конец оси (по другую сторону): ",
                AttachKind.Arrows => $"\n{template.Name}: конец линии (через нужные полосы): ",
                _ => $"\n{template.Name}: конец полосы (у конца улицы, на оси другой улицы или проезда — без отгона): ",
            };
            if (Point(ed, second, p0) is not { } end)
            {
                return;
            }

            p1 = end;
        }

        if (strip)
        {
            var arrows = template.Kind == AttachKind.Arrows;
            if (Crossed(doc.Database, p0, p1!.Value, arrows ? ArrowsReach : 0) is not { } crossed)
            {
                ed.WriteMessage(arrows
                    ? "\nРядом нет улицы — проведите линию поперёк полос проезжей части."
                    : "\nОсь не пересекает основную ось улицы — проведите её поперёк улицы, с одной стороны на другую.");
                return;
            }

            target = crossed;
        }

        // Доп. полоса: у точки на оси другой улицы (узел) отгона нет; у бокового проезда — решает Core.
        var (taperFirst, taperSecond) = tapers?.Invoke() ?? (true, true);
        if (template.Kind == AttachKind.ExtraLane && p1 is { } last)
        {
            taperFirst &= !OnOtherAxis(doc.Database, p0, target.Id);
            taperSecond &= !OnOtherAxis(doc.Database, last, target.Id);
        }

        string? added = null;
        var result = RoadService.Assign(doc, target.Id, existing =>
        {
            if (existing is null)
            {
                throw new GeometryException("Модель улицы не читается.");
            }

            var (street, element) = ElementEdits.Add(target.Path, existing, template, p0, p1, taperFirst, taperSecond);
            added = element.Id;
            return street;
        });
        if (result is null)
        {
            return;
        }

        RoadService.Report(ed, result);
        var pair = template.Kind == AttachKind.Stop
            ? result.Street.Elements.FirstOrDefault(e => e.HostId == added)?.Id is { } platform ? $": карман {added} и площадка {platform} (связаны)" : $" {added}"
            : $" {added}";
        ed.WriteMessage($"\n{template.Name}{pair} — на улице «{result.Street.Name}». Свойства — в палитре (выберите ось элемента).");
        PaletteCommands.ShowElement(target.Id, added);
    }

    /// <summary>
    /// Въезд: две точки оси в любом порядке — одна со стороны дороги (ось продлевается до кромки), другая — конец; или
    /// после первой (у кромки) опция «Граница» — полилиния контура участка, до которой въезд дотягивается и при её
    /// правке обновляется.
    /// </summary>
    private static void AddDriveway(Document doc, ElementTemplate template, Vec2 p0)
    {
        var ed = doc.Editor;
        var options = new PromptPointOptions($"\n{template.Name}: конец въезда (угол — по шаблону) или [Граница]: ", "Boundary")
        {
            UseBasePoint = true,
            BasePoint = p0.ToPoint3d().TransformBy(ed.CurrentUserCoordinateSystem.Inverse()),
        };
        var answer = ed.GetPoint(options);
        Vec2? p1 = null;
        (string Handle, Path2 Path)? boundary = null;
        if (answer.Status == PromptStatus.Keyword)
        {
            var pick = new PromptEntityOptions($"\n{template.Name}: граница участка (полилиния): ");
            pick.SetRejectMessage("\nНужна полилиния.");
            pick.AddAllowedClass(typeof(Polyline), exactMatch: true);
            var picked = ed.GetEntity(pick);
            if (picked.Status != PromptStatus.OK)
            {
                return;
            }

            using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
            var line = (Polyline)tr.GetObject(picked.ObjectId, OpenMode.ForRead);
            if (AxisTag.Read(line) is not null || StreetStorage.HasRoad(tr, line))
            {
                ed.WriteMessage("\nЭто ось Simple Road — границей участка она быть не может.");
                return;
            }

            boundary = (line.Handle.ToString(), GeometryConvert.ToPath2(line));
            tr.Commit();
        }
        else if (answer.Status == PromptStatus.OK)
        {
            p1 = answer.Value.TransformBy(ed.CurrentUserCoordinateSystem).ToVec2();
        }
        else
        {
            return;
        }

        // Улица — у кромки которой ближняя к дороге точка (порядок щелчков любой).
        var found = Nearest(doc.Database, p0);
        if (p1 is { } q && Nearest(doc.Database, q) is { } other
            && (found is null || DistanceToEdge(doc.Database, other, q) < DistanceToEdge(doc.Database, found.Value, p0)))
        {
            found = other;
        }

        if (found is not { } target)
        {
            ed.WriteMessage($"\nРядом с точками нет улицы (дальше {PickDistance:0} м от кромки) — одна из точек должна быть у дороги.");
            return;
        }

        string? added = null;
        var result = RoadService.Assign(doc, target.Id, existing =>
        {
            if (existing is null)
            {
                throw new GeometryException("Модель улицы не читается.");
            }

            var (street, element) = ElementEdits.AddCross(target.Path, existing, template, p0, p1, boundary);
            added = element.Id;
            return street;
        });
        if (result is null)
        {
            return;
        }

        RoadService.Report(ed, result);
        ed.WriteMessage($"\n{template.Name} {added} — на улице «{result.Street.Name}»{(boundary is null ? string.Empty : ", до границы участка")}. Наклон — ручкой конца оси; свойства — в палитре.");
        PaletteCommands.ShowElement(target.Id, added);
    }

    /// <summary>SR_LANE — доп. полоса, боковой проезд, полоса ОТ или карман.</summary>
    [CommandMethod("SIMPLEROAD", "SR_LANE", CommandFlags.Modal)]
    public void Lane() => AddOf(ElementCategory.Lanes);

    /// <summary>SR_STOP — остановка (карман с площадкой), площадка или платформа трамвая.</summary>
    [CommandMethod("SIMPLEROAD", "SR_STOP", CommandFlags.Modal)]
    public void Stop() => AddOf(ElementCategory.Stops);

    /// <summary>SR_CROSSING — поперечный тротуар (переход) или велопереезд.</summary>
    [CommandMethod("SIMPLEROAD", "SR_CROSSING", CommandFlags.Modal)]
    public void Crossing() => AddOf(ElementCategory.Crossings);

    /// <summary>SR_ARROWS — стрелки манёвров.</summary>
    [CommandMethod("SIMPLEROAD", "SR_ARROWS", CommandFlags.Modal)]
    public void Arrows() => AddOf(ElementCategory.Arrows);

    /// <summary>SR_DRIVEWAY — въезд с территории.</summary>
    [CommandMethod("SIMPLEROAD", "SR_DRIVEWAY", CommandFlags.Modal)]
    public void Driveway() => AddOf(ElementCategory.Driveways);

    /// <summary>
    /// Элемент категории (кнопки ленты): шаблоны категории из data\elements; несколько — вопрос (по умолчанию — первый).
    /// </summary>
    private void AddOf(ElementCategory category)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var ed = doc.Editor;
        var errors = new List<string>();
        var templates = ElementTemplates.Load(errors).Where(t => ElementCategories.Of(t.Kind) == category).ToList();
        foreach (var e in errors)
        {
            ed.WriteMessage("\nШаблон элемента не прочитан: " + e);
        }

        if (templates.Count == 0)
        {
            ed.WriteMessage($"\nНет шаблонов категории «{ElementCategories.Title(category)}» (data\\elements).");
            return;
        }

        if (templates.Count > 1)
        {
            var keywords = templates.Select(t => (Global: Keyword(t.Id), Local: Keyword(t.Name))).ToArray();
            var chosen = Prompts.Keyword(ed, "Что добавить", keywords[0].Global, keywords);
            if (chosen is null)
            {
                return;
            }

            templates = new List<ElementTemplate> { templates[Array.FindIndex(keywords, k => k.Global == chosen)] };
        }

        Pending = templates[0];
        Add();
    }

    /// <summary>Изменение элемента из палитры (положение оси, соседи, ширина): в контексте документа и в Undo.</summary>
    [CommandMethod("SIMPLEROAD", "SR_PALETTE_ELEMENT", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void PaletteElement()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || PaletteCommands.TakePendingEdit() is not { } edit)
        {
            return;
        }

        if (edit.Axis.IsNull || edit.Axis.IsErased || edit.Axis.Database != doc.Database)
        {
            doc.Editor.WriteMessage("\nУлица не выбрана или в другом чертеже — выберите ось в палитре.");
            return;
        }

        var result = RoadService.Assign(doc, edit.Axis, existing =>
            existing is null ? throw new GeometryException("Модель улицы не читается.") : edit.Change(existing));
        if (result is not null)
        {
            RoadService.Report(doc.Editor, result);
            PaletteCommands.ShowElement(edit.Axis, edit.ElementId);
        }
    }

    private static ElementTemplate? Ask(Editor ed)
    {
        var errors = new List<string>();
        var templates = ElementTemplates.Load(errors);
        foreach (var e in errors)
        {
            ed.WriteMessage("\nШаблон элемента не прочитан: " + e);
        }

        if (templates.Count == 0)
        {
            ed.WriteMessage("\nНет шаблонов элементов (data\\elements).");
            return null;
        }

        var keywords = templates.Select(t => (Global: Keyword(t.Id), Local: Keyword(t.Name))).ToArray();
        var chosen = Prompts.Keyword(ed, "Что добавить", keywords[0].Global, keywords);
        return chosen is null ? null : templates[Array.FindIndex(keywords, k => k.Global == chosen)];
    }

    /// <summary>Ключевое слово из имени: «Доп. полоса» → «ДопПолоса».</summary>
    private static string Keyword(string name) =>
        string.Concat(new string(name.Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1)));

    private static Vec2? Point(Editor ed, string message, Vec2? from)
    {
        var options = new PromptPointOptions(message);
        if (from is { } f)
        {
            options.UseBasePoint = true;
            options.BasePoint = f.ToPoint3d().TransformBy(ed.CurrentUserCoordinateSystem.Inverse());
        }

        var result = ed.GetPoint(options);
        return result.Status == PromptStatus.OK ? result.Value.TransformBy(ed.CurrentUserCoordinateSystem).ToVec2() : null;
    }

    /// <summary>
    /// Улица, основную ось которой пересекает отрезок <paramref name="p0"/>–<paramref name="p1"/> (несколько — ближайшее
    /// пересечение к его середине); нет — <c>null</c>.
    /// </summary>
    /// <summary>Линия стрелок может лежать по одну сторону улицы: основная ось ищется на её продолжении, м.</summary>
    private const double ArrowsReach = 40;

    private static (ObjectId Id, Path2 Path)? Crossed(Database db, Vec2 p0, Vec2 p1, double reach = 0)
    {
        if (p0.DistanceTo(p1) <= SimpleRoad.Core.Geometry.Tolerance.Eps)
        {
            return null;
        }

        var mid = (p0 + p1) / 2;
        var dir = (p1 - p0).Normalized();
        var segment = reach > 0 ? new LineSeg(mid - (dir * reach), mid + (dir * reach)) : new LineSeg(p0, p1);
        (ObjectId Id, Path2 Path, double Distance)? best = null;
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        foreach (var id in RoadService.AllAxes(db))
        {
            var axis = (Polyline)tr.GetObject(id, OpenMode.ForRead);
            Path2 path;
            try
            {
                if (StreetStorage.Read(tr, axis) is null)
                {
                    continue;
                }

                path = GeometryConvert.ToPath2(axis);
            }
            catch (System.Exception ex) when (ex is JsonException or GeometryException)
            {
                continue;
            }

            foreach (var h in path.IntersectionParameters(segment))
            {
                var distance = path.PointAt(h).DistanceTo(mid);
                if (best is null || distance < best.Value.Distance)
                {
                    best = (id, path, distance);
                }
            }
        }

        tr.Commit();
        return best is { } b ? (b.Id, b.Path) : null;
    }

    /// <summary>Точка у основной оси другой улицы (ближе <see cref="AxisSnap"/>).</summary>
    private static bool OnOtherAxis(Database db, Vec2 p, ObjectId except)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        foreach (var id in RoadService.AllAxes(db).Where(id => id != except))
        {
            Path2 path;
            try
            {
                path = GeometryConvert.ToPath2((Polyline)tr.GetObject(id, OpenMode.ForRead));
            }
            catch (GeometryException)
            {
                continue;
            }

            if (path.PointAt(path.ClosestParameter(p)).DistanceTo(p) <= AxisSnap)
            {
                tr.Commit();
                return true;
            }
        }

        tr.Commit();
        return false;
    }

    /// <summary>Расстояние от точки до кромки проезжей части улицы (своей стороны), м.</summary>
    private static double DistanceToEdge(Database db, (ObjectId Id, Path2 Path) road, Vec2 p)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var street = StreetStorage.Read(tr, (Polyline)tr.GetObject(road.Id, OpenMode.ForRead));
        tr.Commit();
        if (street is null)
        {
            return double.MaxValue;
        }

        var (_, offset, _) = OffsetProfile.Project(road.Path, p);
        return Math.Abs(Math.Abs(offset) - StreetTemplates.EdgeOf(street.Template, offset > 0 ? Side.Left : Side.Right));
    }

    /// <summary>Улица, у кромки проезжей части которой щёлкнули: ближайшая по расстоянию до кромки своей стороны.</summary>
    private static (ObjectId Id, Path2 Path)? Nearest(Database db, Vec2 p)
    {
        (ObjectId Id, Path2 Path, double Distance)? best = null;
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        foreach (var id in RoadService.AllAxes(db))
        {
            var axis = (Polyline)tr.GetObject(id, OpenMode.ForRead);
            Street? street;
            Path2 path;
            try
            {
                street = StreetStorage.Read(tr, axis);
                path = GeometryConvert.ToPath2(axis);
            }
            catch (System.Exception ex) when (ex is JsonException or GeometryException)
            {
                continue;
            }

            if (street is null)
            {
                continue;
            }

            var (_, offset, _) = OffsetProfile.Project(path, p);
            var edge = StreetTemplates.EdgeOf(street.Template, offset > 0 ? Side.Left : Side.Right);
            var distance = Math.Abs(Math.Abs(offset) - edge);
            if (distance <= PickDistance && (best is null || distance < best.Value.Distance))
            {
                best = (id, path, distance);
            }
        }

        tr.Commit();
        return best is { } b ? (b.Id, b.Path) : null;
    }
}
