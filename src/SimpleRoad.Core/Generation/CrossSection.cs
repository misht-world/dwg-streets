using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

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
        Attr = attr;
    }

    public Side Side { get; }

    /// <summary>Порядок от оси наружу на своей стороне (0 — у оси).</summary>
    public int Order { get; internal set; }

    public ElementType Type { get; }

    /// <summary>Группа: элемент поперечника (полосы одной проезжей части — одна группа).</summary>
    public int Group { get; }

    /// <summary>Ширина, м, как функция расстояния от начала оси.</summary>
    public PiecewiseLinear Width { get; internal set; }

    /// <summary>Знаковое смещение внутренней (ближней к оси) границы.</summary>
    public PiecewiseLinear InnerOffset { get; internal set; } = PiecewiseLinear.Zero;

    /// <summary>Знаковое смещение внешней границы.</summary>
    public PiecewiseLinear OuterOffset { get; internal set; } = PiecewiseLinear.Zero;

    /// <summary>Элемент шаблона и (для проезжей части) полоса.</summary>
    public SlotAttr Attr { get; }

    public override string ToString() => $"{Side} #{Order} {Type} g{Group}";
}

/// <summary>
/// Свойства слота: элемент (шаблона или улицы) и (для проезжей части) полоса. <see cref="ElementIndex"/> — индекс
/// в основной части стороны шаблона или в <see cref="Street.Elements"/>; −1 — заполнение промежутка.
/// <see cref="ElementId"/> — id элемента улицы.
/// </summary>
public sealed record SlotAttr(TemplateElement Element, Lane? Lane, int ElementIndex, string? ElementId = null);

/// <summary>
/// Поперечник улицы по всей длине основной оси (все расстояния — от её начала): основная часть по шаблону
/// (от оси до основной кромки проезжей части), элементы по профилям своих осей и заполнение промежутков между ними.
/// </summary>
public sealed class CrossSection
{
    private readonly List<Issue> _warnings = new();
    private readonly Dictionary<Side, List<Slot>> _slots = new() { [Side.Left] = new(), [Side.Right] = new() };

    /// <summary>Островные платформы стороны: кромка блока (от неё — параллели) и номер первого слота за блоком.</summary>
    private readonly Dictionary<Side, (PiecewiseLinear Line, int After)> _islands = new();
    private int _nextGroup;

    private CrossSection(double length)
    {
        Length = length;
    }

    public double Length { get; }

    public IReadOnlyList<Slot> Left => _slots[Side.Left];

    public IReadOnlyList<Slot> Right => _slots[Side.Right];

    public IReadOnlyList<Slot> On(Side side) => _slots[side];

    public IReadOnlyList<Issue> Warnings => _warnings;

    public static CrossSection Build(Street street, double length)
    {
        var cs = new CrossSection(length);
        cs._warnings.AddRange(street.Template.Validate().Select(e => (Issue)e));
        foreach (var side in new[] { Side.Left, Side.Right })
        {
            cs.BuildCore(street.Template, side);
            cs.AddIslands(street, side);
            cs.Finish(side);
            cs.AddElements(street, side);
        }

        return cs;
    }

    /// <summary>
    /// Что находится в точке поперечника: слот и его свойства. <c>null</c> — за пределами улицы.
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
                return (slot, slot.Attr);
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

    /// <summary>Основная часть стороны по шаблону: от оси до крайней проезжей части.</summary>
    private void BuildCore(RoadTemplate template, Side side)
    {
        var elements = StreetTemplates.CoreOf(template, side);
        for (var i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            var group = _nextGroup++;
            if (element.Type == ElementType.Carriageway)
            {
                foreach (var lane in element.Lanes)
                {
                    _slots[side].Add(new Slot(side, element.Type, group, PiecewiseLinear.Constant(Math.Max(0, lane.Width)), new SlotAttr(element, lane, i)));
                }
            }
            else
            {
                _slots[side].Add(new Slot(side, element.Type, group, PiecewiseLinear.Constant(Math.Max(0, element.Width)), new SlotAttr(element, null, i)));
            }
        }
    }

