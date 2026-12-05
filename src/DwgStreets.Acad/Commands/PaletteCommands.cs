using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using DwgStreets.Acad.Rebuild;
using DwgStreets.Acad.Storage;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;
using DwgStreets.UI.Palette;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using Region = DwgStreets.Core.Model.Region;

[assembly: CommandClass(typeof(DwgStreets.Acad.Commands.PaletteCommands))]

namespace DwgStreets.Acad.Commands;

/// <summary>
/// SF_PALETTE / SF_TEMPLATE — палитра: вкладки «Шаблон» и «Участки и события». Кнопки палитры запускают служебные команды
/// SF_PALETTE_PICK / SF_PALETTE_APPLY / SF_PALETTE_EVENTS / SF_PALETTE_SHOW: так выбор объектов и запись идут
/// в контексте документа и попадают в Undo.
/// </summary>
public sealed class PaletteCommands : IPaletteHost
{
    private static readonly Guid PaletteId = new("6C1F7E0A-3B9D-4E52-9A41-2D7C5B8E0F13");
    private static PaletteSet? _palette;
    private static TemplateEditorViewModel? _vm;
    private static EventsEditorViewModel? _events;
    private static ObjectId _axis = ObjectId.Null;
    private static (string Name, RoadTemplate Template)? _pending;
    private static (IReadOnlyList<Region> Regions, IReadOnlyList<RoadEvent> Events)? _pendingEvents;
    private static (double From, double To)? _pendingShow;

