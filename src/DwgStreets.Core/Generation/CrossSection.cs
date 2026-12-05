using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

/// <summary>
/// Слот поперечника — полоса с шириной, меняющейся по длине оси (кусочно-линейно).
/// Полосы одной проезжей части — отдельные слоты с общей группой <see cref="Group"/>.
/// Слот с нулевой шириной на участке там отсутствует.
/// </summary>
public sealed class Slot
{
    internal Slot(Side side, ElementType type, int group, PiecewiseLinear width, SlotAttr attr)
    {
        Side = side;
        Type = type;
        Group = group;
        Width = width;
        Default = attr;
    }

    public Side Side { get; }

    /// <summary>Порядок от оси наружу на своей стороне (0 — у оси).</summary>
    public int Order { get; internal set; }

    public ElementType Type { get; }

    /// <summary>Группа: элемент поперечника (полосы одной проезжей части — одна группа).</summary>
    public int Group { get; }

    /// <summary>Проезжая часть бокового проезда.</summary>
    public bool IsSideRoad { get; internal set; }

    /// <summary>Ширина, м, как функция расстояния от начала оси.</summary>
    public PiecewiseLinear Width { get; internal set; }

    /// <summary>Знаковое смещение внутренней (ближней к оси) границы.</summary>
    public PiecewiseLinear InnerOffset { get; internal set; } = PiecewiseLinear.Zero;

    /// <summary>Знаковое смещение внешней границы.</summary>
    public PiecewiseLinear OuterOffset { get; internal set; } = PiecewiseLinear.Zero;

    /// <summary>Свойства слота по шаблонам: индекс шаблона → (элемент, полоса, индекс элемента на стороне).</summary>
    internal Dictionary<int, SlotAttr> ByTemplate { get; } = new();

    internal SlotAttr Default { get; }

    public override string ToString() => $"{Side} #{Order} {Type} g{Group}";
}

/// <summary>Свойства слота: элемент шаблона и (для проезжей части) полоса.</summary>
public sealed record SlotAttr(TemplateElement Element, Lane? Lane, int ElementIndex);

/// <summary>Посадочная площадка: полоса шириной <see cref="Width"/> снаружи от слота <see cref="Anchor"/> на [From, To].</summary>
public sealed record PlatformOverlay(Side Side, double From, double To, Slot Anchor, double Width);

/// <summary>Примыкание в координатах оси (расстояние от начала).</summary>
public sealed record DrivewayAt(Driveway Event, double Distance);

/// <summary>
/// Переход велодорожки через тротуар у остановки на [<see cref="A"/>, <see cref="B"/>]: велодорожка до остановки — слот
/// <see cref="Before"/> (ближе к проезжей части, чем тротуар), за тротуаром у площадки — слот <see cref="Behind"/>.
/// <see cref="Outward"/> — переход наружу (к остановке), иначе обратно. <see cref="Moving"/> — слоты, которые меняются
/// местами с тротуаром <see cref="Sidewalk"/> (велодорожка, газоны между ней и тротуаром и их копии за тротуаром).
/// </summary>
public sealed record BikeCrossing(Slot Before, Slot Behind, double A, double B, bool Outward, Slot Sidewalk, IReadOnlyList<Slot> Moving);

/// <summary>
/// Тупик велодорожки <see cref="Bike"/> у тротуара <see cref="Sidewalk"/> на расстоянии <see cref="X"/>:
/// <see cref="Ahead"/> — велодорожка идёт до X (кончается по ходу), иначе начинается в X.
/// </summary>
public sealed record BikeEnd(Slot Bike, Slot Sidewalk, double X, bool Ahead);

/// <summary>Скругление излома внешней кромки слота <see cref="Slot"/> на расстоянии <see cref="X"/> радиусом <see cref="Radius"/>.</summary>
public sealed record CornerRounding(Slot Slot, double X, double Radius, bool Inner = false);

/// <summary>Косые заезды бокового проезда: длины в начале и в конце и сдвиг кромки на них, м (0 — заезда нет).</summary>
public sealed record SideRoadEntries(double StartLength, double StartRise, double EndLength, double EndRise);

/// <summary>
/// Торец островка (разделительной) <see cref="Island"/> на расстоянии <see cref="X"/>: островок идёт от торца
/// в сторону <see cref="Direction"/> (+1 — к большим расстояниям). Углы торца скругляются радиусом <see cref="Radius"/>.
/// </summary>
public sealed record IslandNose(Slot Island, double X, int Direction, double Radius);

/// <summary>
/// Поперечник по всей длине оси: основной шаблон, участки с отгонами, события.
/// Все расстояния — от начала оси (пикет − <see cref="Road.StationStart"/>).
/// </summary>
public sealed class CrossSection
{
    private readonly List<RoadTemplate> _templates = new();
    private readonly List<(double From, double To)> _regionSpans = new();
    private readonly List<string> _warnings = new();
    private readonly List<PlatformOverlay> _platforms = new();
    private readonly List<DrivewayAt> _driveways = new();
    private readonly Dictionary<Side, List<Slot>> _slots = new() { [Side.Left] = new(), [Side.Right] = new() };
    private readonly Dictionary<RoadEvent, Slot> _eventSlots = new(ReferenceComparer<RoadEvent>.Instance);
    private readonly List<CornerRounding> _roundings = new();
    private readonly List<IslandNose> _noses = new();
    private readonly List<RoundedRamp> _roundedTransitions = new();
    private readonly List<BikeCrossing> _bikeCrossings = new();
    private readonly List<BikeEnd> _bikeEnds = new();
    private readonly Dictionary<SideRoad, SideRoadEntries> _entries = new(ReferenceComparer<SideRoad>.Instance);
    private List<(double X, int Template)>? _keys;
    private int _nextGroup;

