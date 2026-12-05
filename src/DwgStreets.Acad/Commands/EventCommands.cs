using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using DwgStreets.Acad.Convert;
using DwgStreets.Acad.Display;
using DwgStreets.Acad.Rebuild;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.UI.Palette;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using static DwgStreets.Acad.Commands.Prompts;

[assembly: CommandClass(typeof(DwgStreets.Acad.Commands.EventCommands))]

namespace DwgStreets.Acad.Commands;

/// <summary>
/// Участки и события по длине: SF_REGION, SF_WIDEN, SF_STOP, SF_SIDEROAD, SF_DRIVEWAY, SF_EVENTS.
/// Пикеты указываются точкой на плане (проецируется на ось) или вводом с клавиатуры; сторона — по точке.
/// </summary>
public sealed class EventCommands
{
    [CommandMethod("DWGSTREETS", "SF_REGION", CommandFlags.Modal)]
    public void Region()
    {
        if (Start() is not { } started)
        {
            return;
        }

        var (doc, ed, road) = started;

        var a = Station(ed, road.Alignment, "Начало участка", null, road.Elevation);
        if (a is null)
        {
            return;
        }

        var b = Station(ed, road.Alignment, "Конец участка", a.Value.Point, road.Elevation);
        if (b is null)
        {
            return;
        }

        var (from, to) = Order(a.Value.Station, b.Value.Station);
        var template = TemplatePicker.Pick(ed, "Шаблон участка");
        if (template is null)
        {
            return;
        }

        var tIn = Number(ed, "Отгон в начале участка, м (0 — скачок)", "region.in");
        var tOut = tIn is null ? null : Number(ed, "Отгон в конце участка, м", "region.out");
        if (tIn is null || tOut is null)
        {
            return;
        }

        var region = new Region(from, to, template, tIn.Value, tOut.Value);
        Apply(doc, road, r =>
        {
            var kept = r.Regions.Where(x => x.To <= from + Tolerance.Eps || x.From >= to - Tolerance.Eps).ToList();
            if (kept.Count < r.Regions.Count)
            {
                ed.WriteMessage($"\nЗаменены перекрывающиеся участки: {r.Regions.Count - kept.Count}.");
            }

            kept.Add(region);
            return r with { Regions = kept.OrderBy(x => x.From).ToArray() };
        });
        ed.WriteMessage(Invariant("\nУчасток {0} … {1}: «{2}».", StationFormat.Format(from), StationFormat.Format(to), template.Name));
    }