    /// <summary>
    /// Островные платформы трамвая стороны: за последним трамвайным полотном основной части — платформа и клинья
    /// отгиба (разделительная) до и после неё; всё дальше от оси сдвигается на их ширину.
    /// </summary>
    private void AddIslands(Street street, Side side)
    {
        var list = _slots[side];
        var at = list.FindLastIndex(x => x.Type == ElementType.TramBed) + 1;

        // Газон у полотна по шаблону: платформы встают в него, отгиб добавляется к нему же (клиньев нет).
        var lawn = at > 0 && at < list.Count && Attached.IslandCore(street.Template, side).Lawn > Tolerance.Eps ? list[at] : null;
        var platforms = PiecewiseLinear.Zero;
        var bends = PiecewiseLinear.Zero;
        for (var i = 0; i < street.Elements.Count; i++)
        {
            var e = street.Elements[i];
            if (e.Side != side || !e.IsIsland)
            {
                continue;
            }

            if (at == 0)
            {
                _warnings.Add(Invariant($"Платформа {e.Id}: на этой стороне нет трамвайного полотна — не построена."));
                continue;
            }

            var platform = Attached.Width(e, Length);
            if (platform.IsZero)
            {
                _warnings.Add(Invariant($"Элемент {e.Id} за пределами основной оси — не построен."));
                continue;
            }

            var bend = Attached.IslandBend(street, e, Length);
            list.Insert(at++, new Slot(side, e.Type, _nextGroup++, platform, new SlotAttr(e.Element, null, i, e.Id)));
            if (lawn is not null)
            {
                platforms += platform;
                bends += bend;
                continue;
            }

            var wedges = (bend - platform).ClampNonNegative();
            list.Insert(at++, new Slot(side, ElementType.Median, _nextGroup++, wedges, new SlotAttr(TemplateElement.Of(ElementType.Median, 0), null, i, e.Id)));
        }

        if (lawn is not null)
        {
            lawn.Width = (lawn.Width + bends - platforms).ClampNonNegative();
            at++;
        }

        if (Attached.IslandBaseLine(street, side, Length) is { } line && at > 0)
        {
            _islands[side] = (line, at);
        }
    }

    /// <summary>Элемент стороны на своём участке: кромки от оси наружу (без знака).</summary>
    /// <summary>Смещение влево от основной оси для расстояния от неё <paramref name="inner"/> на стороне <paramref name="side"/>.</summary>
    private static double Lateral(PiecewiseLinear inner, double s, Side side) => inner.At(s) * (side == Side.Left ? 1 : -1);

    private sealed record Placed(StreetElement Element, int Index, ProfileSpan Span, PiecewiseLinear Inner, PiecewiseLinear Outer)
    {
        public bool Covers(double a, double b) => a >= Span.From - Tolerance.Eps && b <= Span.To + Tolerance.Eps;
    }

