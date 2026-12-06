using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using DwgStreets.Acad.Rebuild;
using DwgStreets.Acad.Storage;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;
using DwgStreets.UI.Palette;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(DwgStreets.Acad.Commands.PaletteCommands))]

namespace DwgStreets.Acad.Commands;

/// <summary>
/// DS_PALETTE / DS_TEMPLATE — палитра: плитки шаблонов улиц, шаблон по умолчанию, поперечник выбранной улицы. Кнопки палитры запускают служебные команды
/// DS_PALETTE_PICK / DS_PALETTE_APPLY: так выбор объектов и запись идут
/// в контексте документа и попадают в Undo.
/// </summary>
public sealed class PaletteCommands : IPaletteHost
{
    private static readonly Guid PaletteId = new("6C1F7E0A-3B9D-4E52-9A41-2D7C5B8E0F13");
    private static PaletteSet? _palette;
    private static TemplateEditorViewModel? _vm;
    private static ObjectId _axis = ObjectId.Null;
    private static (string Name, RoadTemplate Template)? _pending;

    [CommandMethod("DWGSTREETS", "DS_PALETTE", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void Palette() => Show();

    [CommandMethod("DWGSTREETS", "DS_TEMPLATE", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void Template() => Show();

    [CommandMethod("DWGSTREETS", "DS_PALETTE_PICK", CommandFlags.Modal | CommandFlags.NoHistory)]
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

    [CommandMethod("DWGSTREETS", "DS_PALETTE_APPLY", CommandFlags.Modal | CommandFlags.NoHistory)]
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
            ? StreetTemplates.NewStreet(Guid.NewGuid().ToString("D"), pending.Name, pending.Template)
            : StreetTemplates.Reapply(existing with { Name = pending.Name }, pending.Template));
        if (result is not null)
        {
            _vm.MarkApplied(result.Warnings.Count == 0
                ? $"Применено к «{result.Street.Name}»."
                : "Применено с предупреждениями: " + string.Join("; ", result.Warnings));
        }
    }

    public void RequestPickRoad() => Send("_DS_PALETTE_PICK ");

    public void RequestApply(string roadName, RoadTemplate template)
    {
        _pending = (roadName, template);
        Send("_DS_PALETTE_APPLY ");
    }

    public (IReadOnlyList<RoadTemplate> Templates, IReadOnlyList<string> Errors) LoadLibrary()
    {
        var library = Templates.Load();
        return (library.Templates, library.Errors);
    }

    public string SaveToLibrary(RoadTemplate template) => Templates.SaveToUser(template);

    public string? LoadDefaultTemplateId() => PresetStore.Load().Street.DefaultTemplate;

    public void SaveDefaultTemplate(string templateId) => PresetStore.SetDefaultTemplate(templateId);

    private static void Show()
    {
        if (_palette is null)
        {
            var host = new PaletteCommands();
            _vm = new TemplateEditorViewModel(host);
            _palette = new PaletteSet("DwgStreets", PaletteId)
            {
                Style = PaletteSetStyles.ShowCloseButton | PaletteSetStyles.ShowAutoHideButton | PaletteSetStyles.ShowPropertiesMenu,
                MinimumSize = new System.Drawing.Size(340, 500),
            };
            _palette.AddVisual("Шаблон", new TemplateEditorView { DataContext = _vm });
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
        id = RoadService.MainAxisOf(tr, id);
        var axis = (Polyline)tr.GetObject(id, OpenMode.ForRead);
        Street? road = null;
        try
        {
            road = StreetStorage.Read(tr, axis);
        }
        catch (JsonException ex)
        {
            doc.Editor.WriteMessage("\nМодель дороги не читается: " + ex.Message);
        }

        _axis = id;
        var info = string.Format(CultureInfo.InvariantCulture, "Ось {0} · {1:0.##} м", axis.Handle, axis.Length);
        _vm.LoadRoad(info, road);
        tr.Commit();
    }

    private static void Send(string command)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;

        // Esc-Esc прерывает текущую команду, если она есть.
        doc?.SendStringToExecute("\x1B\x1B" + command, true, false, false);
    }
}