    [CommandMethod("DWGSTREETS", "SF_WIDEN", CommandFlags.Modal)]
    public void Widen()
    {
        if (Start() is not { } started)
        {
            return;
        }

        var (doc, ed, road) = started;

        // Сначала — что уширяем: от этого зависит, как понимать точку (раньше элемент определялся по щелчку,
        // и щелчок по разделительной расширял её вместо добавления полосы).
        var what = Keyword(ed, "Что уширить", "Lane", ("Lane", "Полоса"), ("Element", "Элемент"));
        if (what is null)
        {
            return;
        }

        var mode = WideningMode.Element;
        if (what == "Lane")
        {
            var kw = Keyword(ed, "Где добавить полосу", "Outer", ("Outer", "Снаружи"), ("Inner", "УОси"));
            if (kw is null)
            {
                return;
            }

            mode = kw == "Inner" ? WideningMode.LaneInner : WideningMode.LaneOuter;
        }

        var a = Station(ed, road.Alignment, mode == WideningMode.Element
            ? "Точка на уширяемом элементе в начале уширения"
            : "Начало уширения (точка с той стороны от оси, где нужна полоса)", null, road.Elevation);
        if (a is null)
        {
            return;
        }

        var d = road.Distance(a.Value.Station);
        Slot slot;
        SlotAttr attr;
        if (mode == WideningMode.Element)
        {
            if (road.Section.ElementAt(d, a.Value.Offset) is not var (s, at))
            {
                ed.WriteMessage("\nТочка вне поперечника улицы.");
                return;
            }

            (slot, attr) = (s, at);
        }
        else if (NearestCarriageway(road.Section, d, a.Value.Offset) is { } found)
        {
            slot = found;
            attr = road.Section.AttrAt(slot, d);
        }
        else
        {
            ed.WriteMessage("\nС этой стороны от оси нет проезжей части.");
            return;
        }

        var b = Station(ed, road.Alignment, "Конец уширения", a.Value.Point, road.Elevation);
        if (b is null)
        {
            return;
        }

        var (from, to) = Order(a.Value.Station, b.Value.Station);
        if (road.Section.ElementIndexAt(slot, road.Distance(from)) is not { } index)
        {
            ed.WriteMessage("\nЭтот элемент добавлен событием (карман, боковой проезд). Укажите элемент шаблона.");
            return;
        }

        var fallback = mode == WideningMode.Element ? (double?)null : attr.Lane?.Width;
        ed.WriteMessage(mode == WideningMode.Element
            ? $"\nУширяется: {Labels.Of(slot.Type)} {Side(a.Value.Offset)}, элемент №{index + 1}."
            : $"\nНовая полоса {(mode == WideningMode.LaneInner ? "у оси" : "снаружи")} проезжей части {Side(a.Value.Offset)}.");
        var width = Number(ed, mode == WideningMode.Element ? "На сколько уширить, м" : "Ширина полосы, м", "widen.width." + mode, fallback, allowZero: false);
        var tIn = width is null ? null : Number(ed, "Отгон в начале (меньший пикет), м", "widen.in");
        var tOut = tIn is null ? null : Number(ed, "Отгон в конце (больший пикет), м", "widen.out");
        if (width is null || tIn is null || tOut is null)
        {
            return;
        }

        Add(doc, road, new Widening(from, to, index, width.Value, tIn.Value, tOut.Value, mode) { Side = slot.Side });
    }

    /// <summary>Основная проезжая часть со стороны точки, ближайшая к ней (боковые проезды — если основной нет).</summary>
    private static Slot? NearestCarriageway(CrossSection cs, double d, double offset)
    {
        var side = offset >= 0 ? Core.Model.Side.Left : Core.Model.Side.Right;
        var candidates = cs.On(side).Where(s => s.Type == ElementType.Carriageway && s.Width.At(d) > Tolerance.Eps).ToList();
        var main = candidates.Where(s => !s.IsSideRoad).ToList();
        double Distance(Slot s)
        {
            var inner = Math.Abs(s.InnerOffset.At(d));
            var outer = Math.Abs(s.OuterOffset.At(d));
            var x = Math.Abs(offset);
            return x < inner ? inner - x : x > outer ? x - outer : 0;
        }

        return (main.Count > 0 ? main : candidates).OrderBy(Distance).FirstOrDefault();
    }