    private CrossSection(double length)
    {
        Length = length;
    }

    public double Length { get; }

    public IReadOnlyList<Slot> Left => _slots[Side.Left];

    public IReadOnlyList<Slot> Right => _slots[Side.Right];

    public IReadOnlyList<Slot> On(Side side) => _slots[side];

    public IReadOnlyList<string> Warnings => _warnings;

    public IReadOnlyList<PlatformOverlay> Platforms => _platforms;

    public IReadOnlyList<DrivewayAt> Driveways => _driveways;

    /// <summary>Скругления изломов кромок (заезды боковых проездов).</summary>
    public IReadOnlyList<CornerRounding> Roundings => _roundings;

    /// <summary>Торцы островков (боковые проезды).</summary>
    public IReadOnlyList<IslandNose> Noses => _noses;

    /// <summary>
    /// Отгоны переходов между участками, которые скругляются: радиус — наибольший из «мин. R оси» двух шаблонов
    /// (если ни у одного не задан — отгон прямой).
    /// </summary>
    public IReadOnlyList<RoundedRamp> RoundedTransitions => _roundedTransitions;

    /// <summary>Переходы велодорожек за тротуар у остановок.</summary>
    public IReadOnlyList<BikeCrossing> BikeCrossings => _bikeCrossings;

    /// <summary>Косые заезды бокового проезда с полосами маневрирования (<c>null</c> — нет).</summary>
    public SideRoadEntries? EntriesOf(SideRoad r) => _entries.TryGetValue(r, out var e) ? e : null;

    /// <summary>Тупики велодорожек у тротуара.</summary>
    public IReadOnlyList<BikeEnd> BikeEnds => _bikeEnds;

    /// <summary>
    /// Слот, границу которого двигает событие (тот же экземпляр, что в <see cref="Road.Events"/>): уширяемый элемент
    /// или новая полоса, полоса кармана, проезжая часть под площадкой остановки, крайняя полоса бокового проезда.
    /// <c>null</c> — событие пропущено или слота нет (примыкание).
    /// </summary>
    public Slot? SlotOf(RoadEvent e) => _eventSlots.TryGetValue(e, out var slot) ? slot : null;

    public static CrossSection Build(Road road, double length)
    {
        var cs = new CrossSection(length);
        cs.BuildTemplates(road);
        foreach (var side in new[] { Side.Left, Side.Right })
        {
            cs.BuildSlots(side);
            cs.EndBikePaths(side);
        }

        cs.BuildRoundedTransitions();

        cs.ApplyEvents(road);
        foreach (var side in new[] { Side.Left, Side.Right })
        {
            cs.Finish(side);
        }

        return cs;
    }

    /// <summary>Индекс шаблона, действующего на расстоянии <paramref name="d"/>: 0 — основной, i + 1 — участок i.</summary>
    public int TemplateIndexAt(double d)
    {
        for (var i = 0; i < _regionSpans.Count; i++)
        {
            if (d >= _regionSpans[i].From - Tolerance.Eps && d < _regionSpans[i].To - Tolerance.Eps)
            {
                return i + 1;
            }
        }

        return 0;
    }

    public RoadTemplate TemplateAt(double d) => _templates[TemplateIndexAt(d)];

    /// <summary>Свойства слота на расстоянии <paramref name="d"/>.</summary>
    public SlotAttr AttrAt(Slot slot, double d) =>
        slot.ByTemplate.TryGetValue(TemplateIndexAt(d), out var attr) ? attr : slot.Default;

    /// <summary>Индекс элемента слота на стороне в шаблоне, действующем на <paramref name="d"/>; <c>null</c> — слот добавлен событием или там отсутствует.</summary>
    public int? ElementIndexAt(Slot slot, double d) =>
        slot.ByTemplate.TryGetValue(TemplateIndexAt(d), out var attr) ? attr.ElementIndex : null;

    /// <summary>
    /// Что находится в точке поперечника: сторона, слот, индекс элемента на стороне в действующем шаблоне.
    /// <c>null</c> — за пределами улицы.
    /// </summary>
    public (Slot Slot, SlotAttr Attr)? ElementAt(double d, double offset)
    {
        var side = offset >= 0 ? Side.Left : Side.Right;
        var distance = Math.Abs(offset);
        foreach (var slot in On(side))
        {
            var inner = Math.Abs(slot.InnerOffset.At(d));
            var outer = Math.Abs(slot.OuterOffset.At(d));
            if (outer - inner > Tolerance.Eps && distance >= inner - Tolerance.Eps && distance <= outer + Tolerance.Eps)
            {
                return (slot, AttrAt(slot, d));
            }
        }

        return null;
    }

    /// <summary>Крайняя (самая дальняя от оси) проезжая часть, присутствующая на <paramref name="d"/>: её слоты.</summary>
    public IReadOnlyList<Slot> OutermostCarriagewayAt(Side side, double d)
    {
        var last = On(side).LastOrDefault(s => s.Type == ElementType.Carriageway && s.Width.At(d) > Tolerance.Eps);
        return last is null ? Array.Empty<Slot>() : On(side).Where(s => s.Group == last.Group).ToList();
    }

