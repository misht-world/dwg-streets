using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

/// <summary>
/// Генерация плана дороги: поперечник по длине (<see cref="CrossSection"/>) → границы, разметка, контуры.
/// </summary>
public static class RoadGenerator
{
    /// <summary>Роли линий (для отладки и тестов).</summary>
    public static class Roles
    {
        public const string Edge = "edge";
        public const string CenterLine = "center";
        public const string LaneDivider = "lane";
        public const string TrackAxis = "track";

        /// <summary>Поворот трамвая в узле (дуга между путями двух ветвей).</summary>
        public const string TrackTurn = "track-turn";
        public const string BikeCenter = "bike-center";
        public const string Corner = "corner";
        public const string Cap = "cap";
        public const string Driveway = "driveway";
        public const string Crossing = "crossing";
        public const string CrossSidewalk = "cross-sidewalk";
        public const string BikeCrossing = "bike-crossing";
        public const string CrossCorner = "cross-corner";
        public const string Chamfer = "chamfer";

        /// <summary>Сопряжение велопереезда по дуге угла узла: узел его не срезает (дугу он укорачивает сам).</summary>
        public const string CrossJoin = "cross-join";
        public const string Zebra = "zebra";
        public const string BikeCrossingMark = "bike-crossing-mark";
        public const string Arrow = "arrow";
        public const string BusLetter = "bus-letter";

        /// <summary>Маркер проблемы (слой проверок, этап 6).</summary>
        public const string Issue = "issue";
    }

    /// <summary>Один шаблон на всю ось (этап 1).</summary>
    public static RoadGeometry Generate(Path2 axis, RoadTemplate template) => Generate(axis, StreetTemplates.NewStreet(string.Empty, string.Empty, template));

    /// <summary>
    /// План улицы. <paramref name="parcels"/> — границы участков для въездов (handle → путь): кромки въезда
    /// обрываются на них. <paramref name="mouths"/> — устья проездов, примыкающих к улице (<see cref="Adjoinings"/>).
    /// <paramref name="checks"/> — сверка с шаблоном (<see cref="BuildChecks"/>); в AutoCAD — только по SR_CHECK.
    /// </summary>
    public static RoadGeometry Generate(
        Path2 axis, Street road, IReadOnlyDictionary<string, Path2>? parcels = null, MarkingStyle? marking = null, IReadOnlyList<JunctionArms>? junctions = null,
        IReadOnlyList<AdjoiningGeometry>? mouths = null, bool checks = true)
    {
        // Явные дуги на осях элементов (FILLET) — до поперечника: кромки и соседи идут по дуге.
        var arcWarnings = new List<Issue>();
        var arcs = new List<(double From, double To)>();
        road = ElementAxes.Rounded(axis, road, arcWarnings, arcs);
        var cs = CrossSection.Build(road, axis.Length);
        var warnings = new List<Issue>(cs.Warnings.Concat(arcWarnings));
        var builder = new CurveBuilder(axis, warnings);

        var xs = new[] { 0.0, axis.Length }
            .Concat(cs.Left.Concat(cs.Right).SelectMany(s => s.Width.BreaksWithin(0, axis.Length)))
            .OrderBy(x => x).ToList();
        var intervals = new List<(double A, double B)>();
        for (var i = 1; i < xs.Count; i++)
        {
            if (xs[i] - xs[i - 1] > Tolerance.Eps)
            {
                intervals.Add((xs[i - 1], xs[i]));
            }
        }

        var boundaries = BoundaryRuns(cs, intervals);
        var inner = InnerRuns(cs, intervals);
        var lines = new List<Line>();
        foreach (var run in boundaries.Concat(inner))
        {
            if (builder.Build(run.Pieces) is { } path)
            {
                lines.Add(new Line(path, run.Layer, run.Role, run));
            }
        }

        var extra = new List<OutputCurve>(Caps(axis, road, cs, warnings));
        // Скачок обхода остановки в точке узла (Attached.NearJunctions) срезается узлом — изломом не считается.
        var bends = Roundings.BikeCorners(axis, lines, warnings, arcs.Concat(road.JunctionZones.Select(z => (From: z.At - 1, To: z.At + 1))).ToList());
        var sideRoadEnds = SideRoadEnds(road, axis.Length);
        Roundings.SideRoadCorners(axis, lines, sideRoadEnds, warnings);
        Roundings.AlongBike(lines, bends, warnings);
        Roundings.WedgeNoses(lines, extra);
        var surfaces = new List<Strip>();
        var closures = new List<Path2>();
        Crossings.Apply(axis, road, cs, lines, extra, warnings, parcels, surfaces, closures);
        CrossSidewalks.Apply(axis, road, cs, lines, extra, warnings, surfaces, marking ?? MarkingStyle.Default, closures, junctions?.SelectMany(j => j.Corners).ToList());
        Adjoinings.Cut(axis, cs, lines, extra, surfaces, closures, mouths ?? Array.Empty<AdjoiningGeometry>());
        LaneArrows.Apply(axis, road, cs, junctions, extra, warnings, marking ?? MarkingStyle.Default);
        BusLanes.Apply(axis, cs, junctions, extra, marking ?? MarkingStyle.Default);

        var curves = lines.SelectMany(l => l.Parts().Select(p => new OutputCurve(p, l.Layer, l.Role))).ToList();
        curves.AddRange(extra);
        // Подстраховка (этап 6б): радиусы оси не меньше минимального шаблона, построенные ширины не меньше заданных.
        if (checks)
        {
            warnings.AddRange(BuildChecks.AxisRadii(axis, road.Template));
            warnings.AddRange(BuildChecks.Widths(axis, cs, curves, surfaces.Select(x => x.Contour).Concat(closures), arcs, bends,
                sideRoadEnds.Select(e => (e.S, DesignRadii.SideRoadCorner))));
        }

        return new RoadGeometry(Strips(cs, intervals, builder).Concat(surfaces).ToList(), curves, warnings) { Closures = closures };
    }