    [CommandMethod("DWGSTREETS", "SF_STOP", CommandFlags.Modal)]
    public void Stop()
    {
        if (Start() is not { } started)
        {
            return;
        }

        var (doc, ed, road) = started;

        var p = Station(ed, road.Alignment, "Начало остановки по ходу движения (сторона — по точке)", null, road.Elevation);
        if (p is null)
        {
            return;
        }

        var side = p.Value.Offset >= 0 ? Core.Model.Side.Left : Core.Model.Side.Right;
        var d = road.Distance(p.Value.Station);
        var outerLane = road.Section.OutermostCarriagewayAt(side, d).LastOrDefault(s => s.Width.At(d) > Tolerance.Eps);
        var lane = outerLane is null ? null : road.Section.AttrAt(outerLane, d).Lane;
        if (lane is null)
        {
            ed.WriteMessage("\nНа этой стороне нет проезжей части.");
            return;
        }

        var onLane = lane.Usage is LaneUsage.BusDedicated or LaneUsage.TramShared;
        var preset = Storage.PresetStore.Load(m => ed.WriteMessage(m)).BusStop;
        var kind = Keyword(ed, "Тип остановки", onLane ? "OnLane" : "Standard", ("Standard", "Типовая"), ("Pocket", "Карман"), ("OnLane", "НаПолосе"));
        if (kind is null)
        {
            return;
        }

        // Типовая — карман из presets.json без вопросов (что не задано в файле — спросит, как «Карман»).
        if (kind == "Standard" && preset is { PocketWidth: { } pw, Approach: { } pa, Platform: { } pp, Exit: { } pe, PlatformWidth: { } ppw })
        {
            Add(doc, road, new BusPocket(p.Value.Station, pa, pp, pe, pw, ppw) { Side = side });
            return;
        }

        if (kind is "Standard" or "Pocket")
        {
            var width = Number(ed, "Ширина кармана, м", "pocket.width", preset.PocketWidth ?? lane.Width, allowZero: false);
            var approach = width is null ? null : Number(ed, "Длина отгона въезда, м", "pocket.approach", preset.Approach);
            var platform = approach is null ? null : Number(ed, "Длина посадочной площадки, м", "pocket.platform", preset.Platform, allowZero: false);
            var exit = platform is null ? null : Number(ed, "Длина отгона выезда, м", "pocket.exit", preset.Exit);
            var platformWidth = exit is null ? null : Number(ed, "Ширина посадочной площадки, м (0 — не рисовать)", "stop.platformWidth", preset.PlatformWidth);
            if (platformWidth is null)
            {
                return;
            }

            Add(doc, road, new BusPocket(p.Value.Station, approach!.Value, platform!.Value, exit!.Value, width!.Value, platformWidth.Value) { Side = side });
        }
        else
        {
            var length = Number(ed, "Длина посадочной площадки, м", "stop.length", preset.Platform, allowZero: false);
            var platformWidth = length is null ? null : Number(ed, "Ширина посадочной площадки, м", "stop.platformWidth", preset.PlatformWidth, allowZero: false);
            if (platformWidth is null)
            {
                return;
            }

            Add(doc, road, new BusStopOnLane(p.Value.Station, length!.Value, platformWidth.Value) { Side = side });
        }
    }

    /// <summary>
    /// SF_TURNLANE — поворотная полоса у перекрёстка: точка на ветви у узла, правый/левый поворот, перед/после узла.
    /// Ширина — как у соседней полосы, длина и отгон — из presets.json (70 + 30).
    /// </summary>
    [CommandMethod("DWGSTREETS", "SF_TURNLANE", CommandFlags.Modal)]
    public void TurnLane()
    {
        if (Start() is not { } started)
        {
            return;
        }

        var (doc, ed, road) = started;
        var arm = Station(ed, road.Alignment, "Точка на ветви улицы у перекрёстка", null, road.Elevation);
        if (arm is null)
        {
            return;
        }

        // Узлы этой дороги — по пикету их точек; ближайший к указанной точке.
        double? junction = null;
        using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            var stations = Storage.JunctionStorage.ReadAll(tr, doc.Database)
                .Where(j => j.RoadIds.Contains(road.Road.Id))
                .Select(j => road.Alignment.Project(j.Point))
                .Where(so => so.Position == StationPosition.Within)
                .Select(so => so.Station)
                .ToList();
            tr.Commit();
            if (stations.Count > 0)
            {
                junction = stations.OrderBy(st => Math.Abs(st - arm.Value.Station)).First();
            }
        }

        if (junction is null)
        {
            var point = Station(ed, road.Alignment, "Узла на этой улице нет. Точка перекрёстка (начало полосы у узла)", arm.Value.Point, road.Elevation);
            if (point is null)
            {
                return;
            }

            junction = point.Value.Station;
        }

        var direction = arm.Value.Station >= junction.Value ? 1 : -1;
        var turn = Keyword(ed, "Поворот", "Right", ("Right", "Правый"), ("Left", "Левый"));
        var where = turn is null ? null : Keyword(ed, "Полоса", "Before", ("Before", "Перед"), ("After", "После"));
        if (where is null)
        {
            return;
        }

