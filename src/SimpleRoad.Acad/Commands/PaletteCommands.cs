using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using SimpleRoad.Acad.Convert;
using SimpleRoad.Acad.Display;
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
    private static (ObjectId Axis, string Name, RoadTemplate Template)? _pending;
    private static (string JunctionId, Func<Junction, Junction> Change)? _pendingJunctionEdit;
    private static string? _pendingTramTurn;
    private static string? _pendingJunctionDelete;

    /// <summary>Перекрёсток, который показывает палитра; <c>null</c> — не перекрёсток.</summary>
    private static string? _junctionId;

    /// <summary>
    /// Палитра отправила команду, и та ещё не началась: снятие выделения в это время (Esc перед командой) — не повод
    /// показывать библиотеку.
    /// </summary>
    private static bool _requestPending;

    /// <summary>Подсветка угла узла («⌖» в карточке перекрёстка).</summary>
    private static TransientMarkers? _highlight;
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
        var axis = pending.Axis;
        if (axis.IsNull || axis.IsErased || axis.Database != doc.Database)
        {
            doc.Editor.WriteMessage("\nУлица не выбрана или в другом чертеже — выберите её ось в чертеже.");
            return;
        }

        var result = RoadService.Assign(doc, axis, existing => existing is null
            ? StreetTemplates.NewStreet(Guid.NewGuid().ToString("D"), pending.Name, pending.Template)
            : StreetTemplates.Reapply(existing with { Name = pending.Name }, pending.Template));
        if (result is not null)
        {
            LoadAxis(axis, axis == _axis ? _elementId : null);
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
            // Шаблон из раздела «Проезды» — улица-проезд: её концы внутри других улиц примыкают к ним.
            var passage = string.Equals(pending.Section, TemplateLibrary.PassageSection, StringComparison.CurrentCultureIgnoreCase);
            var result = RoadService.Assign(doc, id, existing => existing is null
                ? StreetTemplates.NewStreet(Guid.NewGuid().ToString("D"), passage ? "Проезд" : "Улица", pending.Template) with { CategoryId = pending.Section, IsPassage = passage }
                : StreetTemplates.Reapply(existing, pending.Template) with { CategoryId = pending.Section, IsPassage = passage });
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
        _pending = (_axis, roadName, template);
        Send("_SR_PALETTE_APPLY ");
    }

    public void RequestJunctionEdit(string junctionId, Func<Junction, Junction> change)
    {
        _pendingJunctionEdit = (junctionId, change);
        Send("_SR_PALETTE_JUNCTION ");
    }

    public void RequestTramTurn(string junctionId)
    {
        _pendingTramTurn = junctionId;
        Send("_SR_PALETTE_TRAMTURN ");
    }

    public void RequestDeleteJunction(string junctionId)
    {
        _pendingJunctionDelete = junctionId;
        Send("_SR_PALETTE_JUNCTION_DELETE ");
    }

    /// <summary>Правка узла из карточки: записать, перестроить узел и его улицы, обновить карточку.</summary>
    [CommandMethod("SIMPLEROAD", "SR_PALETTE_JUNCTION", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void PaletteJunction()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || _pendingJunctionEdit is not { } pending)
        {
            return;
        }

        _pendingJunctionEdit = null;
        if (JunctionCommands.Find(doc, pending.JunctionId) is not { } junction)
        {
            doc.Editor.WriteMessage("\nУзла больше нет.");
            return;
        }

        var changed = pending.Change(junction);
        if (!changed.Equals(junction))
        {
            JunctionCommands.Save(doc, changed);
        }

        ShowJunction(doc, pending.JunctionId);
    }

    /// <summary>«+ Поворот» в карточке: щелчки по путям у этого узла (как SR_JUNCTION → Трамвай), затем карточка.</summary>
    [CommandMethod("SIMPLEROAD", "SR_PALETTE_TRAMTURN", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void PaletteTramTurn()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || _pendingTramTurn is not { } id)
        {
            return;
        }

        _pendingTramTurn = null;
        if (JunctionCommands.Find(doc, id) is { } junction)
        {
            JunctionCommands.TramTurns(doc, junction);
        }

        if (_vm is not null)
        {
            _vm.Status = string.Empty;
        }

        ShowJunction(doc, id);
    }

    /// <summary>«Удалить узел» в карточке.</summary>
    [CommandMethod("SIMPLEROAD", "SR_PALETTE_JUNCTION_DELETE", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void PaletteJunctionDelete()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || _pendingJunctionDelete is not { } id)
        {
            return;
        }

        _pendingJunctionDelete = null;
        if (JunctionCommands.Find(doc, id) is { } junction)
        {
            JunctionCommands.Delete(doc, junction);
        }

        _junctionId = null;
        if (_vm is not null)
        {
            _vm.ClearSelection();
            _vm.Status = "Узел удалён, улицы перестроены без него. Вернуть — Undo (Ctrl+Z).";
        }
    }

    /// <summary>Подсветить угол узла в чертеже (дуга кромки и метка); снимается при следующей подсветке или смене выбора.</summary>
    public void HighlightCorner(string junctionId, string cornerKey)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        ClearHighlight();
        if (doc is null)
        {
            return;
        }

        using (doc.LockDocument())
        {
            if (JunctionCommands.Find(doc, junctionId) is not { } junction
                || JunctionCommands.Geometry(doc, junction).Corners.FirstOrDefault(c => c.Key == cornerKey)?.Curb is not { } arc)
            {
                return;
            }

            _highlight = new TransientMarkers(doc.Editor, 0);
            var path = new Path2(new SimpleRoad.Core.Geometry.Segment[] { arc });
            _highlight.Path(path, TransientMarkers.Yellow);
            _highlight.Point(path.PointAt(path.Length / 2), TransientMarkers.Yellow);
        }

        doc.Editor.UpdateScreen();
    }

    private static void ClearHighlight()
    {
        _highlight?.Dispose();
        _highlight = null;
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
            doc.CommandWillStart += (_, _) => _requestPending = false;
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

        ClearHighlight();
        var implied = doc.Editor.SelectImplied();
        if (implied.Status != PromptStatus.OK || implied.Value.Count == 0)
        {
            if ((!_axis.IsNull || _junctionId is not null) && !_requestPending)
            {
                _axis = ObjectId.Null;
                _elementId = null;
                _junctionId = null;
                _vm.ClearSelection();
            }

            return;
        }

        // Ось улицы или элемента, план улицы (блок) или перекрёсток (блок узла) — что выделено первым.
        var found = ObjectId.Null;
        string? junctionId = null;
        using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            List<Junction>? junctions = null;
            foreach (var id in implied.Value.GetObjectIds().Take(50))
            {
                var entity = tr.GetObject(id, OpenMode.ForRead);
                if (entity is Polyline pl && (AxisTag.Read(pl) is not null || StreetStorage.HasRoad(tr, pl)))
                {
                    found = id;
                    break;
                }

                if (entity is BlockReference block)
                {
                    var handle = block.Handle.ToString();
                    junctions ??= JunctionStorage.ReadAll(tr, doc.Database);
                    if (junctions.FirstOrDefault(j => j.OutputBlockHandle == handle) is { } junction)
                    {
                        junctionId = junction.Id;
                        break;
                    }

                    found = StreetOfBlock(tr, doc.Database, handle);
                    if (!found.IsNull)
                    {
                        break;
                    }
                }
            }

            tr.Commit();
        }

        if (junctionId is not null)
        {
            ShowJunction(doc, junctionId);
        }
        else if (!found.IsNull)
        {
            LoadAxis(found);
        }
    }

    /// <summary>Ось улицы, план которой — блок <paramref name="handle"/>; <c>Null</c> — не план улицы.</summary>
    private static ObjectId StreetOfBlock(Transaction tr, Database db, string handle) =>
        RoadService.AllAxes(db).FirstOrDefault(id =>
        {
            try
            {
                return StreetStorage.Read(tr, tr.GetObject(id, OpenMode.ForRead))?.OutputBlockHandle == handle;
            }
            catch (JsonException)
            {
                return false;
            }
        });

    /// <summary>Показать в палитре карточку перекрёстка; узла нет — палитра показывает библиотеку.</summary>
    private static void ShowJunction(Autodesk.AutoCAD.ApplicationServices.Document doc, string junctionId)
    {
        if (_vm is null)
        {
            return;
        }

        var junction = JunctionCommands.Find(doc, junctionId);
        if (junction is null)
        {
            _junctionId = null;
            _vm.ClearSelection();
            return;
        }

        Dictionary<string, string> names;
        using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            names = Network.Index(tr, doc.Database).ToDictionary(p => p.Key, p => p.Value.Street.Name);
            tr.Commit();
        }

        _axis = ObjectId.Null;
        _elementId = null;
        _junctionId = junctionId;
        _vm.LoadJunction(junction, JunctionCommands.Geometry(doc, junction), names);
    }

    /// <summary>Палитра вернулась от элемента к улице.</summary>
    public void ShowStreet() => _elementId = null;

    /// <summary>Проблема из «Проверок»: вид по центру места, слой проверок включён.</summary>
    public void ShowPlace(Vec2 at)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is not null)
        {
            using var _ = doc.LockDocument();
            CheckCommands.ShowPlace(doc, at);
        }
    }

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
        if (_palette is null || _vm is null || doc != AcApp.DocumentManager.MdiActiveDocument)
        {
            return;
        }

        if (_junctionId is not null)
        {
            ShowJunction(doc, _junctionId);
            return;
        }

        if (_axis.IsNull || _axis.Database != doc.Database)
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
        _junctionId = null;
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

        // Проезд: имена улиц, к которым он примыкал при последнем перестроении.
        IReadOnlyList<string>? joined = null;
        if (road is { IsPassage: true, Joined.Count: > 0 })
        {
            var index = Network.Index(tr, doc.Database);
            joined = road.Joined.Where(index.ContainsKey).Select(j => index[j].Street.Name).ToList();
        }

        _vm.LoadRoad(info, road, _elementId, lanes, joined, road is null ? null : IssueLog.Of(doc.Database, road.Id) ?? Seen(doc.Database, road.Id));
        tr.Commit();
    }

    /// <summary>Улица уже перестраивалась в этом сеансе и замечаний нет — пустой список; иначе «не проверялась».</summary>
    private static IReadOnlyList<Issue>? Seen(Database db, string roadId) => IssueLog.WasBuilt(db, roadId) ? Array.Empty<Issue>() : null;

    private static void Send(string command)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return;
        }

        // Esc-Esc прерывает текущую команду, если она есть; без команды не нужен (он снял бы выделение в чертеже).
        _requestPending = true;
        var cancel = string.IsNullOrEmpty(doc.CommandInProgress) ? string.Empty : "\x1B\x1B";
        doc.SendStringToExecute(cancel + command, true, false, false);
    }
}