    // ---------------- шаблоны и участки ----------------

    private void BuildTemplates(Road road)
    {
        _templates.Add(road.Template);
        AddValidation(road.Template, null);
        var previousTo = double.NegativeInfinity;
        foreach (var region in road.Regions.OrderBy(r => r.From))
        {
            var from = region.From - road.StationStart;
            var to = region.To - road.StationStart;
            if (to - from <= Tolerance.Eps)
            {
                _warnings.Add(Invariant($"Участок {StationFormat.Format(region.From)} … {StationFormat.Format(region.To)}: пустой, пропущен."));
                continue;
            }

            if (from < previousTo - Tolerance.Eps)
            {
                _warnings.Add(Invariant($"Участок с {StationFormat.Format(region.From)} перекрывает предыдущий, пропущен."));
                continue;
            }

            _templates.Add(region.Template);
            _regionSpans.Add((from, to));
            _regionTransitions.Add((Math.Max(0, region.TransitionIn), Math.Max(0, region.TransitionOut)));
            AddValidation(region.Template, region);
            previousTo = to;
        }
    }

    private readonly List<(double In, double Out)> _regionTransitions = new();

    private void AddValidation(RoadTemplate template, Region? region)
    {
        foreach (var error in template.Validate())
        {
            _warnings.Add(region is null ? error : Invariant($"Участок {StationFormat.Format(region.From)}: {error}"));
        }
    }

    /// <summary>
    /// Опорные точки поперечника: (расстояние, индекс шаблона), между ними — линейный переход.
    /// Две точки с одним расстоянием — скачок.
    /// </summary>
    private List<(double X, int Template)> Keyframes()
    {
        var keys = new List<(double X, int Template)> { (0, 0) };
        for (var i = 0; i < _regionSpans.Count; i++)
        {
            var (from, to) = _regionSpans[i];
            var (tIn, tOut) = _regionTransitions[i];
            var adjacentBefore = i > 0 && Tolerance.AreEqual(_regionSpans[i - 1].To, from);
            var adjacentAfter = i + 1 < _regionSpans.Count && Tolerance.AreEqual(_regionSpans[i + 1].From, to);
            if (adjacentAfter)
            {
                tOut = 0;
            }

            if (tIn + tOut > to - from)
            {
                var k = (to - from) / (tIn + tOut);
                tIn *= k;
                tOut *= k;
                _warnings.Add(Invariant($"Участок {i + 1}: отгоны длиннее участка, укорочены."));
            }

            var previous = adjacentBefore ? i : 0;
            keys.Add((from, previous));
            keys.Add((from + tIn, i + 1));
            if (!adjacentAfter)
            {
                keys.Add((to - tOut, i + 1));
                keys.Add((to, 0));
            }
        }

        return keys;
    }

    private void BuildRoundedTransitions()
    {
        var keys = _keys ??= Keyframes();
        for (var i = 1; i < keys.Count; i++)
        {
            var (x0, t0) = keys[i - 1];
            var (x1, t1) = keys[i];
            if (x1 - x0 <= Tolerance.Eps || t0 == t1)
            {
                continue;
            }

            var radius = new[] { _templates[t0].MinAxisRadius, _templates[t1].MinAxisRadius }.Max(r => r ?? 0);
            if (radius > Tolerance.Eps)
            {
                _roundedTransitions.Add(new RoundedRamp(x0, x1, radius));
            }
        }
    }

    // ---------------- слоты из шаблонов ----------------

    private void BuildSlots(Side side)
    {
        // Слияние последовательностей элементов всех шаблонов (наибольшая общая подпоследовательность по типам).
        var master = new List<(ElementType Type, Dictionary<int, int> Map)>();
        for (var k = 0; k < _templates.Count; k++)
        {
            master = Merge(master, _templates[k].On(side), k);
        }

        var keys = _keys ??= Keyframes();
        foreach (var (type, map) in master)
        {
            var group = _nextGroup++;
            if (type == ElementType.Carriageway)
            {
                var laneCount = map.Max(p => _templates[p.Key].On(side)[p.Value].Lanes.Count);
                for (var lane = 0; lane < laneCount; lane++)
                {
                    var l = lane;
                    double WidthIn(int k) => map.TryGetValue(k, out var i) && l < _templates[k].On(side)[i].Lanes.Count
                        ? _templates[k].On(side)[i].Lanes[l].Width
                        : 0;
                    var slot = NewSlot(side, type, group, keys, WidthIn, map, k => _templates[k].On(side)[map[k]].Lanes is var ls && l < ls.Count ? ls[l] : null);
                    _slots[side].Add(slot);
                }
            }
            else
            {
                double WidthIn(int k) => map.TryGetValue(k, out var i) ? _templates[k].On(side)[i].Width : 0;
                _slots[side].Add(NewSlot(side, type, group, keys, WidthIn, map, _ => null));
            }
        }
    }