    /// <summary>Места отхода и возврата боковых проездов (не на концах улицы).</summary>
    private static List<(Side Side, double S)> SideRoadEnds(Street road, double length) =>
        road.Elements.Where(e => e.Attach == AttachKind.SideRoad)
            .Select(e => (e.Side, Span: e.Profile.On(length)))
            .Where(x => x.Span is not null)
            .SelectMany(x => new[] { (x.Side, x.Span!.From), (x.Side, x.Span.To) })
            .Where(x => x.Item2 > Tolerance.Eps && x.Item2 < length - Tolerance.Eps)
            .ToList();

    // ---------------- торцы ----------------

    /// <summary>
    /// Поперечные торцы элементов, которые начинаются или обрываются посреди улицы прямым торцом (площадка остановки,
    /// элемент без отгона, SPEC v2 §3.6). Заполнения (газон, отступ) торцов не имеют. Тротуар и велодорожка, которые
    /// так обрываются, — сведение «обрыв» в <paramref name="issues"/> (SPEC v2 §3.6: прямой торец + маркер).
    /// </summary>
    private static IEnumerable<OutputCurve> Caps(Path2 axis, Street road, CrossSection cs, List<Issue> issues)
    {
        var caps = new List<(Slot Slot, double X, bool Left, double Inner, double Outer)>();
        foreach (var slot in cs.Left.Concat(cs.Right).Where(s => !StreetTemplates.IsFill(s.Type) && s.Type != ElementType.Gap))
        {
            foreach (var x in slot.Width.BreaksWithin(0, axis.Length).Distinct())
            {
                if (x <= Tolerance.Eps || x >= axis.Length - Tolerance.Eps || !slot.Width.HasJumpAt(x))
                {
                    continue;
                }

                var (wl, wr) = (slot.Width.Left(x), slot.Width.Right(x));
                if (wl > Tolerance.Eps && wr > Tolerance.Eps)
                {
                    continue;
                }

                var left = wl > Tolerance.Eps;
                caps.Add((slot, x, left, left ? slot.InnerOffset.Left(x) : slot.InnerOffset.Right(x), left ? slot.OuterOffset.Left(x) : slot.OuterOffset.Right(x)));
            }
        }

        // Элемент обрывается там, где на тех же местах начинается другой того же слоя (полоса переходит в съезд
        // бокового проезда) — торца нет.
        bool Continued((Slot Slot, double X, bool Left, double Inner, double Outer) c) => caps.Any(o =>
            o.Slot != c.Slot && o.Slot.Side == c.Slot.Side && o.Left != c.Left && Tolerance.AreEqual(o.X, c.X)
            && OutputLayers.EdgeOf(o.Slot.Type) == OutputLayers.EdgeOf(c.Slot.Type)
            && Tolerance.AreEqual(o.Inner, c.Inner) && Tolerance.AreEqual(o.Outer, c.Outer));

        foreach (var c in caps.Where(c => !Continued(c)))
        {
            // Площадки остановок и платформы (присоединённые элементы) кончаются торцом по замыслу — не обрыв.
            if (c.Slot.Type is ElementType.Sidewalk or ElementType.Bike && road.Elements.FirstOrDefault(e => e.Id == c.Slot.Attr.ElementId) is { IsAttached: false })
            {
                var what = c.Slot.Type == ElementType.Sidewalk ? "Тротуар" : "Велодорожка";
                issues.Add(Issue.OnAxis(
                    string.Format(CultureInfo.InvariantCulture, "{0} обрывается в {1:0.#} м от начала оси — прямой торец (обрыв).", what, c.X),
                    // Маркер — в пропуске рядом с торцом, чтобы не лежал на его линии.
                    c.X + ((c.Left ? 1 : -1) * (IssueMarkers.Radius + 0.5)),
                    (c.Inner + c.Outer) / 2,
                    IssueLevel.Info));
            }

            var p = axis.PointAt(c.X);
            var n = axis.TangentAt(c.X).PerpLeft;
            yield return new OutputCurve(
                new Path2(new Segment[] { new LineSeg(p + (n * c.Inner), p + (n * c.Outer)) }),
                OutputLayers.EdgeOf(c.Slot.Type),
                Roles.Cap);
        }
    }

