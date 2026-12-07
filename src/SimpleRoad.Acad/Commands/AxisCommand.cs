using System;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Acad.Display;
using SimpleRoad.Core.Geometry;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(SimpleRoad.Acad.Commands.AxisCommand))]

namespace SimpleRoad.Acad.Commands;

/// <summary>
/// SR_RADII — вписание радиусов в вершины угла поворота полилинии-оси; «Отрезки» — одна кривая между двумя прямыми участками.
/// Полилиния может быть ломаной или уже скруглённой: дуги распознаются, их радиусы можно менять.
/// Полилиния перезаписывается только по «Готово»; Esc — отмена без изменений.
/// </summary>
public sealed class AxisCommand
{
    /// <summary>Последний введённый радиус за сеанс; до первого ввода — нет (радиус из головы не предлагается).</summary>
    private static double? _lastRadius;

    /// <summary>Минимальный радиус по шаблону дороги на выбранной оси (если задан).</summary>
    private static double? _minRadius;

    /// <summary>Радиус при самом первом вводе — из presets.json (axis.defaultRadius), если задан.</summary>
    private static double? _defaultRadius;

    [CommandMethod("SIMPLEROAD", "SR_RADII", CommandFlags.Modal)]
    public void Axis()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var ed = doc.Editor;
        var picked = AxisPicker.Pick(doc, "\nВыберите полилинию оси (ломаную или со скруглениями): ");
        if (picked is null)
        {
            return;
        }

        if (picked.Path.IsClosed)
        {
            ed.WriteMessage("\nЗамкнутая полилиния не может быть осью улицы.");
            return;
        }

        PiPolyline pis;
        try
        {
            pis = PiPolyline.FromPath(picked.Path);
        }
        catch (GeometryException ex)
        {
            ed.WriteMessage("\nОшибка: " + ex.Message);
            return;
        }

        if (pis.Count < 3)
        {
            ed.WriteMessage("\nУ полилинии нет вершин угла поворота — вписывать нечего.");
            return;
        }

        _minRadius = MinRadiusOf(doc, picked.Id);
        _defaultRadius = Storage.PresetStore.Load(m => ed.WriteMessage(m)).Axis.DefaultRadius;
        if (_minRadius is { } min)
        {
            ed.WriteMessage(string.Format(CultureInfo.InvariantCulture, "\nМинимальный радиус оси по шаблону дороги: {0:0.##} м.", min));
        }

        ed.WriteMessage(DrawingUnits.Warning(doc.Database) ?? string.Empty);
        using var markers = new TransientMarkers(ed, picked.Elevation);
        var changed = false;
        Report(ed, pis);
        Preview(markers, pis);