    private Slot NewSlot(
        Side side,
        ElementType type,
        int group,
        List<(double X, int Template)> keys,
        Func<int, double> widthIn,
        Dictionary<int, int> map,
        Func<int, Lane?> laneIn)
    {
        var width = new PiecewiseLinear(keys.Select(k => (k.X, Math.Max(0, widthIn(k.Template)))));
        SlotAttr? first = null;
        var attrs = new Dictionary<int, SlotAttr>();
        foreach (var pair in map.OrderBy(p => p.Key))
        {
            var (k, index) = (pair.Key, pair.Value);
            var attr = new SlotAttr(_templates[k].On(side)[index], laneIn(k), index);
            attrs[k] = attr;
            first ??= attr;
        }

        var slot = new Slot(side, type, group, width, first!);
        foreach (var p in attrs)
        {
            slot.ByTemplate[p.Key] = p.Value;
        }

        return slot;
    }

    private static List<(ElementType Type, Dictionary<int, int> Map)> Merge(
        List<(ElementType Type, Dictionary<int, int> Map)> master,
        IReadOnlyList<TemplateElement> elements,
        int template)
    {
        var n = master.Count;
        var m = elements.Count;
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = m - 1; j >= 0; j--)
            {
                lcs[i, j] = master[i].Type == elements[j].Type ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        var result = new List<(ElementType Type, Dictionary<int, int> Map)>();
        int a = 0, b = 0;
        while (a < n || b < m)
        {
            if (a < n && b < m && master[a].Type == elements[b].Type && lcs[a, b] == lcs[a + 1, b + 1] + 1)
            {
                master[a].Map[template] = b;
                result.Add(master[a]);
                a++;
                b++;
            }
            else if (b < m && (a >= n || lcs[a, b + 1] >= lcs[a + 1, b]))
            {
                result.Add((elements[b].Type, new Dictionary<int, int> { [template] = b }));
                b++;
            }
            else
            {
                result.Add(master[a]);
                a++;
            }
        }

        return result;
    }

    /// <summary>
    /// Велодорожка, которая появляется или исчезает на отгоне участка, не сужается в ноль: она идёт полной шириной,
    /// пока рядом остаётся тротуар не уже, чем там, где велодорожки нет, и кончается тупиком (поперечной линией);
    /// дальше её место занимает тротуар (уширение тротуара).
    /// </summary>
    private void EndBikePaths(Side side)
    {
        var list = _slots[side];
        for (var i = 0; i < list.Count; i++)
        {
            var bike = list[i];
            if (bike.Type != ElementType.Bike)
            {
                continue;
            }

            var sidewalk = i + 1 < list.Count && list[i + 1].Type == ElementType.Sidewalk ? list[i + 1]
                : i > 0 && list[i - 1].Type == ElementType.Sidewalk ? list[i - 1]
                : null;
            if (sidewalk is null)
            {
                continue;
            }

            var points = bike.Width.Points;
            var delta = PiecewiseLinear.Zero;
            for (var k = 1; k < points.Count; k++)
            {
                var (x0, b0) = points[k - 1];
                var (x1, b1) = points[k];
                var fromZero = Tolerance.IsZero(b0) && b1 > Tolerance.Eps;
                var toZero = b0 > Tolerance.Eps && Tolerance.IsZero(b1);
                if (x1 - x0 <= Tolerance.Eps || !(fromZero || toZero))
                {
                    continue;
                }

                // e — конец без велодорожки, f — с велодорожкой полной ширины w.
                var (xe, xf, w) = fromZero ? (x0, x1, b1) : (x1, x0, b0);
                var se = fromZero ? sidewalk.Width.Right(xe) : sidewalk.Width.Left(xe);
                var sf = fromZero ? sidewalk.Width.Left(xf) : sidewalk.Width.Right(xf);

                // Зона «велодорожка + тротуар» меняется линейно от se до w + sf; велодорожка полной ширины помещается,
                // когда зона ≥ w + se. Если тротуар с велодорожкой уже — тупик на конце отгона.
                var t = sf >= se - Tolerance.Eps ? w / (w + sf - se) : 1;
                var xs = xe + ((xf - xe) * Math.Min(1, Math.Max(0, t)));
                var bs = bike.Width.At(xs);
                var shape = fromZero
                    ? new[] { (x0, 0.0), (xs, -bs), (xs, w - bs), (x1, 0.0) }
                    : new[] { (x0, 0.0), (xs, w - bs), (xs, -bs), (x1, 0.0) };
                delta += new PiecewiseLinear(shape);
                _bikeEnds.Add(new BikeEnd(bike, sidewalk, xs, Ahead: !fromZero));
            }

            if (!delta.IsZero)
            {
                bike.Width = (bike.Width + delta).ClampNonNegative();
                sidewalk.Width = (sidewalk.Width - delta).ClampNonNegative();
            }
        }
    }

    // ---------------- события ----------------

    private void ApplyEvents(Road road)
    {
        double D(double station) => station - road.StationStart;

        // Сначала то, что меняет состав поперечника, затем уширения, карманы, площадки.
        var ordered = road.Events
            .OrderBy(e => e switch { SideRoad => 0, Widening => 1, BusPocket => 2, BusStopOnLane => 3, _ => 4 })
            .ThenBy(e => e.StartStation);
        foreach (var e in ordered)
        {
            var label = Invariant($"{e.Title} {StationFormat.Format(e.StartStation)} ({(e.Side == Side.Left ? "слева" : "справа")})");
            if (D(e.EndStation) < -Tolerance.Eps || D(e.StartStation) > Length + Tolerance.Eps)
            {
                _warnings.Add($"{label}: вне оси, пропущено.");
                continue;
            }

            switch (e)
            {
                case SideRoad r:
                    AddSideRoad(r, D(r.From), D(r.To), label);
                    break;
                case Widening w:
                    AddWidening(w, D(w.From), D(w.To), label);
                    break;
                case BusPocket p:
                    AddPocket(p, D(p.StartStation), label);
                    break;
                case BusStopOnLane s:
                    AddStopOnLane(s, D(s.StartStation), label);
                    break;
                case Driveway dw:
                    _driveways.Add(new DrivewayAt(dw, D(dw.Station)));
                    break;
            }
        }
    }

