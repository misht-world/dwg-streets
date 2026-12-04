using System;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using DwgStreets.Acad.Convert;
using DwgStreets.Core.Geometry;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using CoreAlignment = DwgStreets.Core.Geometry.Alignment;

[assembly: CommandClass(typeof(DwgStreets.Acad.Commands.StationCommand))]

namespace DwgStreets.Acad.Commands;

/// <summary>
/// SF_STATION — пикет и смещение точки относительно выбранной полилинии-оси, либо точка по пикету.
/// Проверяет в AutoCAD всю цепочку «полилиния → Path2 → Alignment».
/// </summary>
public sealed class StationCommand
{
    private const int ColorRed = 1;
    private const int ColorGreen = 3;

    [CommandMethod("DWGSTREETS", "SF_STATION", CommandFlags.Modal)]
    public void Station()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var ed = doc.Editor;
        if (!TryReadAxis(doc, out var axis, out var elevation))
        {
            return;
        }

        var arcs = axis.Path.Segments.Count(s => s is ArcSeg);
        ed.WriteMessage(Invariant(
            "\nОсь: длина {0:0.000} м, {1} — {2}, элементов {3} (дуг {4}).",
            axis.Length,
            StationFormat.Format(axis.StationStart),
            StationFormat.Format(axis.StationEnd),
            axis.Path.Segments.Count,
            arcs));

        while (true)
        {
            var options = new PromptPointOptions("\nУкажите точку или [Пикет]: ", "Station") { AllowNone = true };
            var result = ed.GetPoint(options);
            if (result.Status == PromptStatus.Keyword)
            {
                ShowPointAtStation(ed, axis, elevation);
                continue;
            }

            if (result.Status != PromptStatus.OK)
            {
                return;
            }

            var ucs = ed.CurrentUserCoordinateSystem;
            var wcs = result.Value.TransformBy(ucs);
            var r = axis.Project(wcs.ToVec2());
            ed.WriteMessage(Invariant(
                "\n{0} (пикет {1:0.000}), смещение {2:0.000} м {3}{4}",
                StationFormat.Format(r.Station),
                r.Station,
                Math.Abs(r.Offset),
                Side(r.Offset),
                r.Position switch
                {
                    StationPosition.Before => " — точка до начала оси",
                    StationPosition.After => " — точка за концом оси",
                    _ => string.Empty,
                }));

            // Временный вектор от оси к точке (исчезает при регенерации). DrawVector работает в ПСК.
            var toUcs = ucs.Inverse();
            ed.DrawVector(r.AxisPoint.ToPoint3d(elevation).TransformBy(toUcs), wcs.TransformBy(toUcs), ColorGreen, false);
        }
    }

    private static bool TryReadAxis(Document doc, out CoreAlignment axis, out double elevation)
    {
        axis = null!;
        elevation = 0;
        var ed = doc.Editor;
        var options = new PromptEntityOptions("\nВыберите ось (полилинию): ");
        options.SetRejectMessage("\nНужна полилиния (LWPOLYLINE).");
        options.AddAllowedClass(typeof(Polyline), true);
        var picked = ed.GetEntity(options);
        if (picked.Status != PromptStatus.OK)
        {
            return false;
        }

        using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
        var polyline = (Polyline)tr.GetObject(picked.ObjectId, OpenMode.ForRead);
        try
        {
            axis = new CoreAlignment(GeometryConvert.ToPath2(polyline));
            elevation = polyline.Elevation;
        }
        catch (GeometryException ex)
        {
            ed.WriteMessage("\nОшибка: " + ex.Message);
            return false;
        }

        tr.Commit();
        return true;
    }

    private static void ShowPointAtStation(Editor ed, CoreAlignment axis, double elevation)
    {
        var options = new PromptStringOptions("\nПикет (например 3+50 или 350): ") { AllowSpaces = true };
        var input = ed.GetString(options);
        if (input.Status != PromptStatus.OK)
        {
            return;
        }

        if (!StationFormat.TryParse(input.StringResult, out var station))
        {
            ed.WriteMessage("\nНе удалось разобрать пикет: " + input.StringResult);
            return;
        }

        if (!axis.Contains(station))
        {
            ed.WriteMessage(Invariant(
                "\nПикет вне оси: допустимо {0} — {1}.", StationFormat.Format(axis.StationStart), StationFormat.Format(axis.StationEnd)));
            return;
        }

        var p = axis.PointAt(station);
        ed.WriteMessage(Invariant("\n{0}: X = {1:0.000}, Y = {2:0.000}", StationFormat.Format(station), p.X, p.Y));

        // Временная засечка: 5 м влево (зелёная) и 5 м вправо (красная) по нормали к оси.
        var toUcs = ed.CurrentUserCoordinateSystem.Inverse();
        var center = p.ToPoint3d(elevation).TransformBy(toUcs);
        ed.DrawVector(center, axis.PointAt(station, 5).ToPoint3d(elevation).TransformBy(toUcs), ColorGreen, false);
        ed.DrawVector(center, axis.PointAt(station, -5).ToPoint3d(elevation).TransformBy(toUcs), ColorRed, false);
    }

    private static string Side(double offset) =>
        Math.Abs(offset) <= DwgStreets.Core.Geometry.Tolerance.Eps ? "(на оси)" : offset > 0 ? "влево" : "вправо";

    private static string Invariant(string format, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, format, args);
}