    // ---------------- границы ----------------

    /// <summary>Границы на каждом интервале, связанные в непрерывные линии.</summary>
    private static List<Run> BoundaryRuns(CrossSection cs, List<(double A, double B)> intervals)
    {
        var runs = new List<Run>();
        var open = new List<Run>();
        foreach (var (a, b) in intervals)
        {
            var mid = (a + b) / 2;
            bool Present(Slot s) => !s.Width.IsZeroOn(a, b);
            var sequence = cs.Right.Where(Present).Reverse().Concat(cs.Left.Where(Present)).ToList();
            var pieces = new List<Piece>();
            for (var k = 0; k <= sequence.Count && sequence.Count > 0; k++)
            {
                var below = k > 0 ? sequence[k - 1] : null;
                var above = k < sequence.Count ? sequence[k] : null;
                var style = Boundary(cs, below, above, mid);
                if (style is not { } st)
                {
                    continue;
                }

                var offset = above is { Side: Side.Right } ? above.OuterOffset
                    : below is { Side: Side.Left } ? below.OuterOffset
                    : PiecewiseLinear.Zero;
                pieces.Add(new Piece(a, b, offset, below, above, st.Layer, st.Role));
            }

            open = Chain(runs, open, pieces, a);
        }

        return runs;
    }

    /// <summary>Присоединяет куски интервала к линиям, закончившимся в <paramref name="a"/>; возвращает новые «открытые» линии.</summary>
    private static List<Run> Chain(List<Run> runs, List<Run> open, List<Piece> pieces, double a)
    {
        var next = new List<Run>();
        var used = new HashSet<Run>();
        foreach (var piece in pieces)
        {
            Run? best = null;
            var bestScore = 0;
            foreach (var run in open)
            {
                if (used.Contains(run) || run.Layer != piece.Layer || run.Role != piece.Role)
                {
                    continue;
                }

                var last = run.Pieces[run.Pieces.Count - 1];
                var continuous = Tolerance.AreEqual(last.Offset.Left(a), piece.Offset.Right(a));
                var score = (last.Lower == piece.Lower && last.Upper == piece.Upper ? 4 : 0)
                            + (last.Lower == piece.Lower || last.Upper == piece.Upper ? 2 : 0)
                            + (continuous ? 1 : 0);
                if ((continuous || score >= 4) && score > bestScore)
                {
                    best = run;
                    bestScore = score;
                }
            }

            if (best is null)
            {
                best = new Run(piece.Layer, piece.Role);
                runs.Add(best);
            }

            best.Pieces.Add(piece);
            used.Add(best);
            next.Add(best);
        }

        return next;
    }