    /// <summary>Слоты основной (не боковой) проезжей части, крайней от оси, на <paramref name="d"/>.</summary>
    private List<Slot>? MainCarriageway(Side side, double d)
    {
        var groups = _slots[side].Where(s => s.Type == ElementType.Carriageway && !s.IsSideRoad).GroupBy(s => s.Group).ToList();
        var present = groups.LastOrDefault(g => g.Any(s => s.Width.At(d) > Tolerance.Eps)) ?? groups.LastOrDefault();
        return present?.ToList();
    }

    private static PiecewiseLinear Trapezoid(double from, double to, double tIn, double tOut, double height)
    {
        tIn = Math.Max(0, tIn);
        tOut = Math.Max(0, tOut);
        if (tIn + tOut > to - from)
        {
            var k = (to - from) / (tIn + tOut);
            tIn *= k;
            tOut *= k;
        }

        return PiecewiseLinear.Trapezoid(from, from + tIn, to - tOut, to, height);
    }

    private Slot NewEventSlot(Side side, ElementType type, int group, PiecewiseLinear width, TemplateElement element, Lane? lane) =>
        new(side, type, group, width, new SlotAttr(element, lane, -1));

    private void AddSideRoad(SideRoad r, double from, double to, string label)
    {
        var main = MainCarriageway(r.Side, (from + to) / 2);
        if (main is null || r.Lanes.Count == 0 || to - from <= Tolerance.Eps)
        {
            _warnings.Add($"{label}: нет проезжей части или полос, пропущено.");
            return;
        }

        if (r.StartEnd != SideRoadEnd.Taper || r.EndEnd != SideRoadEnd.Taper)
        {
            AddSideRoadWithEnds(r, main, from, to);
            return;
        }

        var list = _slots[r.Side];
        var at = list.IndexOf(main[main.Count - 1]) + 1;
        var separator = NewEventSlot(r.Side, ElementType.Median, _nextGroup++,
            Trapezoid(from, to, r.TransitionIn, r.TransitionOut, r.SeparatorWidth), TemplateElement.Of(ElementType.Median, r.SeparatorWidth), null);
        var inserted = new List<Slot>();
        if (r.SeparatorWidth > Tolerance.Eps)
        {
            inserted.Add(separator);
        }

        var group = _nextGroup++;
        var element = TemplateElement.Carriageway(r.Lanes.ToArray());
        foreach (var lane in r.Lanes)
        {
            var slot = NewEventSlot(r.Side, ElementType.Carriageway, group, Trapezoid(from, to, r.TransitionIn, r.TransitionOut, lane.Width), element, lane);
            slot.IsSideRoad = true;
            inserted.Add(slot);
        }

        list.InsertRange(at, inserted);
        _eventSlots[r] = inserted[inserted.Count - 1];
    }