    /// <summary>
    /// Элементы стороны по профилям осей и заполнение промежутков между ними. Слоты идут по порядку от оси:
    /// для каждого элемента — сначала промежутки до него от всех ближних соседей (на любом участке длины ширина
    /// не нулевая только у промежутка от фактического соседа), затем сам элемент.
    /// </summary>
    private void AddElements(Street street, Side side)
    {
        var sign = side == Side.Left ? 1.0 : -1.0;
        var core = _slots[side];
        var baseEdge = core.Count == 0 ? PiecewiseLinear.Zero : core[core.Count - 1].OuterOffset * sign;
        var coreType = core.Count == 0 ? (ElementType?)null : core[core.Count - 1].Type;

        // Присоединённые элементы: от кромки проезжей части наружу, друг за другом; полосы той же проезжей части.
        var edge = baseEdge;
        var stack = new List<Slot>();
        var group = coreType == ElementType.Carriageway ? core[core.Count - 1].Group : _nextGroup++;
        for (var i = 0; i < street.Elements.Count; i++)
        {
            var e = street.Elements[i];
            if (e.Side != side || !e.IsAttached || e.IsIsland)
            {
                continue;
            }

            var width = Attached.Width(e, Length);
            if (width.IsZero)
            {
                _warnings.Add(Invariant($"Элемент {e.Id} за пределами основной оси — не построен."));
                continue;
            }

            if (e.Attach == AttachKind.SideRoad)
            {
                // Боковой проезд: островок (от ширины проезда наружу — где он есть) и проезжая часть; на съезде
                // проезжая часть проезда сливается с основной (островка ещё нет). Ширина проезда — поперёк его
                // кромки: на наклонном съезде внутренняя кромка — параллель внешней.
                var road = e.Element.TotalWidth;
                var outerEdge = edge + width;
                var innerEdge = PiecewiseLinear.Max(edge, PiecewiseLinear.Parallel(outerEdge, PiecewiseLinear.Constant(-road)));
                var island = (innerEdge - edge).ClampNonNegative();
                var carriage = (outerEdge - innerEdge).ClampNonNegative();
                foreach (var (type, w, attr) in new[]
                         {
                             (ElementType.Median, island, new SlotAttr(TemplateElement.Of(ElementType.Median, 0), null, i, e.Id)),
                             (ElementType.Carriageway, carriage, new SlotAttr(e.Element, e.Element.Lanes.FirstOrDefault(), i, e.Id)),
                         })
                {
                    var part = new Slot(side, type, _nextGroup++, w, attr) { InnerOffset = edge * sign, OuterOffset = (edge + w) * sign };
                    _slots[side].Add(part);
                    stack.Add(part);
                    edge += w;
                }

                coreType = ElementType.Carriageway;
                continue;
            }

            // Полосы и карманы — полосы той же проезжей части; площадка — отдельный элемент своего типа.
            var lane = e.Element.Lanes.FirstOrDefault();
            var slotGroup = e.Type == ElementType.Carriageway ? group : _nextGroup++;
            var slot = new Slot(side, e.Type, slotGroup, width, new SlotAttr(e.Element, lane, i, e.Id))
            {
                InnerOffset = edge * sign,
                OuterOffset = (edge + width) * sign,
            };
            _slots[side].Add(slot);
            stack.Add(slot);
            edge += width;
            if (e.Type == ElementType.Carriageway)
            {
                coreType = ElementType.Carriageway;
            }
        }

        // Тип того, что лежит у кромки на участке: внешний из присоединённых, если он там есть, иначе основная часть.
        ElementType? EdgeType(double a, double b) =>
            stack.LastOrDefault(x => !x.Width.IsZeroOn(a, b))?.Type ?? coreType;

        var displacement = Attached.Displacement(street, side, Length);
        var nominal = StreetTemplates.NominalOffsets(street);
        var placed = new List<Placed>();
        for (var i = 0; i < street.Elements.Count; i++)
        {
            var e = street.Elements[i];
            if (e.Side != side || e.IsAttached || e.IsCross || StreetTemplates.IsFill(e.Type))
            {
                continue;
            }

            if (e.Profile.On(Length) is not { } span)
            {
                _warnings.Add(Invariant($"Элемент {e.Id} ({e.Type}) за пределами основной оси — не построен."));
                continue;
            }

            // Ось — от сдвинутой основы (ElementAxes.OverBase: на съезде и обходе промежутки те же поперёк), кромки —
            // по нормали к самой оси: на изломе оси ширина та же поперёк элемента.
            var (inner, outer) = e.Extent(0);
            var axis = ElementAxes.OverBase(baseEdge + displacement, span.Offset, nominal.TryGetValue(e.Id, out var n) ? n : e.Profile.Points[0].Offset);
            placed.Add(new Placed(
                e,
                i,
                span,
                PiecewiseLinear.Parallel(axis, PiecewiseLinear.Constant(inner)),
                PiecewiseLinear.Parallel(axis, PiecewiseLinear.Constant(outer))));
        }

        placed = placed.OrderBy(p => p.Inner.At((p.Span.From + p.Span.To) / 2)).ThenBy(p => p.Index).ToList();

        var xs = new[] { 0.0, Length }
            .Concat(placed.SelectMany(p => new[] { p.Span.From, p.Span.To }.Concat(p.Inner.BreaksWithin(0, Length))))
            .Concat(edge.BreaksWithin(0, Length))
            .Where(x => x >= 0 && x <= Length)
            .OrderBy(x => x).ToList();
        var intervals = new List<(double A, double B)>();
        for (var k = 1; k < xs.Count; k++)
        {
            if (xs[k] - xs[k - 1] > Tolerance.Eps)
            {
                intervals.Add((xs[k - 1], xs[k]));
            }
        }

        // Ширины промежутков (сосед ближе к оси → элемент) по участкам.
        var raw = new Dictionary<(int From, int To), List<GapPiece>>();
        var overlaps = new HashSet<(int, int)>();
        var bikeWarned = new HashSet<int>();
        foreach (var (a, b) in intervals)
        {
            var present = Enumerable.Range(0, placed.Count).Where(k => placed[k].Covers(a, b)).ToList();
            var previous = -1;
            foreach (var k in present)
            {
                var outerPrev = previous < 0 ? edge : placed[previous].Outer;
                var typePrev = previous < 0 ? EdgeType(a, b) : placed[previous].Element.Type;
                var gapA = placed[k].Inner.Right(a) - outerPrev.Right(a);
                var gapB = placed[k].Inner.Left(b) - outerPrev.Left(b);
                var type = placed[k].Element.Type;
                if (Math.Min(gapA, gapB) < -GapFill.MinGap && overlaps.Add((previous, k)))
                {
                    var name = previous < 0
                        ? (typePrev == ElementType.Carriageway ? "проезжую часть" : "площадку остановки")
                        : Invariant($"{placed[previous].Element.Id} ({typePrev})");
                    var at = gapA <= gapB ? a : b;
                    _warnings.Add(Issue.OnAxis(Invariant($"Элемент {placed[k].Element.Id} ({type}) заходит на {name} около {at:0} м от начала оси."), at, Lateral(placed[k].Inner, at, side)));
                }

                if (GapFill.IsNarrowIsland(typePrev, type, Math.Max(gapA, gapB)))
                {
                    _warnings.Add(Issue.OnAxis(Invariant($"Островок у элемента {placed[k].Element.Id} уже {GapFill.MinIsland} м — не построен."), (a + b) / 2, Lateral(placed[k].Inner, (a + b) / 2, side)));
                }

                if (GapFill.IsBikeTooClose(typePrev, type, Math.Min(gapA, gapB)) && bikeWarned.Add(k))
                {
                    _warnings.Add(Issue.OnAxis(Invariant($"Велодорожка {placed[k].Element.Id} ближе {GapFill.MinBikeOffset} м к проезжей части около {Math.Max(a, 0):0} м от начала оси — сдвиньте её ось."), Math.Max(a, 0), Lateral(placed[k].Inner, Math.Max(a, 0), side)));
                }

                if (!raw.TryGetValue((previous, k), out var pieces))
                {
                    raw[(previous, k)] = pieces = new List<GapPiece>();
                }

                pieces.Add(new GapPiece(a, b, gapA, gapB, typePrev, type));
                previous = k;
            }
        }

        var gaps = raw.ToDictionary(r => r.Key, r => FilledRuns(r.Value));

        for (var k = 0; k < placed.Count; k++)
        {
            var p = placed[k];
            foreach (var pair in gaps.Where(g => g.Key.To == k).OrderBy(g => g.Key.From))
            {
                var typePrev = pair.Key.From < 0 ? coreType : placed[pair.Key.From].Element.Type;
                var fill = GapFill.Fill(typePrev, p.Element.Type, double.MaxValue) ?? ElementType.Gap;
                var outerPrev = pair.Key.From < 0 ? edge : placed[pair.Key.From].Outer;
                var gap = new Slot(side, fill, _nextGroup++, WithZeros(pair.Value), new SlotAttr(TemplateElement.Of(fill, 0), null, -1))
                {
                    InnerOffset = outerPrev * sign,
                    OuterOffset = p.Inner * sign,
                };
                _slots[side].Add(gap);
            }

            var width = PiecewiseLinear.Trapezoid(p.Span.From, p.Span.From, p.Span.To, p.Span.To, p.Element.Width);
            var slot = new Slot(side, p.Element.Type, _nextGroup++, width, new SlotAttr(p.Element.Element, null, p.Index, p.Element.Id))
            {
                InnerOffset = p.Inner * sign,
                OuterOffset = p.Outer * sign,
            };
            _slots[side].Add(slot);
        }

        for (var i = 0; i < _slots[side].Count; i++)
        {
            _slots[side][i].Order = i;
        }
    }