    [CommandMethod("DWGSTREETS", "SF_PALETTE", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void Palette() => Show();

    [CommandMethod("DWGSTREETS", "SF_TEMPLATE", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void Template() => Show();

    [CommandMethod("DWGSTREETS", "SF_PALETTE_PICK", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void PalettePick()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || _vm is null)
        {
            return;
        }

        var picked = AxisPicker.Pick(doc, "\nВыберите ось для палитры: ");
        if (picked is not null)
        {
            LoadAxis(picked.Id);
        }
    }

    [CommandMethod("DWGSTREETS", "SF_PALETTE_APPLY", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void PaletteApply()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || _vm is null || _pending is not { } pending)
        {
            return;
        }

        _pending = null;
        if (_axis.IsNull || _axis.IsErased || _axis.Database != doc.Database)
        {
            doc.Editor.WriteMessage("\nОсь не выбрана или в другом чертеже — нажмите «Выбрать ось…».");
            return;
        }

        var result = RoadService.Assign(doc, _axis, existing => existing is null
            ? new Road(Guid.NewGuid().ToString("D"), pending.Name, pending.Template)
            : existing with { Name = pending.Name, Template = pending.Template });
        if (result is not null)
        {
            _vm.MarkApplied(result.Warnings.Count == 0
                ? $"Применено к «{result.Road.Name}»."
                : "Применено с предупреждениями: " + string.Join("; ", result.Warnings));
            _events?.Load(_events.AxisInfo, result.Road);
        }
    }

    [CommandMethod("DWGSTREETS", "SF_PALETTE_EVENTS", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void PaletteEvents()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || _events is null || _pendingEvents is not { } pending)
        {
            return;
        }

        _pendingEvents = null;
        if (_axis.IsNull || _axis.IsErased || _axis.Database != doc.Database)
        {
            doc.Editor.WriteMessage("\nОсь не выбрана или в другом чертеже — нажмите «Выбрать ось…».");
            return;
        }

        if (!_events.HasRoad)
        {
            doc.Editor.WriteMessage("\nНа оси нет дороги — сначала SF_ROAD.");
            return;
        }

        // Модель могла смениться в чертеже — берётся текущая, из палитры только участки и события.
        var result = RoadService.Assign(doc, _axis, existing => (existing ?? throw new Core.Geometry.GeometryException("модель дороги на оси не читается"))
            with { Regions = pending.Regions, Events = pending.Events });
        if (result is not null)
        {
            _events.MarkApplied(result.Road, result.Warnings.Count == 0
                ? "Перестроено."
                : "Перестроено с предупреждениями: " + string.Join("; ", result.Warnings));
        }
    }

    [CommandMethod("DWGSTREETS", "SF_PALETTE_SHOW", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void PaletteShow()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || _pendingShow is not { } show || _axis.IsNull || _axis.IsErased || _axis.Database != doc.Database)
        {
            return;
        }

        _pendingShow = null;
        using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
        var axis = (Polyline)tr.GetObject(_axis, OpenMode.ForRead);
        var road = RoadStorage.Read(tr, axis);
        var alignment = new Core.Geometry.Alignment(Convert.GeometryConvert.ToPath2(axis), road?.StationStart ?? 0);
        var from = Math.Max(alignment.StationStart, Math.Min(show.From, show.To));
        var to = Math.Min(alignment.StationEnd, Math.Max(show.From, show.To));
        var box = Core.Geometry.BBox.Empty;
        for (var i = 0; i <= 20; i++)
        {
            box = box.Include(alignment.PointAt(from + ((to - from) * i / 20)));
        }

        tr.Commit();
        Zoom(doc.Editor, box.Expand(Math.Max(30, Math.Max(box.Width, box.Height) * 0.2)));
    }

    public void RequestPickRoad() => Send("_SF_PALETTE_PICK ");

    public void RequestApplyEvents(IReadOnlyList<Region> regions, IReadOnlyList<RoadEvent> events)
    {
        _pendingEvents = (regions, events);
        Send("_SF_PALETTE_EVENTS ");
    }

    public void RequestShow(double fromStation, double toStation)
    {
        _pendingShow = (fromStation, toStation);
        Send("_SF_PALETTE_SHOW ");
    }

    public void RequestApply(string roadName, RoadTemplate template)
    {
        _pending = (roadName, template);
        Send("_SF_PALETTE_APPLY ");
    }

    public (IReadOnlyList<RoadTemplate> Templates, IReadOnlyList<string> Errors) LoadLibrary()
    {
        var library = Templates.Load();
        return (library.Templates, library.Errors);
    }

    public string SaveToLibrary(RoadTemplate template) => Templates.SaveToUser(template);

    private static void Show()
    {
        if (_palette is null)
        {
            var host = new PaletteCommands();
            _vm = new TemplateEditorViewModel(host);
            _events = new EventsEditorViewModel(host);
            _palette = new PaletteSet("DwgStreets", PaletteId)
            {
                Style = PaletteSetStyles.ShowCloseButton | PaletteSetStyles.ShowAutoHideButton | PaletteSetStyles.ShowPropertiesMenu,
                MinimumSize = new System.Drawing.Size(340, 500),
            };
            _palette.AddVisual("Шаблон", new TemplateEditorView { DataContext = _vm });
            _palette.AddVisual("Участки и события", new EventsEditorView { DataContext = _events });
        }

        _palette.Visible = true;

        // Если перед командой была выделена ось — сразу загрузить её.
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        var implied = doc?.Editor.SelectImplied();
        if (implied?.Status == PromptStatus.OK)
        {
            foreach (var id in implied.Value.GetObjectIds())
            {
                if (id.ObjectClass.IsDerivedFrom(RXObject.GetClass(typeof(Polyline))))
                {
                    LoadAxis(id);
                    break;
                }
            }
        }
    }

    /// <summary>Модель дороги изменена не из палитры (ручками) — обновить палитру, если в ней эта ось.</summary>
    internal static void RoadChanged(ObjectId axisId)
    {
        if (_palette is not null && axisId == _axis && !axisId.IsErased)
        {
            LoadAxis(axisId);
        }
    }

    private static void LoadAxis(ObjectId id)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || _vm is null)
        {
            return;
        }

        using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
        var axis = (Polyline)tr.GetObject(id, OpenMode.ForRead);
        Road? road = null;
        try
        {
            road = RoadStorage.Read(tr, axis);
        }
        catch (JsonException ex)
        {
            doc.Editor.WriteMessage("\nМодель дороги не читается: " + ex.Message);
        }

        _axis = id;
        var info = string.Format(CultureInfo.InvariantCulture, "Ось {0} · {1:0.##} м", axis.Handle, axis.Length);
        _vm.LoadRoad(info, road);
        _events?.Load(info, road);
        tr.Commit();
    }

    /// <summary>Показать на экране прямоугольник плана (в МСК, вид в плане).</summary>
    private static void Zoom(Editor ed, Core.Geometry.BBox box)
    {
        using var view = ed.GetCurrentView();
        var toDcs = (Matrix3d.Rotation(-view.ViewTwist, view.ViewDirection, view.Target)
                     * Matrix3d.Displacement(view.Target - Point3d.Origin)
                     * Matrix3d.PlaneToWorld(view.ViewDirection)).Inverse();
        var a = new Point3d(box.MinX, box.MinY, 0).TransformBy(toDcs);
        var b = new Point3d(box.MaxX, box.MaxY, 0).TransformBy(toDcs);
        var width = Math.Abs(b.X - a.X);
        var height = Math.Abs(b.Y - a.Y);
        var ratio = view.Width / view.Height;
        if (width / height > ratio)
        {
            height = width / ratio;
        }
        else
        {
            width = height * ratio;
        }

        view.CenterPoint = new Point2d((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        view.Width = width;
        view.Height = height;
        ed.SetCurrentView(view);
    }

    private static void Send(string command)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;

        // Esc-Esc прерывает текущую команду, если она есть.
        doc?.SendStringToExecute("\x1B\x1B" + command, true, false, false);
    }
}