    /// <summary>
    /// Боковой проезд с концами «полосой маневрирования» / «сразу»: за основной проезжей частью — полоса маневрирования
    /// (в той же проезжей части), островок, проезд, отступ от велодорожки. Полоса маневрирования: сужение, полоса,
    /// косой заезд до полной ширины островка и проезда; в торце островка полоса кончается, дальше — островок и проезд.
    /// Внешняя кромка непрерывна, всё вместе занимает газон, остальное сдвигает велодорожку и тротуар наружу.
    /// </summary>
    private void AddSideRoadWithEnds(SideRoad r, List<Slot> main, double f, double t)
    {
        var side = r.Side;
        var list = _slots[side];
        var at = list.IndexOf(main[main.Count - 1]) + 1;
        var island = Math.Max(0, r.SeparatorWidth);
        var road = r.Lanes.Sum(l => l.Width);
        var full = island + road;
        var (tIn, tOut) = (Math.Max(0, r.TransitionIn), Math.Max(0, r.TransitionOut));
        if (tIn + tOut > t - f)
        {
            var k = (t - f) / (tIn + tOut);
            (tIn, tOut) = (tIn * k, tOut * k);
        }

        var (lane, taper) = (Math.Max(0, r.LaneLength), Math.Max(0, r.LaneTaper));
        var outerMain = main[main.Count - 1];
        double LaneWidth(double x) => outerMain.Width.At(x) > Tolerance.Eps ? outerMain.Width.At(x) : outerMain.Default.Lane?.Width ?? 0;
        if ((r.StartEnd == SideRoadEnd.Lane || r.EndEnd == SideRoadEnd.Lane) && !(r.EntryAngle > 90 && r.EntryAngle < 180))
        {
            _warnings.Add(Invariant($"{r.Title} {StationFormat.Format(r.From)}: угол заезда {r.EntryAngle:0.#}° — нужен больше 90° и меньше 180°; заезд под прямым углом."));
        }

        var entryIn = r.StartEnd == SideRoadEnd.Lane ? r.EntryLengthFor(LaneWidth(f)) : 0;
        var entryOut = r.EndEnd == SideRoadEnd.Lane ? r.EntryLengthFor(LaneWidth(t)) : 0;
        _entries[r] = new SideRoadEntries(entryIn, Math.Max(0, full - LaneWidth(f)), entryOut, Math.Max(0, full - LaneWidth(t)));

        // Ширина элемента полной ширины h: как начинается и кончается.
        PiecewiseLinear Body(double h)
        {
            var pts = new List<(double, double)>();
            pts.AddRange(r.StartEnd == SideRoadEnd.Taper ? new[] { (f, 0.0), (f + tIn, h) } : new[] { (f, 0.0), (f, h) });
            pts.AddRange(r.EndEnd == SideRoadEnd.Taper ? new[] { (t - tOut, h), (t, 0.0) } : new[] { (t, h), (t, 0.0) });
            return new PiecewiseLinear(pts);
        }

        // Отступ от велодорожки: на заезде нарастает вместе с косой кромкой, чтобы внешние элементы не прыгали.
        PiecewiseLinear GapShape(double g)
        {
            var pts = new List<(double, double)>();
            pts.AddRange(r.StartEnd switch
            {
                SideRoadEnd.Lane => new[] { (f - entryIn, 0.0), (f, g) },
                SideRoadEnd.Plain => new[] { (f, 0.0), (f, g) },
                _ => new[] { (f, 0.0), (f + tIn, g) },
            });
            pts.AddRange(r.EndEnd switch
            {
                SideRoadEnd.Lane => new[] { (t, g), (t + entryOut, 0.0) },
                SideRoadEnd.Plain => new[] { (t, g), (t, 0.0) },
                _ => new[] { (t - tOut, g), (t, 0.0) },
            });
            return new PiecewiseLinear(pts);
        }

        var inserted = new List<Slot>();
        Slot? aux = null;
        if (r.StartEnd == SideRoadEnd.Lane || r.EndEnd == SideRoadEnd.Lane)
        {
            var pts = new List<(double, double)>();
            if (r.StartEnd == SideRoadEnd.Lane)
            {
                var w = LaneWidth(f);
                pts.AddRange(new[] { (f - entryIn - lane - taper, 0.0), (f - entryIn - lane, w), (f - entryIn, w), (f, full), (f, 0.0) });
            }

            if (r.EndEnd == SideRoadEnd.Lane)
            {
                var w = LaneWidth(t);
                pts.AddRange(new[] { (t, 0.0), (t, full), (t + entryOut, w), (t + entryOut + lane, w), (t + entryOut + lane + taper, 0.0) });
            }

            aux = NewEventSlot(side, ElementType.Carriageway, outerMain.Group, new PiecewiseLinear(pts), outerMain.Default.Element, new Lane(LaneWidth(f)));
            inserted.Add(aux);
        }

        Slot? islandSlot = null;
        if (island > Tolerance.Eps)
        {
            islandSlot = NewEventSlot(side, ElementType.Median, _nextGroup++, Body(island), TemplateElement.Of(ElementType.Median, island), null);
            inserted.Add(islandSlot);
        }

        var group = _nextGroup++;
        var element = TemplateElement.Carriageway(r.Lanes.ToArray());
        foreach (var l in r.Lanes)
        {
            var slot = NewEventSlot(side, ElementType.Carriageway, group, Body(l.Width), element, l);
            slot.IsSideRoad = true;
            inserted.Add(slot);
        }

        var lastLane = inserted[inserted.Count - 1];

        // За проездом велодорожка (сразу или через газон) — отступ; к тротуару — вплотную.
        var beyond = list.Skip(at).Where(s => s.Type != ElementType.Gap).Take(2).ToList();
        var bikeNext = beyond.Count > 0 && (beyond[0].Type == ElementType.Bike || (beyond[0].Type == ElementType.Green && beyond.Count > 1 && beyond[1].Type == ElementType.Bike));
        if (bikeNext && r.BikeGap > Tolerance.Eps)
        {
            inserted.Add(NewEventSlot(side, ElementType.Gap, _nextGroup++, GapShape(r.BikeGap), TemplateElement.Of(ElementType.Gap, r.BikeGap), null));
        }

        list.InsertRange(at, inserted);
        var total = PiecewiseLinear.Sum(inserted.Select(s => s.Width));
        var next = at + inserted.Count;
        Absorb(total, next < list.Count ? list[next] : null, string.Empty, warn: false);
        _eventSlots[r] = lastLane;

        if (aux is not null && r.EntryRadius > Tolerance.Eps)
        {
            if (r.StartEnd == SideRoadEnd.Lane && entryIn > Tolerance.Eps)
            {
                _roundings.Add(new CornerRounding(aux, f - entryIn, r.EntryRadius));
            }

            if (r.EndEnd == SideRoadEnd.Lane && entryOut > Tolerance.Eps)
            {
                _roundings.Add(new CornerRounding(aux, t + entryOut, r.EntryRadius));
            }
        }

        if (islandSlot is not null)
        {
            if (r.StartEnd != SideRoadEnd.Taper)
            {
                _noses.Add(new IslandNose(islandSlot, f, +1, r.StartEnd == SideRoadEnd.Lane ? Math.Max(0, r.IslandRadius) : 0));
            }

            if (r.EndEnd != SideRoadEnd.Taper)
            {
                _noses.Add(new IslandNose(islandSlot, t, -1, r.EndEnd == SideRoadEnd.Lane ? Math.Max(0, r.IslandRadius) : 0));
            }
        }
    }

