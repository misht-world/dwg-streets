using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Acad.Rebuild;
using SimpleRoad.Acad.Storage;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.UI.Palette;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(SimpleRoad.Acad.Commands.PaletteCommands))]

namespace SimpleRoad.Acad.Commands;

/// <summary>
/// SR_PALETTE / SR_TEMPLATE — палитра: плитки шаблонов улиц, шаблон по умолчанию, поперечник выбранной улицы. Кнопки палитры запускают служебные команды
/// SR_PALETTE_PICK / SR_PALETTE_APPLY: так выбор объектов и запись идут
/// в контексте документа и попадают в Undo.
/// </summary>
public sealed class PaletteCommands : IPaletteHost
{
    private static readonly Guid PaletteId = new("6C1F7E0A-3B9D-4E52-9A41-2D7C5B8E0F13");
    private static PaletteSet? _palette;
    private static PaletteViewModel? _vm;
    private static ObjectId _axis = ObjectId.Null;
    private static (string Name, RoadTemplate Template)? _pending;
    private static (RoadTemplate Template, string? Section)? _pendingLines;
    private static (ObjectId Axis, string ElementId, Func<Street, Street> Change)? _pendingEdit;
    private static (ObjectId Axis, string ElementId)? _pendingDelete;

    /// <summary>Элемент, ось которого выбрана в палитре; <c>null</c> — выбрана основная ось.</summary>
    private static string? _elementId;

    /// <summary>Чертежи, за выбором в которых следит палитра.</summary>
    private static readonly HashSet<Autodesk.AutoCAD.ApplicationServices.Document> Followed = new();

    [CommandMethod("SIMPLEROAD", "SR_PALETTE", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void Palette() => Show();

    [CommandMethod("SIMPLEROAD", "SR_TEMPLATE", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void Template() => Show();

    [CommandMethod("SIMPLEROAD", "SR_PALETTE_PICK", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void PalettePick()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || _vm is null)
        {
            return;
        }

        var picked = AxisPicker.Pick(doc, "\nВыберите улицу (ось, ось элемента): ");
        if (picked is not null)
        {
            LoadAxis(picked.Id);
        }
    }

    [CommandMethod("SIMPLEROAD", "SR_PALETTE_APPLY", CommandFlags.Modal | CommandFlags.NoHistory)]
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
            doc.Editor.WriteMessage("\nУлица не выбрана или в другом чертеже — нажмите «Выбрать…» в палитре.");
            return;
        }

        var result = RoadService.Assign(doc, _axis, existing => existing is null
            ? StreetTemplates.NewStreet(Guid.NewGuid().ToString("D"), pending.Name, pending.Template)
            : StreetTemplates.Reapply(existing with { Name = pending.Name }, pending.Template));
        if (result is not null)
        {
            LoadAxis(_axis);
            _vm.Status = result.Warnings.Count == 0
                ? $"Применено к «{result.Street.Name}»."
                : "Применено с предупреждениями: " + string.Join("; ", result.Warnings);
        }
    }

    [CommandMethod("SIMPLEROAD", "SR_PALETTE_LINES", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void PaletteLines()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || _vm is null || _pendingLines is not { } pending)
        {
            return;
        }

        _pendingLines = null;
        var ed = doc.Editor;
        var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "LWPOLYLINE") });
        var selection = ed.GetSelection(new PromptSelectionOptions { MessageForAdding = $"\nЛинии для шаблона «{pending.Template.Name}»: " }, filter);
        if (selection.Status != PromptStatus.OK)
        {
            _vm.Status = string.Empty;
            return;
        }