        while (true)
        {
            var options = new PromptPointOptions("\nУкажите вершину угла или [Все/Отрезки/Готово] <Готово>: ") { AllowNone = true, AppendKeywordsToMessage = false };
            options.Keywords.Add("All", "Все", "Все");
            options.Keywords.Add("Segments", "Отрезки", "Отрезки");
            options.Keywords.Add("Done", "Готово", "Готово");
            var result = ed.GetPoint(options);
            PiPolyline? next = null;

            if (result.Status == PromptStatus.OK)
            {
                var vertex = pis.NearestVertex(result.Value.TransformBy(ed.CurrentUserCoordinateSystem).ToVec2());
                var radius = AskRadius(ed, $"\nРадиус в {pis.Label(vertex)}", pis.Radii[vertex] > 0 ? pis.Radii[vertex] : Suggested);
                if (radius is { } r)
                {
                    next = pis.WithRadius(vertex, r);
                }
            }
            else if (result.Status == PromptStatus.Keyword && result.StringResult == "All")
            {
                var radius = AskRadius(ed, "\nРадиус во всех вершинах", Suggested);
                if (radius is { } r)
                {
                    next = pis.WithAllRadii(r);
                }
            }
            else if (result.Status == PromptStatus.Keyword && result.StringResult == "Segments")
            {
                next = Join(ed, pis);
            }
            else if (result.Status == PromptStatus.None || (result.Status == PromptStatus.Keyword && result.StringResult == "Done"))
            {
                var problems = pis.Check();
                if (problems.Count > 0)
                {
                    ed.WriteMessage("\nКривые не помещаются — исправьте радиусы или нажмите Esc для отмены.");
                    continue;
                }

                if (changed)
                {
                    Write(doc.Database, picked.Id, pis.ToPath());
                    ed.WriteMessage("\nОсь обновлена.");
                }

                return;
            }
            else
            {
                ed.WriteMessage("\nОтменено, полилиния не изменена.");
                return;
            }

            if (next is not null)
            {
                pis = next;
                changed = true;
                Report(ed, pis);
                Preview(markers, pis);
            }
        }
    }

    /// <summary>
    /// Одна кривая между двумя прямыми участками: всё между ними (вершины, кривые) заменяется одной вершиной.
    /// Удобно, когда трассу перерисовали и на месте одного поворота оказалось несколько вершин.
    /// </summary>
    private static PiPolyline? Join(Editor ed, PiPolyline pis)
    {
        var a = ed.GetPoint(new PromptPointOptions("\nПервый прямой участок (точка на нём): "));
        if (a.Status != PromptStatus.OK)
        {
            return null;
        }

        var b = ed.GetPoint(new PromptPointOptions("\nВторой прямой участок: "));
        if (b.Status != PromptStatus.OK)
        {
            return null;
        }

        var legA = pis.NearestLeg(a.Value.TransformBy(ed.CurrentUserCoordinateSystem).ToVec2());
        var legB = pis.NearestLeg(b.Value.TransformBy(ed.CurrentUserCoordinateSystem).ToVec2());
        if (legA == legB)
        {
            ed.WriteMessage("\nУказан один и тот же участок.");
            return null;
        }

        var radius = AskRadius(ed, "\nРадиус кривой между участками", Suggested);
        if (radius is not { } r)
        {
            return null;
        }

        try
        {
            var joined = pis.Joined(legA, legB, r);
            ed.WriteMessage($"\nВершины между участками заменены одной ({pis.Count - joined.Count + 1} → 1).");
            return joined;
        }
        catch (GeometryException ex)
        {
            ed.WriteMessage("\n" + ex.Message);
            return null;
        }
    }

    /// <summary>Радиус по умолчанию: минимальный по шаблону, иначе последний введённый, иначе из presets.json.</summary>
    private static double? Suggested => _minRadius ?? _lastRadius ?? _defaultRadius;

    private static double? AskRadius(Editor ed, string message, double? current)
    {
        var options = new PromptDistanceOptions(message + " (0 — без кривой)")
        {
            AllowNegative = false,
            AllowZero = true,
        };
        if (current is { } c)
        {
            options.DefaultValue = c;
            options.UseDefaultValue = true;
        }

        var result = ed.GetDistance(options);
        if (result.Status != PromptStatus.OK)
        {
            return null;
        }

        if (result.Value > 0)
        {
            _lastRadius = result.Value;
            if (_minRadius is { } min && result.Value < min - Tolerance.Eps)
            {
                ed.WriteMessage(string.Format(CultureInfo.InvariantCulture, "\nВнимание: радиус {0:0.##} м меньше минимального по шаблону ({1:0.##} м).", result.Value, min));
            }
        }

        return result.Value;
    }

    private static double? MinRadiusOf(Autodesk.AutoCAD.ApplicationServices.Document doc, ObjectId axisId)
    {
        using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
        try
        {
            return tr.GetObject(axisId, OpenMode.ForRead) is Polyline axis ? Storage.StreetStorage.Read(tr, axis)?.Template.MinAxisRadius : null;
        }
        catch (Core.Serialization.JsonException)
        {
            return null;
        }
        finally
        {
            tr.Commit();
        }
    }

    private static void Report(Editor ed, PiPolyline pis)
    {
        var radii = Enumerable.Range(1, pis.Count - 2)
            .Select(i => string.Format(CultureInfo.InvariantCulture, "{0} R={1:0.##}", pis.Label(i), pis.Radii[i]));
        ed.WriteMessage("\n" + string.Join(", ", radii));
        foreach (var problem in pis.Check())
        {
            ed.WriteMessage("\n  ! " + problem.Message);
        }
    }

    /// <summary>Ломаная ВУ (пурпурная), подписи радиусов, ось с кривыми (жёлтая); проблемные ВУ — красным.</summary>
    private static void Preview(TransientMarkers markers, PiPolyline pis)
    {
        markers.Clear();
        var problems = pis.Check().Select(p => p.Vertex).ToList();
        for (var i = 0; i < pis.Count - 1; i++)
        {
            markers.Line(pis.Points[i], pis.Points[i + 1], TransientMarkers.Magenta);
        }

        for (var i = 1; i < pis.Count - 1; i++)
        {
            var color = problems.Contains(i) ? TransientMarkers.Red : TransientMarkers.Magenta;
            markers.Circle(pis.Points[i], markers.Size * 0.4, color);
            markers.Text(
                pis.Points[i] + new Vec2(markers.Size * 0.6, markers.Size * 0.6),
                string.Format(CultureInfo.InvariantCulture, "{0} R={1:0.##}", pis.Label(i), pis.Radii[i]),
                color);
        }

        markers.Arrow(pis.Points[0], pis.Points[1] - pis.Points[0], TransientMarkers.Cyan);
        if (problems.Count == 0)
        {
            markers.Path(pis.ToPath(), TransientMarkers.Yellow);
        }
    }

    private static void Write(Database db, ObjectId id, Path2 path)
    {
        using var tr = db.TransactionManager.StartTransaction();
        var polyline = (Polyline)tr.GetObject(id, OpenMode.ForWrite);
        GeometryConvert.WritePath(polyline, path);
        tr.Commit();
    }
}