    private void AddWidening(Widening w, double from, double to, string label)
    {
        if (to - from <= Tolerance.Eps || !(w.Width > 0))
        {
            _warnings.Add($"{label}: пустой участок или нулевая ширина, пропущено.");
            return;
        }

        var k = TemplateIndexAt(from);
        var list = _slots[w.Side];
        var targets = list.Where(s => s.ByTemplate.TryGetValue(k, out var a) && a.ElementIndex == w.ElementIndex).ToList();
        if (targets.Count == 0)
        {
            _warnings.Add($"{label}: элемент №{w.ElementIndex + 1} не найден в поперечнике, пропущено.");
            return;
        }

        var shape = Trapezoid(from, to, w.TransitionIn, w.TransitionOut, w.Width);
        if (targets[0].Type != ElementType.Carriageway)
        {
            targets[0].Width += shape;
            _eventSlots[w] = targets[0];
            AddWideningRoundings(w, targets[0], shape, inner: false);
            return;
        }

        var lane = new Lane(w.Width);
        var slot = NewEventSlot(w.Side, ElementType.Carriageway, targets[0].Group, shape, targets[0].Default.Element, lane);
        slot.IsSideRoad = targets[0].IsSideRoad;
        _eventSlots[w] = slot;
        // Полоса у оси занимает разделительную/газон со стороны оси, внешняя — газон снаружи.
        if (w.Mode == WideningMode.LaneInner)
        {
            var at = list.IndexOf(targets[0]);
            list.Insert(at, slot);
            Absorb(shape, at > 0 ? list[at - 1] : null, label);
        }
        else
        {
            var at = list.IndexOf(targets[targets.Count - 1]) + 1;
            list.Insert(at, slot);
            Absorb(shape, at + 1 < list.Count ? list[at + 1] : null, label);
        }

        AddWideningRoundings(w, slot, shape, inner: w.Mode == WideningMode.LaneInner);
    }

    /// <summary>Скругления изломов кромки уширения (начало и конец каждого отгона; у скачка — нет).</summary>
    private void AddWideningRoundings(Widening w, Slot slot, PiecewiseLinear shape, bool inner)
    {
        if (!(w.Radius > Tolerance.Eps))
        {
            return;
        }

        var pts = shape.Points;
        for (var k = 1; k < pts.Count; k++)
        {
            var (x0, y0) = pts[k - 1];
            var (x1, y1) = pts[k];
            if (x1 - x0 > Tolerance.Eps && !Tolerance.AreEqual(y0, y1))
            {
                _roundings.Add(new CornerRounding(slot, x0, w.Radius, inner));
                _roundings.Add(new CornerRounding(slot, x1, w.Radius, inner));
            }
        }
    }

    /// <summary>
    /// Новая полоса шириной <paramref name="shape"/> занимает соседний газон / разделительную / отступ (сколько есть);
    /// остаток сдвигает внешние элементы — об этом предупреждение.
    /// </summary>
    private void Absorb(PiecewiseLinear shape, Slot? neighbor, string label, bool warn = true)
    {
        var absorbed = PiecewiseLinear.Zero;
        if (neighbor is not null && neighbor.Type is ElementType.Green or ElementType.Gap or ElementType.Median)
        {
            absorbed = PiecewiseLinear.Min(shape, neighbor.Width);
            neighbor.Width = (neighbor.Width - absorbed).ClampNonNegative();
        }

        var shortfall = (shape - absorbed).Points.Select(pt => pt.Y).DefaultIfEmpty(0).Max();
        if (warn && shortfall > Tolerance.Eps)
        {
            _warnings.Add(Invariant($"{label}: не хватает газона/разделительной на {shortfall:0.##} м — соседние элементы сдвинуты."));
        }
    }

    private void AddPocket(BusPocket p, double start, string label)
    {
        // По ходу движения: въезд, площадка, выезд. Слева движение против пикетажа — отгоны меняются местами.
        var first = p.Side == Side.Right ? p.Approach : p.Exit;
        var end = start + p.Length;
        var platformFrom = start + first;
        var platformTo = platformFrom + p.Platform;
        var main = MainCarriageway(p.Side, (platformFrom + platformTo) / 2);
        if (main is null || !(p.Width > 0))
        {
            _warnings.Add($"{label}: нет проезжей части или нулевая ширина, пропущено.");
            return;
        }

        var outerLane = main.LastOrDefault(s => s.Default.Lane is not null && s.Width.At(platformFrom) > Tolerance.Eps);
        if (outerLane is not null && AttrAt(outerLane, platformFrom).Lane?.Usage is LaneUsage.BusDedicated or LaneUsage.TramShared)
        {
            _warnings.Add($"{label}: крайняя полоса — выделенная/трамвайная, карман не нужен (остановка на полосе).");
        }

        var list = _slots[p.Side];
        var shape = PiecewiseLinear.Trapezoid(start, platformFrom, platformTo, end, p.Width);
        var slot = NewEventSlot(p.Side, ElementType.Carriageway, main[0].Group, shape, main[0].Default.Element, new Lane(p.Width, LaneUsage.BusShared));
        var at = list.IndexOf(main[main.Count - 1]) + 1;
        list.Insert(at, slot);
        _eventSlots[p] = slot;

        // Карман занимает соседний снаружи газон / отступ.
        Absorb(shape, at + 1 < list.Count ? list[at + 1] : null, label);

        if (p.PlatformWidth > 0 && p.Platform > 0)
        {
            _platforms.Add(new PlatformOverlay(p.Side, platformFrom, platformTo, slot, p.PlatformWidth));

            // Тротуар и велодорожка обходят площадку: за карманом — зона площадки с теми же отгонами.
            AddPlatformZone(p.Side, at + 1, start, platformFrom, platformTo, end, p.PlatformWidth, label);
        }
    }