        // Оси элементов — к своей основной оси; одна улица — один раз.
        var axes = new List<ObjectId>();
        using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            foreach (var id in selection.Value.GetObjectIds())
            {
                var main = RoadService.MainAxisOf(tr, id);
                if (!axes.Contains(main))
                {
                    axes.Add(main);
                }
            }
        }

        var done = 0;
        var warnings = 0;
        foreach (var id in axes)
        {
            var result = RoadService.Assign(doc, id, existing => existing is null
                ? StreetTemplates.NewStreet(Guid.NewGuid().ToString("D"), "Улица", pending.Template) with { CategoryId = pending.Section }
                : StreetTemplates.Reapply(existing, pending.Template) with { CategoryId = pending.Section });
            if (result is not null)
            {
                done++;
                warnings += result.Warnings.Count;
            }
        }

        _vm.Status = $"«{pending.Template.Name}»: улиц — {done}" + (warnings > 0 ? $", предупреждений — {warnings} (см. командную строку)." : ".");
        if (axes.Count > 0)
        {
            LoadAxis(axes[axes.Count - 1]);
        }
    }

    public void RequestPickRoad() => Send("_SR_PALETTE_PICK ");

    public void RequestApplyToLines(RoadTemplate template, string? section)
    {
        _pendingLines = (template, section);
        Send("_SR_PALETTE_LINES ");
    }

    public void RequestApply(string roadName, RoadTemplate template)
    {
        _pending = (roadName, template);
        Send("_SR_PALETTE_APPLY ");
    }

    public (IReadOnlyList<TemplateSection> Sections, IReadOnlyList<string> Errors) LoadLibrary()
    {
        var library = Templates.Load();
        return (library.Sections, library.Errors);
    }

    public string SaveToLibrary(RoadTemplate template, string sectionFolder) => Templates.SaveToUser(template, sectionFolder);

    public string? LoadDefaultTemplateId() => PresetStore.Load().Street.DefaultTemplate;

    public void SaveDefaultTemplate(string templateId) => PresetStore.SetDefaultTemplate(templateId);

    public (IReadOnlyList<ElementTemplate> Templates, IReadOnlyList<string> Errors) LoadElements()
    {
        var errors = new List<string>();
        return (ElementTemplates.Load(errors), errors);
    }

    public void RequestAddElement(ElementTemplate template, ElementAddOptions? options = null)
    {
        ElementCommands.Pending = template;
        ElementCommands.PendingTapers = options is null ? null : () => (options.TaperFirst, options.TaperSecond);
        Send("_SR_ADD ");
    }

    /// <summary>Вставка элемента закончилась (или отменена) — палитра убирает её параметры из строки подсказки.</summary>
    internal static void ActionEnded() => _vm?.EndAction();

    public void RequestEditElement(string elementId, Func<Street, Street> change)
    {
        _pendingEdit = (_axis, elementId, change);
        Send("_SR_PALETTE_ELEMENT ");
    }

    /// <summary>Отложенное изменение элемента из палитры (забирается командой SR_PALETTE_ELEMENT).</summary>
    internal static (ObjectId Axis, string ElementId, Func<Street, Street> Change)? TakePendingEdit()
    {
        var edit = _pendingEdit;
        _pendingEdit = null;
        return edit;
    }

    /// <summary>Показать в палитре (если она открыта) улицу и свойства её элемента.</summary>
    internal static void ShowElement(ObjectId mainId, string? elementId)
    {
        if (_palette is not null && !mainId.IsErased)
        {
            LoadAxis(mainId, elementId);
        }
    }

    private static void Show()
    {
        if (_palette is null)
        {
            var host = new PaletteCommands();
            // Правки разреза одного действия (смена типа, назначения полосы) — одной командой: после события UI.
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            _vm = new PaletteViewModel(host, a => dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, a));
            _palette = new PaletteSet("Simple Road", PaletteId)
            {
                Style = PaletteSetStyles.ShowCloseButton | PaletteSetStyles.ShowAutoHideButton | PaletteSetStyles.ShowPropertiesMenu,
                MinimumSize = new System.Drawing.Size(340, 500),
            };
            _palette.AddVisual("Улицы", new PaletteView { DataContext = _vm });
            foreach (Autodesk.AutoCAD.ApplicationServices.Document d in AcApp.DocumentManager)
            {
                Follow(d);
            }

            AcApp.DocumentManager.DocumentCreated += (_, e) => Follow(e.Document);
            AcApp.DocumentManager.DocumentToBeDestroyed += (_, e) => Followed.Remove(e.Document);
            AcApp.DocumentManager.DocumentActivated += (_, e) => SelectionChanged(e.Document);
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

    /// <summary>Палитра следит за выбором в чертеже <paramref name="doc"/> (docs/palette-plan.md, П1).</summary>
    private static void Follow(Autodesk.AutoCAD.ApplicationServices.Document doc)
    {
        if (Followed.Add(doc))
        {
            doc.ImpliedSelectionChanged += (_, _) => SelectionChanged(doc);
        }
    }

    /// <summary>
    /// Выбор в чертеже изменился (вне команд): выделена ось улицы или её элемента — палитра показывает её; выделение
    /// снято — библиотеку. Выделены только другие объекты — палитра не меняется.
    /// </summary>
    private static void SelectionChanged(Autodesk.AutoCAD.ApplicationServices.Document doc)
    {
        if (_palette is not { Visible: true } || _vm is null || doc != AcApp.DocumentManager.MdiActiveDocument || !string.IsNullOrEmpty(doc.CommandInProgress))
        {
            return;
        }

        var implied = doc.Editor.SelectImplied();
        if (implied.Status != PromptStatus.OK || implied.Value.Count == 0)
        {
            if (!_axis.IsNull)
            {
                _axis = ObjectId.Null;
                _elementId = null;
                _vm.ClearSelection();
            }

            return;
        }

        var found = ObjectId.Null;
        using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            foreach (var id in implied.Value.GetObjectIds().Take(50))
            {
                if (tr.GetObject(id, OpenMode.ForRead) is Polyline pl && (AxisTag.Read(pl) is not null || StreetStorage.HasRoad(tr, pl)))
                {
                    found = id;
                    break;
                }
            }

            tr.Commit();
        }

        if (!found.IsNull)
        {
            LoadAxis(found);
        }
    }

    /// <summary>Палитра вернулась от элемента к улице.</summary>
    public void ShowStreet() => _elementId = null;

    public void RequestDeleteElement(string elementId)
    {
        _pendingDelete = (_axis, elementId);
        _elementId = null;
        Send("_SR_PALETTE_DELETE ");
    }

    /// <summary>
    /// «Удалить» в палитре: стирается ось элемента — дальше как ERASE (элемент снимается с улицы, связанная площадка
    /// кармана — вместе с ним, улица перестраивается по окончании команды). Оси нет — элемент снимается с модели.
    /// </summary>
    [CommandMethod("SIMPLEROAD", "SR_PALETTE_DELETE", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void PaletteDelete()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || _pendingDelete is not { } pending)
        {
            return;
        }

        _pendingDelete = null;
        if (pending.Axis.IsNull || pending.Axis.IsErased || pending.Axis.Database != doc.Database)
        {
            doc.Editor.WriteMessage("\nУлица не выбрана или в другом чертеже — выберите ось элемента.");
            return;
        }

        var erased = false;
        using (var tr = doc.Database.TransactionManager.StartTransaction())
        {
            var street = StreetStorage.Read(tr, tr.GetObject(pending.Axis, OpenMode.ForRead));
            var element = street?.Elements.FirstOrDefault(e => e.Id == pending.ElementId);
            if (element?.AxisHandle is { } handle && Handles.Find(doc.Database, handle) is { IsNull: false, IsErased: false } id)
            {
                tr.GetObject(id, OpenMode.ForWrite).Erase();
                erased = true;
            }

            tr.Commit();
        }

        if (!erased)
        {
            var result = RoadService.Assign(doc, pending.Axis, existing =>
                existing is null ? throw new GeometryException("Модель улицы не читается.") : ElementAxes.Without(existing, new[] { pending.ElementId }));
            if (result is not null)
            {
                RoadService.Report(doc.Editor, result);
            }
        }

        doc.Editor.WriteMessage($"\nЭлемент {pending.ElementId} удалён (Undo — вернуть).");
    }

    /// <summary>
    /// Чертёж изменён не из палитры (Undo, Redo, правка ручками) — перечитать улицу, которую показывает палитра:
    /// разрез и свойства должны совпадать с чертежом, иначе следующая правка вернёт отменённое.
    /// </summary>
    internal static void Refresh(Autodesk.AutoCAD.ApplicationServices.Document doc)
    {
        if (_palette is null || _vm is null || _axis.IsNull || _axis.Database != doc.Database)
        {
            return;
        }

        if (_axis.IsErased)
        {
            _axis = ObjectId.Null;
            _elementId = null;
            _vm.ClearSelection();
            return;
        }

        LoadAxis(_axis, _elementId);
    }

    /// <summary>
    /// Загрузить улицу в палитру. Выбрана ось элемента — показываются и его свойства; <paramref name="elementId"/> —
    /// элемент, если выбрана основная ось.
    /// </summary>
    private static void LoadAxis(ObjectId id, string? elementId = null)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || _vm is null)
        {
            return;
        }

        using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
        if (!id.IsNull && tr.GetObject(id, OpenMode.ForRead) is Polyline picked && AxisTag.Read(picked) is { } link)
        {
            elementId = link.ElementId;
        }

        id = RoadService.MainAxisOf(tr, id);
        var axis = (Polyline)tr.GetObject(id, OpenMode.ForRead);
        Street? road = null;
        try
        {
            road = StreetStorage.Read(tr, axis);
        }
        catch (JsonException ex)
        {
            doc.Editor.WriteMessage("\nМодель улицы не читается: " + ex.Message);
        }

        _axis = id;
        _elementId = road?.Elements.Any(e => e.Id == elementId) == true ? elementId : null;
        var info = string.Format(CultureInfo.InvariantCulture, "Ось {0} · {1:0.#} м", axis.Handle, axis.Length);
        // Линия стрелок: полосы под ней и манёвры (по узлам улицы) — в палитру.
        IReadOnlyList<LaneArrow>? lanes = null;
        if (road?.Elements.FirstOrDefault(e => e.Id == _elementId) is { Attach: AttachKind.Arrows } arrows)
        {
            try
            {
                lanes = LaneArrows.Resolve(GeometryConvert.ToPath2(axis), road, arrows, Network.ArmsOf(tr, doc.Database, road.Id));
            }
            catch (GeometryException ex)
            {
                doc.Editor.WriteMessage("\nСтрелки: " + ex.Message);
            }
        }

        _vm.LoadRoad(info, road, _elementId, lanes);
        tr.Commit();
    }

    private static void Send(string command)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;

        // Esc-Esc прерывает текущую команду, если она есть.
        doc?.SendStringToExecute("\x1B\x1B" + command, true, false, false);
    }
}