    /// <summary>Промежуток на участке [A, B]: ширина линейна от GA до GB; типы соседей.</summary>
    private sealed record GapPiece(double A, double B, double GA, double GB, ElementType? Inner, ElementType Outer);

    /// <summary>
    /// Заполненные части промежутка (пары точек «начало, конец» с шириной). Газон заполняет промежуток целиком от места,
    /// где элемент отходит от соседа (ширина 0), если где-то на этом протяжении промежуток не уже
    /// <see cref="GapFill.MinGap"/>: клин газона начинается в точке, кромки сходятся — контуры замкнуты. Островок
    /// между проезжими частями — только где не уже <see cref="GapFill.MinIsland"/> (там торец-нос).
    /// </summary>
    private static List<(double X, double W)> FilledRuns(List<GapPiece> pieces)
    {
        // Положительные куски (ширина > 0), разрезанные в нулях, и протяжения из соседних кусков.
        var runs = new List<List<GapPiece>>();
        GapPiece? last = null;
        foreach (var p in pieces)
        {
            foreach (var part in Positive(p))
            {
                var joined = last is not null && runs.Count > 0 && part.A - last.B <= Tolerance.Eps && last.GB > Tolerance.Eps
                             && part.GA > Tolerance.Eps && last.Inner == part.Inner;
                if (!joined)
                {
                    runs.Add(new List<GapPiece>());
                }

                runs[runs.Count - 1].Add(part);
                last = part;
            }
        }

        var points = new List<(double X, double W)>();
        foreach (var run in runs)
        {
            var widest = run.Max(p => Math.Max(p.GA, p.GB));
            var island = run[0].Inner == ElementType.Carriageway && run[0].Outer == ElementType.Carriageway;
            if (GapFill.Fill(run[0].Inner, run[0].Outer, widest) is null)
            {
                continue;
            }

            foreach (var p in run)
            {
                var filled = island
                    ? Filled(p.A, p.B, p.GA, p.GB, w => GapFill.Fill(p.Inner, p.Outer, w) is not null)
                    : new[] { (p.A, p.B, p.GA, p.GB) };
                foreach (var (x0, x1, w0, w1) in filled)
                {
                    points.Add((x0, w0));
                    points.Add((x1, w1));
                }
            }
        }

        return points;
    }