    /// <summary>Длина отгонов обхода площадки остановки на полосе, м: как отгоны типового кармана (въезд 20, выезд 10).</summary>
    public const double StopBypassApproach = 20;

    public const double StopBypassExit = 10;

    /// <summary>
    /// Зона под посадочной площадкой (отступ без контура) в позиции <paramref name="at"/> с отгонами
    /// [<paramref name="start"/>, <paramref name="from"/>] и [<paramref name="to"/>, <paramref name="end"/>]: занимает газон,
    /// остальное сдвигает тротуар и велодорожку наружу — они обходят площадку (это не ошибка, без предупреждения).
    /// Велодорожка, идущая ближе к проезжей части, чем тротуар, на отгонах переходит за тротуар: к площадке примыкает тротуар.
    /// </summary>
    private void AddPlatformZone(Side side, int at, double start, double from, double to, double end, double width, string label)
    {
        var list = _slots[side];
        var shape = PiecewiseLinear.Trapezoid(start, from, to, end, width);
        var zone = NewEventSlot(side, ElementType.Gap, _nextGroup++, shape, TemplateElement.Of(ElementType.Gap, 0), null);
        list.Insert(at, zone);
        Absorb(shape, at + 1 < list.Count ? list[at + 1] : null, label, warn: false);
        MoveBikeBehindSidewalk(side, at + 1, start, from, to, end);
    }

    private void MoveBikeBehindSidewalk(Side side, int at, double start, double from, double to, double end)
    {
        var list = _slots[side];
        var mid = (from + to) / 2;
        bool Present(Slot s) => s.Width.At(mid) > Tolerance.Eps;
        bool Between(Slot s) => s.Type is ElementType.Green or ElementType.Gap || !Present(s);

        // За зоной: газоны/отступы, велодорожка, газоны/отступы, тротуар.
        var bike = at;
        while (bike < list.Count && Between(list[bike]))
        {
            bike++;
        }

        if (bike >= list.Count || list[bike].Type != ElementType.Bike)
        {
            return;
        }

        var walk = bike + 1;
        while (walk < list.Count && Between(list[walk]))
        {
            walk++;
        }

        if (walk >= list.Count || list[walk].Type != ElementType.Sidewalk || from - start <= Tolerance.Eps || end - to <= Tolerance.Eps)
        {
            return;
        }

        // Велодорожка и газоны между ней и тротуаром уходят за тротуар в обратном порядке: тротуар | газон | велодорожка.
        var sidewalk = list[walk];
        var moving = new List<Slot>();
        var copies = new List<Slot>();
        for (var k = bike; k < walk; k++)
        {
            var slot = list[k];
            var w = slot.Width.At(mid);
            if (w <= Tolerance.Eps)
            {
                continue;
            }

            var crossing = PiecewiseLinear.Trapezoid(start, from, to, end, w);
            slot.Width = (slot.Width - crossing).ClampNonNegative();
            var copy = NewEventSlot(side, slot.Type, _nextGroup++, crossing, slot.Default.Element, null);
            moving.Add(slot);
            copies.Insert(0, copy);
        }

        list.InsertRange(walk + 1, copies);
        moving.AddRange(copies);
        var (before, behind) = (list[bike], copies[copies.Count - 1]);
        _bikeCrossings.Add(new BikeCrossing(before, behind, start, from, Outward: true, sidewalk, moving));
        _bikeCrossings.Add(new BikeCrossing(before, behind, to, end, Outward: false, sidewalk, moving));
    }

    private void AddStopOnLane(BusStopOnLane s, double start, string label)
    {
        var main = MainCarriageway(s.Side, start);
        if (main is null || !(s.Length > 0) || !(s.PlatformWidth > 0))
        {
            _warnings.Add($"{label}: нет проезжей части или нулевые размеры, пропущено.");
            return;
        }

        var anchor = main[main.Count - 1];
        _platforms.Add(new PlatformOverlay(s.Side, start, start + s.Length, anchor, s.PlatformWidth));
        _eventSlots[s] = anchor;

        // Обход площадки по ходу движения: справа въезд со стороны меньшего пикета, слева — большего.
        var (before, after) = s.Side == Side.Right ? (StopBypassApproach, StopBypassExit) : (StopBypassExit, StopBypassApproach);
        AddPlatformZone(s.Side, _slots[s.Side].IndexOf(anchor) + 1, start - before, start, start + s.Length, start + s.Length + after, s.PlatformWidth, label);
    }

    // ---------------- итог ----------------

    private void Finish(Side side)
    {
        var sign = side == Side.Left ? 1.0 : -1.0;
        var cumulative = PiecewiseLinear.Zero;
        var list = _slots[side];
        for (var i = 0; i < list.Count; i++)
        {
            var slot = list[i];
            slot.Order = i;
            slot.InnerOffset = cumulative * sign;
            cumulative += slot.Width;
            slot.OuterOffset = cumulative * sign;
        }
    }

    private static string Invariant(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