        var preset = Storage.PresetStore.Load(m => ed.WriteMessage(m)).TurnLane;
        var length = Number(ed, "Длина полосы, м", "turnlane.length", preset.Length, allowZero: false);
        var taper = length is null ? null : Number(ed, "Длина отгона (сужения), м", "turnlane.taper", preset.Taper);
        var radius = taper is null ? null : Number(ed, "Радиус скругления изломов кромки, м (0 — без скругления)", "turnlane.radius", preset.Radius);
        if (radius is null)
        {
            return;
        }

        Widening lane;
        try
        {
            lane = TurnLanes.Make(road.Road, road.Alignment.Length, junction.Value, direction,
                turn == "Left" ? TurnDirection.Left : TurnDirection.Right, where == "After", length!.Value, taper!.Value, radius.Value);
        }
        catch (GeometryException ex)
        {
            ed.WriteMessage("\n" + ex.Message);
            return;
        }

        ed.WriteMessage(Invariant("\n{0} поворот, полоса {1} узла {2}: ширина {3:0.##} м, {4:0.##} + {5:0.##} м.",
            turn == "Left" ? "Левый" : "Правый", where == "After" ? "после" : "перед", StationFormat.Format(junction.Value),
            lane.Width, length.Value, taper.Value));
        Add(doc, road, lane);
    }

    [CommandMethod("DWGSTREETS", "SF_SIDEROAD", CommandFlags.Modal)]
    public void SideRoad()
    {
        if (Start() is not { } started)
        {
            return;
        }

        var (doc, ed, road) = started;

        var a = Station(ed, road.Alignment, "Начало бокового проезда — торец островка (сторона — по точке)", null, road.Elevation);
        if (a is null)
        {
            return;
        }

        var b = Station(ed, road.Alignment, "Конец бокового проезда — торец островка", a.Value.Point, road.Elevation);
        if (b is null)
        {
            return;
        }

        var (from, to) = Order(a.Value.Station, b.Value.Station);
        var side = a.Value.Offset >= 0 ? Core.Model.Side.Left : Core.Model.Side.Right;
        var d = road.Distance((from + to) / 2);
        var outerLane = road.Section.OutermostCarriagewayAt(side, d).LastOrDefault();
        var laneHint = outerLane is null ? null : road.Section.AttrAt(outerLane, d).Lane?.Width;

        var kind = Keyword(ed, "Вид", "Standard", ("Standard", "Типовой"), ("Tapered", "Отгонами"));
        if (kind is null)
        {
            return;
        }

        var separator = Number(ed, "Ширина островка (разделительной полосы), м", "side.separator");
        if (separator is null)
        {
            return;
        }

        if (kind == "Tapered")
        {
            var count = Integer(ed, "Число полос", "side.lanes", 1, 1, 4);
            var laneWidth = count is null ? null : Number(ed, "Ширина полосы, м", "side.laneWidth", laneHint, allowZero: false);
            var tIn = laneWidth is null ? null : Number(ed, "Отгон в начале, м", "side.in");
            var tOut = tIn is null ? null : Number(ed, "Отгон в конце, м", "side.out");
            if (tOut is null)
            {
                return;
            }

            var lanes = Enumerable.Range(0, count!.Value).Select(_ => new Lane(laneWidth!.Value)).ToArray();
            Add(doc, road, new SideRoad(from, to, separator.Value, lanes, tIn!.Value, tOut.Value) { Side = side });
            return;
        }

        // Типовой: точки — торцы островка; въезд и выезд полосой маневрирования или сразу (у перекрёстка).
        var preset = Storage.PresetStore.Load(m => ed.WriteMessage(m)).SideRoad;
        var startEnd = Keyword(ed, "Начало", "Lane", ("Lane", "Полоса"), ("Plain", "Перекрёсток"));
        var endEnd = startEnd is null ? null : Keyword(ed, "Конец", "Lane", ("Lane", "Полоса"), ("Plain", "Перекрёсток"));
        if (endEnd is null)
        {
            return;
        }

        var hasLane = startEnd == "Lane" || endEnd == "Lane";
        var width = Number(ed, "Ширина проезда, м", "side.width", preset.Width, allowZero: false);
        var gap = width is null ? null : Number(ed, "Отступ от велодорожки, м", "side.bikeGap", preset.BikeGap);
        double? laneLength = 0, taper = 0, entry = 0, entryRadius = 0, islandRadius = 0;
        if (gap is not null && hasLane)
        {
            laneLength = Number(ed, "Длина полосы маневрирования, м", "side.laneLength", preset.LaneLength);
            taper = laneLength is null ? null : Number(ed, "Длина сужения полосы, м", "side.taper", preset.Taper);
            entry = taper is null ? null : Number(ed, "Угол косого заезда к кромке, ° (больше 90 и меньше 180)", "side.entryAngle", preset.EntryAngle ?? Core.Model.SideRoad.DefaultEntryAngle, allowZero: false);
            entryRadius = entry is null ? null : Number(ed, "Радиус заезда, м (0 — без скругления)", "side.entryRadius", preset.EntryRadius);
            islandRadius = entryRadius is null ? null : Number(ed, "Радиус торца островка, м (0 — прямой торец)", "side.islandRadius", preset.IslandRadius);
        }

        if (gap is null || islandRadius is null)
        {
            return;
        }

        Add(doc, road, new SideRoad(from, to, separator.Value, new[] { new Lane(width!.Value) }, 0, 0)
        {
            Side = side,
            StartEnd = startEnd == "Lane" ? SideRoadEnd.Lane : SideRoadEnd.Plain,
            EndEnd = endEnd == "Lane" ? SideRoadEnd.Lane : SideRoadEnd.Plain,
            LaneLength = laneLength!.Value,
            LaneTaper = taper!.Value,
            EntryAngle = entry!.Value,
            EntryRadius = entryRadius!.Value,
            IslandRadius = islandRadius.Value,
            BikeGap = gap.Value,
        });
    }

    [CommandMethod("DWGSTREETS", "SF_DRIVEWAY", CommandFlags.Modal)]
    public void Driveway()
    {
        if (Start() is not { } started)
        {
            return;
        }

        var (doc, ed, road) = started;

        var width = Number(ed, "Ширина проезда, м", "dw.width", allowZero: false);
        var radius = width is null ? null : Number(ed, "Радиус закругления кромок, м (0 — без закругления)", "dw.radius");
        if (radius is null)
        {
            return;
        }

        var angle = 90.0;
        var through = true;
        var curb = true;
        var added = 0;
        using var markers = new TransientMarkers(ed, road.Elevation);
        while (true)
        {
            var options = new PromptPointOptions(
                Invariant(
                    "\nОсь проезда у кромки ({0:0.##} м, R {1:0.##}, {2}, {3}) или [Ширина/Радиус/Угол/Тротуар/Борт] <выход>: ",
                    width!.Value,
                    radius.Value,
                    through ? "тротуар сквозной" : "тротуар прерывается",
                    curb ? "борт в створе" : "створ открыт"),
                "Width Radius Angle Sidewalk Curb")
            {
                AllowNone = true,
            };
            var result = ed.GetPoint(options);
            if (result.Status == PromptStatus.Keyword)
            {
                switch (result.StringResult)
                {
                    case "Width":
                        width = Number(ed, "Ширина проезда, м", "dw.width", width, allowZero: false) ?? width;
                        break;
                    case "Radius":
                        radius = Number(ed, "Радиус закругления, м", "dw.radius", radius) ?? radius;
                        break;
                    case "Angle":
                        angle = Number(ed, "Угол к направлению пикетажа, ° (90 — перпендикулярно)", "dw.angle", angle) ?? angle;
                        break;
                    case "Sidewalk":
                        through = Keyword(ed, "Тротуар через проезд", through ? "Through" : "Cut", ("Through", "Сквозной"), ("Cut", "Прерывается")) is not "Cut";
                        break;
                    case "Curb":
                        curb = Keyword(ed, "Бортовой камень между проезжей частью и проездом", curb ? "Yes" : "No", ("Yes", "Есть"), ("No", "Нет")) is not "No";
                        break;
                }

                continue;
            }

            if (result.Status != PromptStatus.OK)
            {
                break;
            }

            var p = result.Value.TransformBy(ed.CurrentUserCoordinateSystem).ToVec2();
            var r = road.Alignment.Project(p);
            if (r.Position != StationPosition.Within || Tolerance.IsZero(r.Offset))
            {
                ed.WriteMessage("\nУкажите точку сбоку от оси, в пределах её длины.");
                continue;
            }

            // Направление: вторая точка или Enter — под текущим углом.
            var dirOptions = new PromptPointOptions(Invariant("\nНаправление проезда (точка) <{0:0.#}°>: ", angle))
            {
                AllowNone = true,
                UseBasePoint = true,
                BasePoint = result.Value,
            };
            var dirResult = ed.GetPoint(dirOptions);
            if (dirResult.Status is PromptStatus.Cancel)
            {
                break;
            }

            var thisAngle = angle;
            if (dirResult.Status == PromptStatus.OK)
            {
                var v = dirResult.Value.TransformBy(ed.CurrentUserCoordinateSystem).ToVec2() - p;
                var t = road.Alignment.DirectionAt(r.Station);
                var n = t.PerpLeft * Math.Sign(r.Offset);
                var a = Math.Atan2(v.Dot(n), v.Dot(t)) * 180 / Math.PI;
                if (a < 15 || a > 165)
                {
                    ed.WriteMessage("\nНаправление должно уходить от оси наружу (угол 15…165°). Взят текущий угол.");
                }
                else
                {
                    thisAngle = Math.Round(a, 1);
                }
            }

            var side = r.Offset > 0 ? Core.Model.Side.Left : Core.Model.Side.Right;
            Add(doc, road, new Core.Model.Driveway(r.Station, width.Value, radius.Value, thisAngle, through, Curb: curb) { Side = side }, quiet: true);
            markers.Point(r.AxisPoint, TransientMarkers.Yellow);
            added++;
            ed.WriteMessage(Invariant("\nПримыкание {0} {1}, {2:0.#}°.", StationFormat.Format(r.Station), Prompts.Side(r.Offset), thisAngle));
        }

        ed.WriteMessage($"\nДобавлено примыканий: {added}.");
    }

    [CommandMethod("DWGSTREETS", "SF_EVENTS", CommandFlags.Modal)]
    public void Events()
    {
        if (Start() is not { } started)
        {
            return;
        }

        var (doc, ed, road) = started;

        using var markers = new TransientMarkers(ed, road.Elevation);
        var current = road.Road;
        while (true)
        {
            markers.Clear();
            var items = Items(current);
            if (items.Count == 0)
            {
                ed.WriteMessage("\nУ дороги нет участков и событий.");
                return;
            }

            ed.WriteMessage($"\n«{current.Name}»: участки и события");
            foreach (var item in items)
            {
                ed.WriteMessage($"\n  {item.Key}. {item.Text}");
                if (road.Alignment.Contains(item.Station))
                {
                    var at = road.Alignment.PointAt(item.Station);
                    markers.Point(at, TransientMarkers.Yellow);
                    markers.Text(at + (road.Alignment.DirectionAt(item.Station).PerpLeft * markers.Size), item.Key, TransientMarkers.Yellow);
                }
            }

            var input = ed.GetString(new PromptStringOptions("\nНомер для удаления (например, 2 или У1), * — всё <выход>: ") { AllowSpaces = false });
            if (input.Status != PromptStatus.OK || string.IsNullOrWhiteSpace(input.StringResult))
            {
                return;
            }

            var key = input.StringResult.Trim().ToUpperInvariant();
            if (key == "*")
            {
                if (Keyword(ed, "Удалить все участки и события?", "No", ("Yes", "Да"), ("No", "Нет")) != "Yes")
                {
                    continue;
                }

                current = Apply(doc, road, r => r with { Regions = Array.Empty<Region>(), Events = Array.Empty<RoadEvent>() }) ?? current;
                continue;
            }

            var target = items.FirstOrDefault(i => i.Key.ToUpperInvariant() == key);
            if (target is null)
            {
                ed.WriteMessage("\nНет такого номера.");
                continue;
            }

            current = Apply(doc, road, r => r with
            {
                Regions = r.Regions.Where((_, i) => !(target.IsRegion && i == target.Index)).ToArray(),
                Events = r.Events.Where((_, i) => !(!target.IsRegion && i == target.Index)).ToArray(),
            }) ?? current;
            ed.WriteMessage($"\nУдалено: {target.Text}");
        }
    }

    // ---------------- общее ----------------

    /// <summary>Строка списка: <see cref="Index"/> — позиция в road.Regions (участок) или road.Events.</summary>
    private sealed record Item(string Key, string Text, double Station, bool IsRegion, int Index);

    private static List<Item> Items(Road road)
    {
        var items = new List<Item>();
        for (var i = 0; i < road.Regions.Count; i++)
        {
            var r = road.Regions[i];
            items.Add(new Item(
                "У" + (i + 1),
                Invariant("Участок {0} … {1}: «{2}», отгоны {3:0.##} / {4:0.##} м", StationFormat.Format(r.From), StationFormat.Format(r.To), r.Template.Name, r.TransitionIn, r.TransitionOut),
                r.From,
                true,
                i));
        }

        var events = road.Events.Select((e, index) => (e, index)).OrderBy(p => p.e.StartStation).ToList();
        for (var i = 0; i < events.Count; i++)
        {
            var (e, index) = events[i];
            items.Add(new Item((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), Describe(e), e.StartStation, false, index));
        }

        return items;
    }

    private static string Describe(RoadEvent e)
    {
        var side = e.Side == Core.Model.Side.Left ? "слева" : "справа";
        return e switch
        {
            Widening w => Invariant("{0} {1}, {2} … {3}, элемент №{4}, {5:0.##} м", w.Title, side, StationFormat.Format(w.From), StationFormat.Format(w.To), w.ElementIndex + 1, w.Width),
            BusPocket p => Invariant("Карман {0}, {1} … {2}, ширина {3:0.##} м", side, StationFormat.Format(p.StartStation), StationFormat.Format(p.EndStation), p.Width),
            BusStopOnLane s => Invariant("Остановка на полосе {0}, {1} … {2}", side, StationFormat.Format(s.StartStation), StationFormat.Format(s.EndStation)),
            Core.Model.SideRoad r => Invariant("Боковой проезд {0}, {1} … {2}, полос {3}", side, StationFormat.Format(r.From), StationFormat.Format(r.To), r.Lanes.Count),
            Core.Model.Driveway d => Invariant("Примыкание {0}, {1}, ширина {2:0.##} м, R {3:0.##} м, {4:0.#}°{5}{6}", side, StationFormat.Format(d.Station), d.Width, d.Radius, d.Angle, d.ThroughSidewalk ? ", тротуар сквозной" : string.Empty, d.Curb ? ", борт в створе" : ", створ открыт"),
            _ => e.Title,
        };
    }

    private static (Document Doc, Editor Ed, PickedRoad Road)? Start()
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return null;
        }

        var road = RoadPicker.Pick(doc);
        return road is null ? null : (doc, doc.Editor, road);
    }

    private static (double From, double To) Order(double a, double b) => a <= b ? (a, b) : (b, a);

    private static void Add(Document doc, PickedRoad road, RoadEvent e, bool quiet = false)
    {
        if (Apply(doc, road, r => r with { Events = r.Events.Append(e).ToArray() }) is not null && !quiet)
        {
            doc.Editor.WriteMessage($"\nДобавлено: {Describe(e)}.");
        }
    }

    /// <summary>Изменить модель дороги и перестроить; модель читается заново из чертежа.</summary>
    private static Road? Apply(Document doc, PickedRoad road, Func<Road, Road> change) =>
        RoadService.Assign(doc, road.AxisId, existing => change(existing ?? road.Road))?.Road;
}
