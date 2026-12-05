using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

/// <summary>
/// Генерация плана дороги: поперечник по длине (<see cref="CrossSection"/>) → границы, разметка, контуры, примыкания.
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
        public const string BikeCenter = "bike-center";
        public const string Platform = "platform";
        public const string Driveway = "driveway";
        public const string DrivewayCurb = "driveway-curb";
        public const string Corner = "corner";
        public const string Cap = "cap";
    }

    /// <summary>Один шаблон на всю ось (этап 1).</summary>
    public static RoadGeometry Generate(Path2 axis, RoadTemplate template) => Generate(axis, new Road(string.Empty, string.Empty, template));

    public static RoadGeometry Generate(Path2 axis, Road road)
    {
        var cs = CrossSection.Build(road, axis.Length);
        var warnings = new List<string>(cs.Warnings);
        var builder = new CurveBuilder(axis, warnings, cs.RoundedTransitions);
        WarnRoundedTransitions(cs, road, warnings);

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

        var extra = new List<OutputCurve>();
        RoundCorners(cs, axis, lines, warnings);
        Roundings.BikeCorners(axis, road, lines, cs.BikeCrossings.Select(c => (c.A, c.B)).ToList(), warnings);
        foreach (var nose in cs.Noses)
        {
            Nose(axis, nose, lines, extra);
        }

        Roundings.WedgeNoses(lines, extra);
        foreach (var crossing in cs.BikeCrossings)
        {
            BikeCrossing(cs, axis, road, builder, crossing, lines, extra, warnings);
        }

        Roundings.BikeEnds(cs, axis, road, lines, extra, warnings);

        foreach (var dw in cs.Driveways)
        {
            DrivewayBuilder.Apply(cs, axis, dw, lines, extra, warnings);
        }

        var curves = lines.SelectMany(l => l.Parts().Select(p => new OutputCurve(p, l.Layer, l.Role))).ToList();
        curves.AddRange(Platforms(cs, builder));
        curves.AddRange(extra);
        return new RoadGeometry(Strips(cs, intervals, builder), curves, warnings);
    }

    // ---------------- скругления и торцы островков ----------------

    /// <summary>Предупреждение, если радиус скругления отгона перехода не вписывается в самый большой сдвиг линий.</summary>
    private static void WarnRoundedTransitions(CrossSection cs, Road road, List<string> warnings)
    {
        foreach (var r in cs.RoundedTransitions)
        {
            var rise = cs.Left.Concat(cs.Right)
                .Where(s => !s.OuterOffset.BreaksWithin(r.From, r.To).Any())
                .Select(s => Math.Abs(s.OuterOffset.Left(r.To) - s.OuterOffset.Right(r.From)))
                .DefaultIfEmpty(0).Max();
            var length = r.To - r.From;
            if (rise <= Tolerance.Eps || length < 2 * rise)
            {
                continue;
            }

            var max = VariableOffset.TwoArcsRadius(length, rise);
            if (r.Radius > max + Tolerance.Eps)
            {
                warnings.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "Отгон {0} … {1}: радиус {2:0.##} м не вписывается (длина {3:0.##} м, сдвиг {4:0.##} м) — построены две дуги R {5:0.#} м; для R {2:0.##} м нужен отгон не короче {6:0.#} м.",
                    StationFormat.Format(road.StationStart + r.From),
                    StationFormat.Format(road.StationStart + r.To),
                    r.Radius,
                    length,
                    rise,
                    max,
                    VariableOffset.RequiredLength(rise, r.Radius)));
            }
        }
    }

    private static Vec2 PointAt(Path2 axis, double x, double offset)
    {
        var s = Math.Max(0, Math.Min(axis.Length, x));
        return axis.PointAt(s) + (axis.TangentAt(s).PerpLeft * offset);
    }

    /// <summary>Скругления изломов кромок: излом ищется среди вершин построенных линий.</summary>
    private static void RoundCorners(CrossSection cs, Path2 axis, List<Line> lines, List<string> warnings)
    {
        foreach (var r in cs.Roundings)
        {
            var corner = PointAt(axis, r.X, (r.Inner ? r.Slot.InnerOffset : r.Slot.OuterOffset).At(r.X));
            var done = false;
            foreach (var line in lines.Where(l => l.Role == Roles.Edge))
            {
                var joint = Fillets.JointAt(line.Path, corner, 1e-4);
                if (joint < 0)
                {
                    continue;
                }

                if (Fillets.Round(line.Path, joint, r.Radius) is { } rounded)
                {
                    line.Path = rounded;
                    done = true;
                }

                break;
            }

            if (!done)
            {
                var message = string.Format(CultureInfo.InvariantCulture, "Скругление R {0:0.##} м на {1:0.##} м от начала оси не вписалось.", r.Radius, r.X);
                if (!warnings.Contains(message))
                {
                    warnings.Add(message);
                }
            }
        }
    }

    /// <summary>
    /// Торец островка: поперечная линия со скруглёнными углами; кромки островка у торца подрезаются на радиус.
    /// Скругление строится в касательной плоскости оси в точке торца (на кривой — с погрешностью r²/2R).
    /// </summary>
    private static void Nose(Path2 axis, IslandNose nose, List<Line> lines, List<OutputCurve> extra)
    {
        var x = nose.X;
        var oi = nose.Direction > 0 ? nose.Island.InnerOffset.Right(x) : nose.Island.InnerOffset.Left(x);
        var oo = nose.Direction > 0 ? nose.Island.OuterOffset.Right(x) : nose.Island.OuterOffset.Left(x);
        var pi = PointAt(axis, x, oi);
        var po = PointAt(axis, x, oo);
        var width = pi.DistanceTo(po);
        if (width <= Tolerance.Eps)
        {
            return;
        }

        var along = axis.TangentAt(Math.Max(0, Math.Min(axis.Length, x))) * nose.Direction;
        var across = (po - pi).Normalized();
        var r = Math.Min(nose.Radius, width / 2);
        var layer = OutputLayers.EdgeOf(ElementType.Carriageway);
        foreach (var corner in new[] { pi, po })
        {
            foreach (var line in lines.Where(l => l.Role == Roles.Edge))
            {
                var t0 = line.Path.ClosestParameter(corner);
                if (line.Path.PointAt(t0).DistanceTo(corner) > 1e-3)
                {
                    continue;
                }

                layer = line.Layer;
                if (r > Tolerance.Eps)
                {
                    var end = corner + (along * r);
                    var t1 = line.Path.ClosestParameter(end);
                    if (line.Path.PointAt(t1).DistanceTo(end) < 0.05 && Math.Abs(t1 - t0) > Tolerance.Eps)
                    {
                        line.Cuts.Add((Math.Min(t0, t1), Math.Max(t0, t1)));
                    }
                }
            }
        }

        var segments = new List<Segment>();
        if (r > Tolerance.Eps)
        {
            var c1 = pi + (along * r) + (across * r);
            segments.Add(ArcSeg.Through(pi + (along * r), c1 + ((pi - c1).Normalized() * r), pi + (across * r)) ?? (Segment)new LineSeg(pi + (along * r), pi + (across * r)));
            if (width - (2 * r) > Tolerance.Eps)
            {
                segments.Add(new LineSeg(pi + (across * r), po - (across * r)));
            }

            var c2 = po + (along * r) - (across * r);
            segments.Add(ArcSeg.Through(po - (across * r), c2 + ((po - c2).Normalized() * r), po + (along * r)) ?? (Segment)new LineSeg(po - (across * r), po + (along * r)));
        }
        else
        {
            segments.Add(new LineSeg(pi, po));
        }

        extra.Add(new OutputCurve(new Path2(segments), layer, Roles.Cap));
    }

    // ---------------- переход велодорожки за тротуар ----------------

    /// <summary>
    /// Велодорожка на отгоне остановки идёт наискось через тротуар: кромки (и ось) велодорожки — прямыми от прежнего
    /// положения до нового, линии стопки на месте велодорожки убираются, кромки тротуара прерываются там, где по ним идёт велодорожка.
    /// </summary>
    private static void BikeCrossing(CrossSection cs, Path2 axis, Road road, CurveBuilder builder, BikeCrossing c, List<Line> lines, List<OutputCurve> extra, List<string> warnings)
    {
        var (a, b) = (c.A, c.B);
        var (from, to) = c.Outward ? (c.Before, c.Behind) : (c.Behind, c.Before);
        PiecewiseLinear Diagonal(Func<Slot, PiecewiseLinear> edge) => new(new[] { (a, edge(from).At(a)), (b, edge(to).At(b)) });
        var inner = Diagonal(s => s.InnerOffset);
        var outer = Diagonal(s => s.OuterOffset);

        // Без изломов: дуга — прямая — дуга радиуса велодорожки (касательные к прямым кускам до и после перехода).
        var rise = Math.Max(Math.Abs(inner.At(b) - inner.At(a)), Math.Abs(outer.At(b) - outer.At(a)));
        if (rise > Tolerance.Eps && VariableOffset.TwoArcsRadius(b - a, rise) < DesignRadii.BikeMin - Tolerance.Eps)
        {
            var message = string.Format(
                CultureInfo.InvariantCulture,
                "Велодорожка у остановки {0} … {1}: переход за тротуар короткий — радиус {2:0.#} м меньше {3:0.#} м.",
                StationFormat.Format(road.StationStart + a),
                StationFormat.Format(road.StationStart + b),
                VariableOffset.TwoArcsRadius(b - a, rise),
                DesignRadii.BikeMin);
            if (!warnings.Contains(message))
            {
                warnings.Add(message);
            }
        }

        var shapes = new List<(PiecewiseLinear Offset, OutputLayer Layer, string Role)>
        {
            (inner, OutputLayers.EdgeOf(ElementType.Bike), Roles.Edge),
            (outer, OutputLayers.EdgeOf(ElementType.Bike), Roles.Edge),
        };
        if (cs.AttrAt(c.Before, (a + b) / 2).Element.Bidirectional)
        {
            shapes.Add(((inner + outer) * 0.5, OutputLayer.Bike, Roles.BikeCenter));
        }

        foreach (var (offset, layer, role) in shapes)
        {
            if (builder.Build(offset, a, b, DesignRadii.Bike) is { } path)
            {
                extra.Add(new OutputCurve(path, layer, role));
            }
        }

        var moving = new HashSet<Slot>(c.Moving);
        bool IsMoving(Slot? s) => s is not null && moving.Contains(s);
        foreach (var line in lines)
        {
            var removed = new List<(double From, double To)>();
            foreach (var piece in line.Run.Pieces.Where(p => p.A >= a - Tolerance.Eps && p.B <= b + Tolerance.Eps))
            {
                if (piece.Lower == piece.Upper)
                {
                    // Внутренние линии (ось велодорожки) переставляемых слотов.
                    if (piece.Lower is { } slot && moving.Contains(slot))
                    {
                        removed.Add((piece.A, piece.B));
                    }

                    continue;
                }

                if (piece.Side != c.Before.Side || !(IsMoving(piece.Inner) || IsMoving(piece.Outer)))
                {
                    continue;
                }

                if (piece.Inner == c.Sidewalk || piece.Outer == c.Sidewalk)
                {
                    // Кромка тротуара: прерывается там, где по ней идёт велодорожка.
                    if (Inside(piece, inner, outer) is { } range)
                    {
                        removed.Add(range);
                    }
                }
                else
                {
                    // Прежние и будущие места велодорожки и газонов при ней.
                    removed.Add((piece.A, piece.B));
                }
            }

            foreach (var (x0, x1) in Merge(removed))
            {
                var p0 = line.Run.Pieces.FirstOrDefault(p => p.A <= x0 + Tolerance.Eps && p.B > x0 + Tolerance.Eps);
                var p1 = line.Run.Pieces.LastOrDefault(p => p.A < x1 - Tolerance.Eps && p.B >= x1 - Tolerance.Eps);
                if (p0 is null || p1 is null)
                {
                    continue;
                }

                var t0 = line.Path.ClosestParameter(PointAt(axis, x0, p0.Offset.Right(x0)));
                var t1 = line.Path.ClosestParameter(PointAt(axis, x1, p1.Offset.Left(x1)));
                if (Math.Abs(t1 - t0) > Tolerance.Eps)
                {
                    line.Cuts.Add((Math.Min(t0, t1), Math.Max(t0, t1)));
                }
            }
        }
    }

    /// <summary>Часть куска, лежащая строго внутри полосы между <paramref name="inner"/> и <paramref name="outer"/> (по модулю смещения).</summary>
    private static (double From, double To)? Inside(Piece piece, PiecewiseLinear inner, PiecewiseLinear outer)
    {
        double E(double x) => Math.Abs(piece.Offset.At(x));
        var lo = piece.A;
        var hi = piece.B;
        foreach (var g in new Func<double, double>[] { x => E(x) - Math.Abs(inner.At(x)), x => Math.Abs(outer.At(x)) - E(x) })
        {
            var (u, v) = (g(piece.A), g(piece.B));
            if (u <= Tolerance.Eps && v <= Tolerance.Eps)
            {
                return null;
            }

            if (u * v < 0)
            {
                var x = piece.A + ((piece.B - piece.A) * u / (u - v));
                (lo, hi) = u < 0 ? (Math.Max(lo, x), hi) : (lo, Math.Min(hi, x));
            }
        }

        return hi - lo > Tolerance.Eps ? (lo, hi) : null;
    }

    private static IEnumerable<(double From, double To)> Merge(List<(double From, double To)> ranges)
    {
        (double From, double To)? current = null;
        foreach (var r in ranges.OrderBy(r => r.From))
        {
            if (current is { } c && r.From <= c.To + Tolerance.Eps)
            {
                current = (c.From, Math.Max(c.To, r.To));
                continue;
            }

            if (current is { } done)
            {
                yield return done;
            }

            current = r;
        }

        if (current is { } last)
        {
            yield return last;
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
            var bus = cs.AttrAt(below, d).Lane?.Usage == LaneUsage.BusDedicated || cs.AttrAt(above, d).Lane?.Usage == LaneUsage.BusDedicated;
            return (bus ? OutputLayer.LaneBus : OutputLayer.Lane, Roles.LaneDivider);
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

    private static List<Run> InnerRuns(CrossSection cs, List<(double A, double B)> intervals)
    {
        var runs = new List<Run>();
        foreach (var slot in cs.Left.Concat(cs.Right))
        {
            var open = new List<Run>();
            foreach (var (a, b) in intervals)
            {
                var pieces = new List<Piece>();
                if (!slot.Width.IsZeroOn(a, b))
                {
                    var attr = cs.AttrAt(slot, (a + b) / 2);
                    var sign = slot.Side == Side.Left ? 1.0 : -1.0;
                    var center = slot.InnerOffset + (slot.Width * (sign / 2));
                    foreach (var (offset, layer, role) in InnerLines(slot, attr, center, sign))
                    {
                        pieces.Add(new Piece(a, b, offset, slot, slot, layer, role));
                    }
                }

                open = Chain(runs, open, pieces, a);
            }
        }

        return runs;
    }

    private static IEnumerable<(PiecewiseLinear Offset, OutputLayer Layer, string Role)> InnerLines(Slot slot, SlotAttr attr, PiecewiseLinear center, double sign)
    {
        switch (slot.Type)
        {
            case ElementType.Carriageway when attr.Lane?.Usage == LaneUsage.TramShared:
                yield return (center, OutputLayer.Tram, Roles.TrackAxis);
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
                yield return (center, OutputLayer.Bike, Roles.BikeCenter);
                break;
        }
    }

    // ---------------- контуры и площадки ----------------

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

                    var index = slots.Select(s => cs.AttrAt(s, (from + to) / 2).ElementIndex).FirstOrDefault(i => i >= 0);
                    strips.Add(new Strip(first.Type, side, index, first.InnerOffset.At(from), last.OuterOffset.At(from), inner, outer, Contour(inner, outer)));
                }
            }
        }

        return strips;
    }

    private static IEnumerable<OutputCurve> Platforms(CrossSection cs, CurveBuilder builder)
    {
        foreach (var p in cs.Platforms)
        {
            var sign = p.Side == Side.Left ? 1.0 : -1.0;
            var inner = builder.Build(p.Anchor.OuterOffset, p.From, p.To);
            var outer = builder.Build(p.Anchor.OuterOffset + PiecewiseLinear.Constant(sign * p.Width), p.From, p.To);
            if (inner is not null && outer is not null)
            {
                yield return new OutputCurve(Contour(inner, outer), OutputLayer.Stop, Roles.Platform);
            }
        }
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
        private readonly List<string> _warnings;

        // Отгоны прямые: S-кривая «два радиуса» (TransitionShape.TwoArcs) — будущая опция события, не умолчание.
        private readonly TransitionShape _shape = TransitionShape.Linear;

        private readonly IReadOnlyList<RoundedRamp> _rounded;

        public CurveBuilder(Path2 axis, List<string> warnings, IReadOnlyList<RoundedRamp>? rounded = null)
        {
            _axis = axis;
            _warnings = warnings;
            _rounded = rounded ?? Array.Empty<RoundedRamp>();
        }

        public Path2? Build(PiecewiseLinear offset, double from, double to)
        {
            try
            {
                return VariableOffset.Build(_axis, offset, from, to, _shape, _rounded);
            }
            catch (GeometryException ex)
            {
                Warn(ex);
                return null;
            }
        }

        /// <summary>Кривая смещения, линейный отгон на [<paramref name="from"/>, <paramref name="to"/>] которой скругляется радиусом <paramref name="radius"/>.</summary>
        public Path2? Build(PiecewiseLinear offset, double from, double to, double radius)
        {
            try
            {
                return VariableOffset.Build(_axis, offset, from, to, _shape, new[] { new RoundedRamp(from, to, radius) });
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
