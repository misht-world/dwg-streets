using System;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using DwgStreets.Acad.Convert;
using DwgStreets.Acad.Display;
using DwgStreets.Core.Geometry;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using CoreAlignment = DwgStreets.Core.Geometry.Alignment;

[assembly: CommandClass(typeof(DwgStreets.Acad.Commands.StationCommand))]

namespace DwgStreets.Acad.Commands;

/// <summary>
/// SF_STATION — пикет и смещение точки относительно полилинии-оси, либо точка по пикету.
/// Результаты показываются временной графикой до конца команды.
/// </summary>
public sealed class StationCommand
{
    [CommandMethod("DWGSTREETS", "SF_STATION", CommandFlags.Modal)]
    public void Station()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        var ed = doc.Editor;
        var picked = AxisPicker.Pick(doc, "\nВыберите ось (полилинию): ");
        if (picked is null)
        {
            return;
        }

        var axis = new CoreAlignment(picked.Path);
        using var markers = new TransientMarkers(ed, picked.Elevation);

        // Ось подсвечена, у начала — стрелка направления пикетажа.
        markers.Path(axis.Path, TransientMarkers.Cyan);
        markers.Arrow(axis.Path.Start, axis.Path.TangentAt(0), TransientMarkers.Cyan);
        markers.Text(axis.Path.Start + (axis.Path.TangentAt(0).PerpLeft * markers.Size), StationFormat.Format(axis.StationStart, 0), TransientMarkers.Cyan);

        var arcs = axis.Path.Segments.Count(s => s is ArcSeg);
        ed.WriteMessage(DrawingUnits.Warning(doc.Database) ?? string.Empty);
        ed.WriteMessage(Invariant(
            "\nОсь {0:0.00} м: {1} — {2}, отрезков {3}, дуг {4}. Стрелка — начало и направление пикетажа.",
            axis.Length,
            StationFormat.Format(axis.StationStart),
            StationFormat.Format(axis.StationEnd),
            axis.Path.Segments.Count - arcs,
            arcs));

        while (true)
        {
            var options = new PromptPointOptions("\nУкажите точку или [Пикет] <выход>: ", "Station") { AllowNone = true };
            var result = ed.GetPoint(options);
            if (result.Status == PromptStatus.Keyword)
            {
                ShowPointAtStation(ed, axis, markers);
                continue;
            }

            if (result.Status != PromptStatus.OK)
            {
                return;
            }

            var p = result.Value.TransformBy(ed.CurrentUserCoordinateSystem).ToVec2();
            var r = axis.Project(p);
            ed.WriteMessage(Invariant(
                "\n{0}, {1}{2}",
                StationFormat.Format(r.Station),
                Side(r.Offset),
                r.Position switch
                {
                    StationPosition.Before => " (точка до начала оси)",
                    StationPosition.After => " (точка за концом оси)",
                    _ => string.Empty,
                }));

            markers.Point(r.AxisPoint, TransientMarkers.Yellow);
            if (!r.AxisPoint.AlmostEquals(p))
            {
                markers.Line(r.AxisPoint, p, TransientMarkers.Yellow);
            }

            markers.Text(r.AxisPoint + (axis.DirectionAt(r.Station).PerpLeft * markers.Size), StationFormat.Format(r.Station), TransientMarkers.Yellow);
        }
    }

    private static void ShowPointAtStation(Editor ed, CoreAlignment axis, TransientMarkers markers)
    {
        var input = ed.GetString(new PromptStringOptions("\nПикет (3+50 или 350): ") { AllowSpaces = true });
        if (input.Status != PromptStatus.OK)
        {
            return;
        }

        if (!StationFormat.TryParse(input.StringResult, out var station))
        {
            ed.WriteMessage("\nНе понял пикет: " + input.StringResult);
            return;
        }

        if (!axis.Contains(station))
        {
            ed.WriteMessage(Invariant(
                "\nПикет вне оси ({0} — {1}).", StationFormat.Format(axis.StationStart), StationFormat.Format(axis.StationEnd)));
            return;
        }

        var p = axis.PointAt(station);
        ed.WriteMessage(Invariant("\n{0}: X = {1:0.000}, Y = {2:0.000}", StationFormat.Format(station), p.X, p.Y));

        // Засечка поперёк оси: влево зелёная, вправо красная.
        markers.Point(p, TransientMarkers.Green);
        markers.Line(p, axis.PointAt(station, markers.Size * 2), TransientMarkers.Green);
        markers.Line(p, axis.PointAt(station, -markers.Size * 2), TransientMarkers.Red);
        markers.Text(axis.PointAt(station, markers.Size * 2.5), StationFormat.Format(station), TransientMarkers.Green);
    }

    private static string Side(double offset) =>
        Math.Abs(offset) <= DwgStreets.Core.Geometry.Tolerance.Eps
            ? "на оси"
            : Invariant("{0:0.00} м {1}", Math.Abs(offset), offset > 0 ? "влево" : "вправо");

    private static string Invariant(string format, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, format, args);
}