    /// <summary>Части куска, где ширина промежутка больше нуля (в местах смены знака — от нуля).</summary>
    private static IEnumerable<GapPiece> Positive(GapPiece p)
    {
        if (p.GA > Tolerance.Eps && p.GB > Tolerance.Eps)
        {
            yield return p;
        }
        else if (p.GA > Tolerance.Eps || p.GB > Tolerance.Eps)
        {
            var x = p.A + ((p.B - p.A) * p.GA / (p.GA - p.GB));
            if (p.GA > Tolerance.Eps && x - p.A > Tolerance.Eps)
            {
                yield return p with { B = x, GB = 0 };
            }
            else if (p.GB > Tolerance.Eps && p.B - x > Tolerance.Eps)
            {
                yield return p with { A = x, GA = 0 };
            }
        }
    }

    /// <summary>
    /// Части участка [a, b], где промежуток (линейный от <paramref name="ga"/> до <paramref name="gb"/>) заполняется:
    /// (начало, конец, ширина в начале, в конце).
    /// </summary>
    private static IEnumerable<(double X0, double X1, double W0, double W1)> Filled(double a, double b, double ga, double gb, Func<double, bool> fills)
    {
        double G(double x) => ga + ((gb - ga) * (x - a) / (b - a));
        var cuts = new List<double> { a, b };
        foreach (var level in new[] { GapFill.MinGap, GapFill.MinIsland })
        {
            if ((ga - level) * (gb - level) < 0)
            {
                cuts.Add(a + ((b - a) * (level - ga) / (gb - ga)));
            }
        }

        cuts.Sort();
        for (var i = 1; i < cuts.Count; i++)
        {
            var (x0, x1) = (cuts[i - 1], cuts[i]);
            if (x1 - x0 > Tolerance.Eps && fills(G((x0 + x1) / 2)))
            {
                yield return (x0, x1, G(x0), G(x1));
            }
        }
    }

    /// <summary>Функция из кусков (пары точек), ноль между ними; на стыках — скачки.</summary>
    private static PiecewiseLinear WithZeros(List<(double X, double W)> pieces)
    {
        var points = new List<(double X, double Y)>();
        for (var i = 0; i < pieces.Count; i += 2)
        {
            var (x0, w0) = pieces[i];
            var (x1, w1) = pieces[i + 1];
            points.Add((x0, 0));
            points.Add((x0, w0));
            points.Add((x1, w1));
            points.Add((x1, 0));
        }

        return new PiecewiseLinear(points);
    }

    private static string Invariant(FormattableString s) => s.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private void Finish(Side side)
    {
        var sign = side == Side.Left ? 1.0 : -1.0;
        var cumulative = PiecewiseLinear.Zero;
        var list = _slots[side];
        var island = _islands.TryGetValue(side, out var found) ? found : ((PiecewiseLinear Line, int After)?)null;
        var behind = PiecewiseLinear.Zero;
        for (var i = 0; i < list.Count; i++)
        {
            var slot = list[i];
            slot.Order = i;
            if (island is { } block && i >= block.After)
            {
                // За островной платформой — параллели её кромки: на отгибе ширины поперёк те же, дуги концентричны.
                slot.InnerOffset = PiecewiseLinear.Parallel(block.Line, behind) * sign;
                behind += slot.Width;
                slot.OuterOffset = PiecewiseLinear.Parallel(block.Line, behind) * sign;
                continue;
            }

            slot.InnerOffset = cumulative * sign;
            cumulative += slot.Width;
            slot.OuterOffset = cumulative * sign;
        }
    }
}