    private static (OutputLayer Layer, string Role)? Boundary(CrossSection cs, Slot? below, Slot? above, double d)
    {
        var a = below?.Type;
        var b = above?.Type;

        // Ось: одинаковые первые элементы слева и справа — это один элемент.
        if (below is { Side: Side.Right } && above is { Side: Side.Left } && a == b)
        {
            return a == ElementType.Carriageway ? (OutputLayer.Lane, Roles.CenterLine) : null;
        }

        // Полосы одной проезжей части.
        if (below is not null && above is not null && below.Group == above.Group && below.Side == above.Side)
        {
            var bus = below.Attr.Lane?.Usage == LaneUsage.BusDedicated || above.Attr.Lane?.Usage == LaneUsage.BusDedicated;
            return (bus ? OutputLayer.LaneBus : OutputLayer.Lane, Roles.LaneDivider);
        }

        // Разные проезжие части вплотную (съезд бокового проезда, где островка ещё нет) — одно покрытие, линии нет.
        if (a == ElementType.Carriageway && b == ElementType.Carriageway && below!.Side == above!.Side)
        {
            return null;
        }

        var candidates = new[] { a, b }.Where(t => t is not null && t != ElementType.Gap).Select(t => t!.Value).ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        var winner = candidates.OrderByDescending(OutputLayers.Priority).First();
        return (OutputLayers.EdgeOf(winner), Roles.Edge);
    }

    // ---------------- внутренняя разметка элементов ----------------

    /// <summary>Смещения осей трамвайных путей в месте <paramref name="s"/> (как на плане), по возрастанию — справа налево.</summary>
    internal static List<double> TrackOffsets(CrossSection cs, double s)
    {
        var result = new List<double>();
        foreach (var slot in cs.Left.Concat(cs.Right).Where(x => x.Type == ElementType.TramBed && x.Width.At(s) > Tolerance.Eps))
        {
            var sign = slot.Side == Side.Left ? 1.0 : -1.0;
            var center = PiecewiseLinear.Parallel(slot.InnerOffset, slot.Width * (sign / 2)).At(s);
            var spacing = slot.Attr.Element.TrackSpacing;
            if (IsCentralTram(cs, slot) && spacing > 0)
            {
                result.Add(sign * spacing / 2);
            }
            else if (spacing > 0)
            {
                result.Add(center - (spacing / 2));
                result.Add(center + (spacing / 2));
            }
            else
            {
                result.Add(center);
            }
        }

        result.Sort();
        return result;
    }

    /// <summary>Трамвайное полотно у оси на обеих сторонах — одно полотно, ось улицы посередине.</summary>
    private static bool IsCentralTram(CrossSection cs, Slot slot) =>
        slot.Order == 0
        && (slot.Side == Side.Left ? cs.Right : cs.Left).FirstOrDefault(x => x.Order == 0)?.Type == ElementType.TramBed;

    private static List<Run> InnerRuns(CrossSection cs, List<(double A, double B)> intervals)
    {
        var runs = new List<Run>();
        foreach (var slot in cs.Left.Concat(cs.Right))
        {
            var open = new List<Run>();
            var sign = slot.Side == Side.Left ? 1.0 : -1.0;
            List<(PiecewiseLinear Offset, OutputLayer Layer, string Role)>? lines = null;
            foreach (var (a, b) in intervals)
            {
                var pieces = new List<Piece>();
                if (!slot.Width.IsZeroOn(a, b))
                {
                    // Линии элемента — одни на всю улицу (посередине и на наклонных участках): считаются один раз.
                    lines ??= InnerLines(cs, slot, slot.Attr, PiecewiseLinear.Parallel(slot.InnerOffset, slot.Width * (sign / 2)), sign).ToList();
                    foreach (var (offset, layer, role) in lines)
                    {
                        pieces.Add(new Piece(a, b, offset, slot, slot, layer, role));
                    }
                }

                open = Chain(runs, open, pieces, a);
            }
        }

        return runs;
    }

    private static IEnumerable<(PiecewiseLinear Offset, OutputLayer Layer, string Role)> InnerLines(CrossSection cs, Slot slot, SlotAttr attr, PiecewiseLinear center, double sign)
    {
        switch (slot.Type)
        {
            case ElementType.Carriageway when attr.Lane?.Usage == LaneUsage.TramShared:
                yield return (center, OutputLayer.Tram, Roles.TrackAxis);
                break;

            case ElementType.TramBed when IsCentralTram(cs, slot) && attr.Element.TrackSpacing > 0:
                // Полотно у оси, половина на каждой стороне — один путь своей стороны, на половине расстояния между путями.
                yield return (PiecewiseLinear.Constant(sign * attr.Element.TrackSpacing / 2), OutputLayer.Tram, Roles.TrackAxis);
                break;

            case ElementType.TramBed:
                var spacing = attr.Element.TrackSpacing;
                if (spacing > 0)
                {
                    yield return (center - PiecewiseLinear.Constant(spacing / 2), OutputLayer.Tram, Roles.TrackAxis);
                    yield return (center + PiecewiseLinear.Constant(spacing / 2), OutputLayer.Tram, Roles.TrackAxis);
                }
                else
                {
                    yield return (center, OutputLayer.Tram, Roles.TrackAxis);
                }

                break;

            case ElementType.Bike when attr.Element.Bidirectional:
                yield return (center, OutputLayer.Marking, Roles.BikeCenter);
                break;
        }
    }

    // ---------------- контуры ----------------

    private static List<Strip> Strips(CrossSection cs, List<(double A, double B)> intervals, CurveBuilder builder)
    {
        var strips = new List<Strip>();
        foreach (var side in new[] { Side.Left, Side.Right })
        {
            foreach (var group in cs.On(side).Where(s => s.Type != ElementType.Gap).GroupBy(s => s.Group))
            {
                var slots = group.ToList();
                var width = PiecewiseLinear.Sum(slots.Select(s => s.Width));
                var first = slots[0];
                var last = slots[slots.Count - 1];
                foreach (var (from, to) in PresenceRuns(width, intervals))
                {
                    var inner = builder.Build(first.InnerOffset, from, to);
                    var outer = builder.Build(last.OuterOffset, from, to);
                    if (inner is null || outer is null)
                    {
                        continue;
                    }

                    var index = slots.Select(s => s.Attr.ElementIndex).FirstOrDefault(i => i >= 0);
                    strips.Add(new Strip(first.Type, side, index, first.InnerOffset.At(from), last.OuterOffset.At(from), inner, outer, Contour(inner, outer)));
                }
            }
        }

        return strips;
    }

    /// <summary>Непрерывные участки, где функция не тождественный ноль.</summary>
    private static IEnumerable<(double From, double To)> PresenceRuns(PiecewiseLinear width, List<(double A, double B)> intervals)
    {
        double? start = null;
        var end = 0.0;
        foreach (var (a, b) in intervals)
        {
            if (!width.IsZeroOn(a, b))
            {
                if (start is null || !Tolerance.AreEqual(end, a))
                {
                    if (start is { } s)
                    {
                        yield return (s, end);
                    }

                    start = a;
                }

                end = b;
            }
        }

        if (start is { } last)
        {
            yield return (last, end);
        }
    }

    /// <summary>Контур: внутренняя граница, торец, внешняя в обратную сторону, торец.</summary>
    internal static Path2 Contour(Path2 inner, Path2 outer)
    {
        var parts = new List<Segment>(inner.Segments);
        AddIfLong(parts, inner.End, outer.End);
        parts.AddRange(outer.Reversed().Segments);
        AddIfLong(parts, outer.Start, inner.Start);
        return new Path2(parts);
    }

    private static void AddIfLong(List<Segment> parts, Vec2 a, Vec2 b)
    {
        if (a.DistanceTo(b) > Tolerance.Eps)
        {
            parts.Add(new LineSeg(a, b));
        }
    }

    // ---------------- типы ----------------

    /// <summary>Кусок линии на интервале оси [A, B] со смещением <see cref="Offset"/>; между слотами Lower (ниже по смещению) и Upper.</summary>
    internal sealed record Piece(double A, double B, PiecewiseLinear Offset, Slot? Lower, Slot? Upper, OutputLayer Layer, string Role)
    {
        /// <summary>Сторона линии; <c>null</c> — по оси (между правой и левой сторонами).</summary>
        public Side? Side => Lower is { Side: Model.Side.Left } ? Model.Side.Left
            : Upper is { Side: Model.Side.Right } ? Model.Side.Right
            : null;

        /// <summary>Слот ближе к оси (для линии внутри слота — сам слот).</summary>
        public Slot? Inner => Side == Model.Side.Left ? Lower : Side == Model.Side.Right ? Upper : null;

        /// <summary>Слот дальше от оси.</summary>
        public Slot? Outer => Side == Model.Side.Left ? Upper : Side == Model.Side.Right ? Lower : null;
    }

    /// <summary>Непрерывная линия из кусков на соседних интервалах.</summary>
    internal sealed class Run
    {
        public Run(OutputLayer layer, string role)
        {
            Layer = layer;
            Role = role;
        }

        public OutputLayer Layer { get; }

        public string Role { get; }

        public List<Piece> Pieces { get; } = new();

        public Piece? PieceAt(double d) =>
            Pieces.FirstOrDefault(p => d >= p.A - Tolerance.Eps && d <= p.B + Tolerance.Eps);
    }

    /// <summary>Построенная линия и вырезы из неё (параметры вдоль пути).</summary>
    internal sealed class Line
    {
        public Line(Path2 path, OutputLayer layer, string role, Run run)
        {
            Path = path;
            Layer = layer;
            Role = role;
            Run = run;
        }

        public Path2 Path { get; set; }

        public OutputLayer Layer { get; }

        public string Role { get; }

        public Run Run { get; }

        public List<(double From, double To)> Cuts { get; } = new();

        public IEnumerable<Path2> Parts() => Cuts.Count == 0 ? new[] { Path } : Path.Without(Cuts);
    }

    /// <summary>Пути смещения; ошибки построения — в предупреждения (без повторов).</summary>
    internal sealed class CurveBuilder
    {
        private readonly Path2 _axis;
        private readonly List<Issue> _warnings;

        public CurveBuilder(Path2 axis, List<Issue> warnings)
        {
            _axis = axis;
            _warnings = warnings;
        }

        public Path2? Build(PiecewiseLinear offset, double from, double to)
        {
            try
            {
                return VariableOffset.Build(_axis, offset, from, to);
            }
            catch (GeometryException ex)
            {
                Warn(ex);
                return null;
            }
        }

        /// <summary>Линия из кусков: смещение склеивается из функций кусков (скачки на стыках сохраняются).</summary>
        public Path2? Build(IReadOnlyList<Piece> pieces)
        {
            var points = new List<(double, double)>();
            foreach (var p in pieces)
            {
                points.Add((p.A, p.Offset.Right(p.A)));
                points.AddRange(p.Offset.BreaksWithin(p.A, p.B).Select(x => (x, p.Offset.At(x))));
                points.Add((p.B, p.Offset.Left(p.B)));
            }

            return Build(new PiecewiseLinear(points), pieces[0].A, pieces[pieces.Count - 1].B);
        }

        private void Warn(GeometryException ex)
        {
            if (!_warnings.Contains(ex.Message))
            {
                _warnings.Add(ex.Message);
            }
        }
    }
}
