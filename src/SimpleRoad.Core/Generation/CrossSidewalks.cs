using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

/// <summary>
/// Поперечный тротуар и велопереезд (SPEC v2 §5): ось — прямая поперёк улицы; цельная полоса до проезжей части —
/// режет газон, разделительную и чужой путь (там рисуются её кромки), через проезжую часть — переход (переезд), контур
/// пунктиром; разметка на нём прерывается. Тротуар сливается с продольным тротуаром (внутренние углы — фаски 1 м),
/// велопереезд — с велодорожкой (скругления R 4 м, §5). Кромки проезжей части не прерываются.
/// </summary>
public static class CrossSidewalks
{
    /// <summary>
    /// Положение по двум точкам оси: место — где прямая через точки пересекает основную ось, угол — к её направлению
    /// (против часовой, 90° — перпендикулярно), начало и конец — расстояния от этого места вдоль оси тротуара.
    /// Прямая не пересекает основную ось или почти параллельна ей — <see cref="GeometryException"/>.
    /// </summary>
    public static (double S, double Angle, double Start, double End) Place(Path2 main, Vec2 p0, Vec2 p1, double? hint = null)
    {
        var v = p1 - p0;
        if (v.Length <= Tolerance.Eps)
        {
            throw new GeometryException("точки поперечной оси совпадают");
        }

        var dir = v / v.Length;
        var reach = main.Length + v.Length + p0.DistanceTo(main.PointAt(0)) + p0.DistanceTo(main.End);
        var hits = main.IntersectionParameters(new LineSeg(p0 - (dir * reach), p0 + (dir * reach)));
        if (hits.Count == 0)
        {
            throw new GeometryException("поперечная ось должна пересекать основную ось улицы (продолжением)");
        }

        var mid = (p0 + p1) / 2;
        var s = hint is { } h ? hits.OrderBy(x => Math.Abs(x - h)).First() : hits.OrderBy(x => main.PointAt(x).DistanceTo(mid)).First();
        var t = main.TangentAt(s);
        if (dir.Dot(t.PerpLeft) < 0)
        {
            dir = -dir;
        }

        var angle = Math.Atan2(dir.Dot(t.PerpLeft), dir.Dot(t)) * 180 / Math.PI;
        if (angle < Crossings.MinAngle - Tolerance.Eps || angle > Crossings.MaxAngle + Tolerance.Eps)
        {
            throw new GeometryException($"угол поперечной оси к оси улицы меньше {Crossings.MinAngle:0}°");
        }

        var origin = main.PointAt(s);
        var (a, b) = ((p0 - origin).Dot(dir), (p1 - origin).Dot(dir));
        return (s, angle, Math.Min(a, b), Math.Max(a, b));
    }

    internal static (Vec2 Origin, Vec2 Dir)? Frame(Path2 main, CrossPlacement c)
    {
        if (c.S < -Tolerance.Eps || c.S > main.Length + Tolerance.Eps)
        {
            return null;
        }

        var s = Math.Min(Math.Max(c.S, 0), main.Length);
        var t = main.TangentAt(s);
        var a = Math.Min(Math.Max(c.Angle, Crossings.MinAngle), Crossings.MaxAngle) * Math.PI / 180;
        return (main.PointAt(s), (t * Math.Cos(a)) + (t.PerpLeft * Math.Sin(a)));
    }

    /// <summary>
    /// Где ось перехода (велопереезда) относительно середины полосы, м — поперёк полосы к началу улицы (замечание 1б):
    /// ось по краю к началу улицы (<see cref="Justification.Left"/>, слева, если смотреть вдоль оси на левую сторону
    /// улицы) — +½ ширины, по краю к концу (<see cref="Justification.Right"/>) — −½, по центру — 0. Положение
    /// (<see cref="CrossPlacement"/>) — у середины полосы: переключили — полоса на месте, переезжает ось.
    /// </summary>
    public static double AxisShift(StreetElement e) => !e.IsCrossStrip ? 0 : e.Justification switch
    {
        Justification.Left => e.Element.TotalWidth / 2,
        Justification.Right => -e.Element.TotalWidth / 2,
        _ => 0,
    };

    /// <summary>Ось на плане: от начала до конца; <c>null</c> — вне основной оси или нулевой длины.</summary>
    public static Path2? Axis(Path2 main, StreetElement e)
    {
        if (e.Cross is not { } c || c.Length - c.Start <= Tolerance.Eps || Frame(main, c) is not { } f)
        {
            return null;
        }

        var shift = f.Dir.PerpLeft * AxisShift(e);
        return new Path2(new Segment[] { new LineSeg(f.Origin + (f.Dir * c.Start) + shift, f.Origin + (f.Dir * c.Length) + shift) });
    }

    /// <summary>Поперечный тротуар по оси, отредактированной на чертеже (ось по краю — середина полосы рядом).</summary>
    public static StreetElement FromAxis(Path2 main, StreetElement e, Path2 drawn)
    {
        var c = e.Cross ?? throw new GeometryException($"Элемент {e.Id} — не поперечный.");
        var (p0, p1) = (drawn.Start, drawn.End);
        if (AxisShift(e) is var shift && Math.Abs(shift) > Tolerance.Eps)
        {
            var (s0, angle0, _, _) = Place(main, p0, p1, c.S);
            if (Frame(main, c with { S = s0, Angle = angle0 }) is { } f)
            {
                var back = f.Dir.PerpLeft * -shift;
                (p0, p1) = (p0 + back, p1 + back);
            }
        }

        var (s, angle, start, end) = Place(main, p0, p1, c.S);
        return e with { Cross = c with { S = s, Angle = angle, Start = start, Length = end } };
    }

    // ---------------- план ----------------

    private enum Look
    {
        /// <summary>Кромка полосы (в газоне, разделительной, за улицей).</summary>
        Edge,

        /// <summary>Контур пунктиром: переход (переезд) через проезжую часть и трамвайные пути.</summary>
        Dash,

        /// <summary>Не рисуется: внутри продольного элемента того же типа — сливаются.</summary>
        None,

        /// <summary>
        /// Не рисуется и не режет: велодорожка — непрерывная лента, переход (тротуар) примыкает к ней с обеих сторон.
        /// </summary>
        Yield,
    }

    /// <summary>
    /// Как рисуется поперечная полоса в слоте улицы (пользователь, 2026-12-06). Велодорожка — главная: непрерывная
    /// лента; велопереезд режет газон, разделительную и тротуар, с велодорожкой сливается. Переход (поперечный тротуар)
    /// режет газон и разделительную, с тротуаром сливается, к велодорожке примыкает, не прерывая её. Пунктир — только
    /// через проезжую часть и трамвайные пути.
    /// </summary>
    private static Look LookIn(Slot? slot, bool bike) => LookOf(slot?.Type, bike);

    private static Look LookOf(ElementType? type, bool bike) => type switch
    {
        ElementType.Carriageway or ElementType.TramBed => Look.Dash,
        ElementType.Bike => bike ? Look.None : Look.Yield,
        ElementType.Sidewalk when !bike => Look.None,
        _ => Look.Edge,
    };

    /// <summary>Линия улицы, которую полоса режет: не кромка проезжей части (трамвайных путей) и не кромка велодорожки под переходом.</summary>
    private static bool IsCut(RoadGenerator.Piece p, bool bike) =>
        LookIn(p.Lower, bike) is not (Look.Dash or Look.Yield) && LookIn(p.Upper, bike) is not (Look.Dash or Look.Yield);

    /// <summary>
    /// Внутренний угол сопряжения: граница продольного элемента того же типа с газоном, разделительной, чужим путём или
    /// территорией за улицей (переход, уходящий за край тротуара, — пользователь, 2026-12-08).
    /// </summary>
    private static bool IsJoined(RoadGenerator.Piece p, bool bike) =>
        (LookIn(p.Lower, bike), LookIn(p.Upper, bike)) is (Look.None, Look.Edge) or (Look.Edge, Look.None);

    /// <summary>Разметка, прерываемая переходом (переездом): осевая, линии полос, осевая велодорожки.</summary>
    private static bool IsMarking(RoadGenerator.Line l) =>
        l.Role is RoadGenerator.Roles.CenterLine or RoadGenerator.Roles.LaneDivider or RoadGenerator.Roles.BikeCenter;

    /// <summary>
    /// Поперечные тротуары и велопереезды улицы на плане. Покрытие полосы (вне пунктира) — в <paramref name="strips"/>,
    /// невидимые торцы полосы на территории — в <paramref name="closures"/>.
    /// </summary>
    internal static void Apply(Path2 main, Street street, CrossSection cs, List<RoadGenerator.Line> lines, List<OutputCurve> output, List<Issue> warnings, List<Strip>? strips = null, MarkingStyle? marking = null, List<Path2>? closures = null, IReadOnlyList<OutputCurve>? junctionCorners = null)
    {
        // Сопряжения велопереездов с дугами узлов (переезд у конца радиуса) — те же, что укорачивают дуги в узле.
        var joins = junctionCorners is { Count: > 0 } ? JunctionJoins(main, street, cs, junctionCorners).Where(j => !j.CutOnly).ToList() : new List<ArcJoin>();
        // Полосы улицы (для соседства: переход вплотную к велопереезду — общая кромка одна, сопряжения не залезают).
        var bands = new List<Band>();
        foreach (var e in street.Elements.Where(x => x.IsCrossStrip))
        {
            var c = e.Cross!;
            if (Frame(main, c) is { } fr && c.Length - c.Start > Tolerance.Eps)
            {
                bands.Add(new Band(e.Id, fr.Origin + (fr.Dir * c.Start), fr.Dir, c.Length - c.Start, e.Element.TotalWidth / 2, e.Attach == AttachKind.BikeCrossing));
            }
        }

        var coverage = new List<Strip>();
        foreach (var e in street.Elements.Where(x => x.IsCrossStrip))
        {
            var c = e.Cross!;
            var bike = e.Attach == AttachKind.BikeCrossing;
            var name = bike ? "Велопереезд" : "Поперечный тротуар";
            if (Frame(main, c) is not { } f || c.Length - c.Start <= Tolerance.Eps)
            {
                warnings.Add($"{name} {e.Id}: вне основной оси — не построен.");
                continue;
            }

            var index = bands.FindIndex(x => x.Id == e.Id);
            var others = bands.Where(x => x.Id != e.Id).ToList();

            var layer = bike ? OutputLayer.Bike : OutputLayer.Sidewalk;
            var role = bike ? RoadGenerator.Roles.BikeCrossing : RoadGenerator.Roles.CrossSidewalk;
            var width = e.Element.TotalWidth;
            var across = f.Dir.PerpLeft;
            var a = f.Origin + (f.Dir * c.Start);
            var b = f.Origin + (f.Dir * c.Length);
            var axis = new LineSeg(a, b);
            var sides = new[] { 1.0, -1.0 }
                .Select(k => new Path2(new Segment[] { new LineSeg(a + (across * (k * width / 2)), b + (across * (k * width / 2))) }))
                .ToArray();
            var removed = new[] { new List<(double From, double To)>(), new List<(double From, double To)>() };
            var edges = lines.Where(l => l.Role == RoadGenerator.Roles.Edge).ToList();
            var pieces = sides.Select(sd => Pieces(main, cs, c.S, sd, edges, bike).ToList()).ToArray();

            // Линии улицы, пересечённые полосой: вырез (с фасками или скруглениями у продольного элемента того же типа).
            var fittedCorners = new List<Path2>();
            var drawnJoins = new HashSet<ArcJoin>();
            var crossCuts = new List<(RoadGenerator.Line Line, int Index)>();
            foreach (var line in edges)
            {
                var onAxis = line.Path.IntersectionParameters(axis);
                if (onAxis.Count == 0)
                {
                    continue;
                }

                var reference = onAxis[0];
                var hits = sides.Select(sd => Hits(line.Path, sd).OrderBy(h => Math.Abs(h - reference)).Cast<double?>().FirstOrDefault()).ToArray();
                var at = OffsetProfile.Project(main, line.Path.PointAt(reference), c.S).S;
                if (hits[0] is not { } h0 || hits[1] is not { } h1 || line.Run.PieceAt(at) is not { } piece || !IsCut(piece, bike))
                {
                    continue;
                }

                var (lo, hi) = (Math.Min(h0, h1), Math.Max(h0, h1));
                var size = bike ? c.Radius : c.Cut;
                if (IsJoined(piece, bike) && size > Tolerance.Eps)
                {
                    for (var k = 0; k < 2; k++)
                    {
                        // Кромка переезда со стороны узла на дуге узла: сопряжения — по дугам (JunctionJoins), не по линиям.
                        if (joins.Any(jn => jn.ElementId == e.Id && jn.Side == k && jn.OnArc))
                        {
                            continue;
                        }

                        var h = hits[k]!.Value;
                        var t = sides[k].ClosestParameter(line.Path.PointAt(h));
                        var toward = LookIn(SlotAt(main, cs, c.S, sides[k].PointAt(Math.Min(t + 0.25, sides[k].Length))), bike) == Look.Edge ? 1.0 : -1.0;
                        var away = Math.Abs(h - lo) <= Math.Abs(h - hi) ? -1.0 : 1.0;
                        if (joins.FirstOrDefault(jn => jn.ElementId == e.Id && jn.Side == k && jn.Hit.DistanceTo(line.Path.PointAt(h)) < JoinSnap) is { } join)
                        {
                            drawnJoins.Add(join);
                            // Линия улицы уходит в узел раньше конца сопряжения: оно идёт по дуге узла (JunctionJoins).
                            removed[k].Add(JoinSpan(join, sides[k], pieces[k]));
                            output.Add(new OutputCurve(join.Path, layer, RoadGenerator.Roles.CrossJoin));
                            var toEnd = line.Path.ClosestParameter(join.End);
                            (lo, hi) = (Math.Min(lo, toEnd), Math.Max(hi, toEnd));
                            continue;
                        }

                        var room = Room(pieces[k], t, toward, through: bike);
                        var fitted = Corner(sides[k], t, toward, line.Path, h, away, size, room, bike);

                        // Велопереезд: скругление не помещается (газон до проезжей части, тротуар до его края) — въезд
                        // расширяется фаской: по кромке переезда на всю ширину, по линии велодорожки — на радиус
                        // (пользователь, 2026-12-08: все пересечения велодорожки — со скруглением или фаской).
                        if (fitted is null && bike && room > Tolerance.Eps)
                        {
                            fitted = Widen(sides[k], t, toward, line.Path, h, away, size, room);
                        }

                        // Сопряжение велопереезда проходит по соседнему переходу (пользователь, 2026-12-08); упирается только
                        // в другой велопереезд. Сопряжение перехода — ни в какую соседнюю полосу.
                        var blocking = bike ? others.Where(o => o.Bike).ToList() : others;
                        bool Collides((Path2 Path, double T, double H) x) =>
                            blocking.Any(o => o.Contains(line.Path.PointAt(x.H), strict: false) || o.Contains(x.Path.PointAt(x.Path.Length / 2), strict: false));

                        // Полный размер упирается в соседа — фаска до него.
                        if ((fitted is null || Collides(fitted.Value)) && room > Tolerance.Eps
                            && GapAlong(line.Path, h, away, size, blocking) is var gap && gap >= MinGap)
                        {
                            fitted = bike
                                ? Widen(sides[k], t, toward, line.Path, h, away, gap, room)
                                : Corner(sides[k], t, toward, line.Path, h, away, Math.Min(gap, room), room, bike);
                        }

                        if (fitted is not { } corner || Collides(corner))
                        {
                            continue;
                        }

                        removed[k].Add((Math.Min(t, corner.T), Math.Max(t, corner.T)));
                        output.Add(new OutputCurve(corner.Path, layer, bike ? RoadGenerator.Roles.CrossCorner : RoadGenerator.Roles.Chamfer));
                        fittedCorners.Add(corner.Path);
                        (lo, hi) = (Math.Min(lo, corner.H), Math.Max(hi, corner.H));
                    }
                }

                crossCuts.Add((line, line.Cuts.Count));
                line.Cuts.Add((lo, hi));
            }

            // Переезд заходит на дугу узла (о нём предупреждение): его кромка со стороны узла пересекает дугу, а не линию
            // улицы — сопряжение по дуге рисуется и так (иначе кольцо тротуара узла легло бы на переезд).
            // Дуга узла чуть смещена от линии улицы: остаток кромки до границы элемента по поперечнику (сантиметры) — тоже.
            foreach (var join in joins.Where(jn => jn.ElementId == e.Id && !drawnJoins.Contains(jn)))
            {
                removed[join.Side].Add(JoinSpan(join, sides[join.Side], pieces[join.Side]));
                output.Add(new OutputCurve(join.Path, layer, RoadGenerator.Roles.CrossJoin));
            }

            // Скругление, вышедшее за следующую линию улицы (край тротуара — переезд уходит за улицу): линия — до дуги.
            foreach (var (line, at) in crossCuts)
            {
                var (lo, hi) = line.Cuts[at];
                foreach (var hit in fittedCorners.SelectMany(fc => Hits(line.Path, fc)))
                {
                    var p = line.Path.PointAt(hit);
                    if (fittedCorners.Any(fc => fc.Start.DistanceTo(p) < 1e-6 || fc.End.DistanceTo(p) < 1e-6))
                    {
                        continue;
                    }

                    (lo, hi) = (Math.Min(lo, hit), Math.Max(hi, hit));
                }

                line.Cuts[at] = (lo, hi);
            }

            // Разметка через переход прерывается (осевая велодорожки — только велопереездом: под переходом лента целая).
            foreach (var line in lines.Where(l => IsMarking(l) && (bike || l.Role != RoadGenerator.Roles.BikeCenter)))
            {
                var onAxis = line.Path.IntersectionParameters(axis);
                if (onAxis.Count == 0)
                {
                    continue;
                }

                var hits = sides.Select(sd => Hits(line.Path, sd).OrderBy(h => Math.Abs(h - onAxis[0])).Cast<double?>().FirstOrDefault()).ToArray();
                if (hits[0] is { } m0 && hits[1] is { } m1)
                {
                    line.Cuts.Add((Math.Min(m0, m1), Math.Max(m0, m1)));
                }
            }

            // Кромки полосы: до проезжей части — линии, через неё — пунктир, в своём элементе — нет.
            for (var k = 0; k < 2; k++)
            {
                var path = sides[k];
                foreach (var (from, to, look) in pieces[k])
                {
                    if (look is Look.None or Look.Yield)
                    {
                        continue;
                    }

                    foreach (var (p0, p1) in Subtract(from, to, removed[k]))
                    {
                        // Внутри соседней полосы не рисуется (сходящиеся полосы — до пересечения кромок); велопереезд
                        // лежит поверх перехода — его кромки идут насквозь. Общая кромка — один раз: у велопереезда
                        // (лента велодорожки главная), между полосами одного типа — у идущей раньше, если она её там рисует.
                        var (start, end) = (path.PointAt(p0), path.PointAt(p1));
                        var mid = path.PointAt((p0 + p1) / 2);
                        var hidden = others
                            .Where(o => o.Bike || !bike)
                            .Select(o => o.Span(start, end, strict: !SharedBy(o, bike, bands.IndexOf(o) < index, LookIn(SlotAt(main, cs, c.S, mid), o.Bike))))
                            .OfType<(double From, double To)>();
                        foreach (var (q0, q1) in Subtract(0, p1 - p0, hidden))
                        {
                            if (q1 - q0 <= 1e-3)
                            {
                                continue;
                            }

                            var part = path.Sub(p0 + q0, p0 + q1);
                            output.Add(look == Look.Dash
                                ? new OutputCurve(part, OutputLayer.Crossing, RoadGenerator.Roles.Crossing)
                                : new OutputCurve(part, layer, role));
                        }
                    }
                }
            }

            // Концы полосы, где кромки уходят на территорию и висят: невидимый торец для заливок. Перекрытые полосы
            // одного типа замыкаются как одна: торец внутри соседней не идёт, общий (полосы вровень) — у идущей
            // раньше; велопереезд поверх перехода — торец перехода до кромки велопереезда.
            foreach (var (end, first) in new[] { (a, true), (b, false) })
            {
                if (closures is null || pieces.Any(p => p.Count == 0 || (first ? p[0] : p[p.Count - 1]).Look != Look.Edge))
                {
                    continue;
                }

                var (from, to) = (end + (across * (width / 2)), end - (across * (width / 2)));
                var hidden = others
                    .Where(o => o.Bike || !bike)
                    .Select(o => o.Span(from, to, strict: o.Bike == bike && bands.IndexOf(o) > index))
                    .OfType<(double From, double To)>();
                foreach (var (u0, u1) in Subtract(0, width, hidden))
                {
                    closures.Add(new Path2(new Segment[] { new LineSeg(from + ((to - from) * (u0 / width)), from + ((to - from) * (u1 / width))) }));
                }
            }

            // Покрытие (для схем): участки оси вне пунктира.
            var axisPath = new Path2(new Segment[] { axis });
            foreach (var (from, to, look) in Pieces(main, cs, c.S, axisPath, edges, bike).Where(x => x.Look is not (Look.Dash or Look.Yield)))
            {
                var (p, q) = (axisPath.PointAt(from), axisPath.PointAt(to));
                var w = across * (width / 2);
                var contour = new Path2(new Segment[]
                {
                    new LineSeg(p + w, q + w), new LineSeg(q + w, q - w), new LineSeg(q - w, p - w), new LineSeg(p - w, p + w),
                });
                coverage.Add(new Strip(bike ? ElementType.Bike : ElementType.Sidewalk, e.Side, -1, 0, 0, contour, contour, contour));
            }

            output.AddRange(Marks(main, cs, c, axisPath, edges, bike, width, f.Dir, marking ?? MarkingStyle.Default));
        }

        // Велопереезд поверх перехода: перекрытие в заливке — его (покрытия берутся с конца).
        strips?.AddRange(coverage.Where(x => x.Type != ElementType.Bike).Concat(coverage.Where(x => x.Type == ElementType.Bike)));
    }

    /// <summary>
    /// Разметка полосы: у перехода — зебра через проезжую часть и через велодорожку (полосы вдоль улицы), у
    /// велопереезда — чёрточки по бокам через проезжую часть. Трамвайные пути, газоны, разделительные — без разметки.
    /// </summary>
    private static IEnumerable<OutputCurve> Marks(Path2 main, CrossSection cs, CrossPlacement c, Path2 axis, List<RoadGenerator.Line> edges, bool bike, double width, Vec2 dir, MarkingStyle style)
    {
        var along = main.TangentAt(Math.Min(Math.Max(c.S, 0), main.Length));
        var sin = Math.Abs(dir.Cross(along));
        if (sin <= Tolerance.Eps)
        {
            yield break;
        }

        foreach (var (from, to, look) in Pieces(main, cs, c.S, axis, edges, bike))
        {
            var type = SlotAt(main, cs, c.S, axis.PointAt((from + to) / 2))?.Type;
            var (p, q) = (axis.PointAt(from), axis.PointAt(to));
            if (bike)
            {
                if (c.Zebra && type == ElementType.Carriageway)
                {
                    foreach (var dash in Markings.BikeDashes(p, q, width, style))
                    {
                        yield return new OutputCurve(new Path2(new Segment[] { dash }), OutputLayer.Marking, RoadGenerator.Roles.BikeCrossingMark) { Width = style.BikeDashWidth };
                    }
                }

                continue;
            }

            if ((c.Zebra && type == ElementType.Carriageway) || (c.ZebraOnBike && type == ElementType.Bike && look == Look.Yield))
            {
                // Наискось — полоса короче: углы прямоугольника не выходят за кромки перехода.
                var length = (width / sin) - (style.ZebraStripe * Math.Abs(dir.Dot(along)) / sin);
                foreach (var stripe in Markings.Zebra(p, q, along, length, style))
                {
                    yield return new OutputCurve(new Path2(new Segment[] { stripe }), OutputLayer.Marking, RoadGenerator.Roles.Zebra) { Width = style.ZebraStripe };
                }
            }
        }
    }

    /// <summary>Общую кромку с соседней полосой <paramref name="other"/> рисует она (а не эта).</summary>
    private static bool SharedBy(Band other, bool bike, bool otherFirst, Look otherLook) =>
        other.Bike != bike ? other.Bike && otherLook is not (Look.None or Look.Yield) : otherFirst && otherLook is not (Look.None or Look.Yield);

    /// <summary>Полоса на плане: начало оси, направление, длина, полуширина.</summary>
    private sealed record Band(string Id, Vec2 Start, Vec2 Dir, double Length, double Half, bool Bike)
    {
        /// <summary>Точка внутри полосы (<paramref name="strict"/> — не на её кромке).</summary>
        public bool Contains(Vec2 p, bool strict)
        {
            const double Eps = 1e-3;
            var t = (p - Start).Dot(Dir);
            var n = Math.Abs((p - Start).Dot(Dir.PerpLeft));
            return t > -Eps && t < Length + Eps && (strict ? n < Half - Eps : n <= Half + Eps);
        }

        /// <summary>
        /// Участок отрезка <paramref name="from"/>–<paramref name="to"/> (от начала, м) внутри полосы:
        /// <paramref name="strict"/> — не на её контуре, иначе — с контуром.
        /// </summary>
        public (double From, double To)? Span(Vec2 from, Vec2 to, bool strict)
        {
            const double Eps = 1e-3;
            var length = from.DistanceTo(to);
            if (length <= Tolerance.Eps)
            {
                return null;
            }

            // Концы участка — точно на контуре (стыкуются с кромкой соседней полосы); строгость важна только для
            // отрезка, идущего по самому контуру (общая кромка, торцы вровень).
            var d = (to - from) * (1 / length);
            var (lo, hi) = (0.0, length);
            foreach (var (axis, min, max) in new[] { (Dir, 0.0, Length), (Dir.PerpLeft, -Half, Half) })
            {
                var (f0, f1) = ((from - Start).Dot(axis), d.Dot(axis));
                if (Math.Abs(f1) < 1e-12)
                {
                    if (strict ? f0 <= min + Eps || f0 >= max - Eps : f0 < min - Eps || f0 > max + Eps)
                    {
                        return null;
                    }

                    continue;
                }

                var (u0, u1) = ((min - f0) / f1, (max - f0) / f1);
                (lo, hi) = (Math.Max(lo, Math.Min(u0, u1)), Math.Min(hi, Math.Max(u0, u1)));
            }

            return hi - lo > Tolerance.Eps ? (lo, hi) : null;
        }
    }

    /// <summary>Участки пути между пересечениями с линиями улицы и как полоса в них рисуется.</summary>
    private static IEnumerable<(double From, double To, Look Look)> Pieces(Path2 main, CrossSection cs, double hint, Path2 path, List<RoadGenerator.Line> edges, bool bike)
    {
        var xs = new List<double> { 0, path.Length };
        foreach (var line in edges)
        {
            xs.AddRange(Hits(path, line.Path));
        }

        xs = xs.Distinct().OrderBy(x => x).ToList();
        for (var i = 1; i < xs.Count; i++)
        {
            if (xs[i] - xs[i - 1] > Tolerance.Eps)
            {
                yield return (xs[i - 1], xs[i], LookIn(SlotAt(main, cs, hint, path.PointAt((xs[i] + xs[i - 1]) / 2)), bike));
            }
        }
    }

    /// <summary>
    /// Длина участка кромки с линиями (газон) от <paramref name="t"/> в сторону <paramref name="toward"/>;
    /// <paramref name="through"/> — и дальше через следующие такие участки (тротуар, за улицей — до конца полосы или
    /// проезжей части): скругление пересекает линию между ними (пользователь, 2026-12-08).
    /// </summary>
    private static double Room(List<(double From, double To, Look Look)> pieces, double t, double toward, bool through = false)
    {
        var probe = t + (toward * 1e-3);
        var edge = pieces.Where(p => p.Look == Look.Edge).OrderBy(p => p.From).ToList();
        var i = edge.FindIndex(p => probe > p.From && probe < p.To);
        if (i < 0)
        {
            return 0;
        }

        var (from, to) = (edge[i].From, edge[i].To);
        for (var j = i + 1; through && toward > 0 && j < edge.Count && edge[j].From - to < 1e-6; j++)
        {
            to = edge[j].To;
        }

        for (var j = i - 1; through && toward < 0 && j >= 0 && from - edge[j].To < 1e-6; j--)
        {
            from = edge[j].From;
        }

        return toward > 0 ? to - t : t - from;
    }

    /// <summary>Фаска до соседнего перехода короче этого не строится, м.</summary>
    private const double MinGap = 0.1;

    /// <summary>Сколько линии улицы от <paramref name="h"/> в сторону <paramref name="away"/> (не дальше <paramref name="size"/>) свободно от соседних полос.</summary>
    private static double GapAlong(Path2 line, double h, double away, double size, List<Band> others)
    {
        bool Free(double u)
        {
            var at = h + (away * u);
            return at >= 0 && at <= line.Length && !others.Any(o => o.Contains(line.PointAt(at), strict: false));
        }

        const double step = 0.05;
        var free = 0.0;
        while (free + step <= size && Free(free + step))
        {
            free += step;
        }

        if (free + step > size && Free(size))
        {
            return size;
        }

        double lo = free, hi = Math.Min(size, free + step);
        for (var n = 0; n < 30; n++)
        {
            var mid = (lo + hi) / 2;
            (lo, hi) = Free(mid) ? (mid, hi) : (lo, mid);
        }

        return Math.Max(0, lo - 1e-3);
    }

    /// <summary>Точка пересечения кромки переезда с линией улицы и с продолжением дуги узла совпадают в пределах, м.</summary>
    private const double JoinSnap = 0.05;

    /// <summary>Расхождение дуги узла и линии улицы под переездом, заходящим на дугу, м (остаток кромки короче — убирается).</summary>
    private const double ArcSlack = 0.5;

    /// <summary>
    /// Участок кромки переезда под сопряжением по дуге узла; на дуге — с остатком кромки до границы элемента по
    /// поперечнику улицы (дуга с ним расходится на сантиметры).
    /// </summary>
    private static (double From, double To) JoinSpan(ArcJoin join, Path2 side, List<(double From, double To, Look Look)> pieces)
    {
        var t = side.ClosestParameter(join.Hit);
        if (join.OnArc
            && pieces.FirstOrDefault(x => x.From - Tolerance.Eps <= t && t <= x.To + Tolerance.Eps) is var (from, to, _)
            && (join.T > t ? t - from : to - t) < ArcSlack)
        {
            t = join.T > t ? from : to;
        }

        return (Math.Min(t, join.T), Math.Max(t, join.T));
    }

    /// <summary>Длина продолжения дуги узла по касательной в сторону улицы, м.</summary>
    private const double JoinReach = 60;

    /// <summary>
    /// Сопряжение кромки велопереезда с линией велодорожки, уходящей в узел (дуга угла <see cref="Curve"/> в списке
    /// линий узла): <see cref="End"/> — конец дуги со стороны улицы, <see cref="Cut"/> — сколько дуги от него занимает
    /// сопряжение; <see cref="Path"/> — дуга или фаска (рисует улица), <see cref="T"/> — её конец на кромке
    /// <see cref="Side"/> переезда, <see cref="Hit"/> — угол на линии улицы.
    /// </summary>
    /// <see cref="CutOnly"/> — сопряжения нет, дуга только обрезается кромкой переезда, заходящего на неё.
    internal sealed record ArcJoin(string ElementId, int Side, int Curve, Vec2 End, double Cut, Path2 Path, double T, Vec2 Hit, bool Round, bool CutOnly = false, bool OnArc = false);

    /// <summary>
    /// Сопряжения велопереездов улицы с дугами углов узла (пользователь, 2026-12-08): переезд у конца радиуса —
    /// скругление (или фаска до бордюра) идёт по дуге узла. Считается одинаково улицей (рисует сопряжение) и узлом
    /// (укорачивает дугу). Линия продолжается за конец дуги по касательной — это линия улицы у узла.
    /// </summary>
    internal static List<ArcJoin> JunctionJoins(Path2 main, Street street, CrossSection cs, IReadOnlyList<OutputCurve> curves)
    {
        var result = new List<ArcJoin>();
        foreach (var e in street.Elements.Where(x => x.IsCrossStrip && x.Attach == AttachKind.BikeCrossing))
        {
            var c = e.Cross!;
            if (Frame(main, c) is not { } f || c.Length - c.Start <= Tolerance.Eps || c.Radius <= Tolerance.Eps)
            {
                continue;
            }

            var width = e.Element.TotalWidth;
            var across = f.Dir.PerpLeft;
            var (a, b) = (f.Origin + (f.Dir * c.Start), f.Origin + (f.Dir * c.Length));
            var sides = new[] { 1.0, -1.0 }.Select(m => new Path2(new Segment[] { new LineSeg(a + (across * (m * width / 2)), b + (across * (m * width / 2))) })).ToArray();
            for (var i = 0; i < curves.Count; i++)
            {
                var curve = curves[i];
                if (curve.Role != RoadGenerator.Roles.Corner || curve.Layer is OutputLayer.Carriageway or OutputLayer.Crossing || curve.Path.Length <= Tolerance.Eps)
                {
                    continue;
                }

                // Конец дуги ближе к переезду — со стороны этой улицы; путь: касательная → конец → дуга.
                var path = curve.Path;
                if (sides.Min(sd => Distance(sd, path.End)) < sides.Min(sd => Distance(sd, path.Start)))
                {
                    path = path.Reversed();
                }

                var end = path.Start;
                var outward = path.TangentAt(0) * -1;
                var line = new Path2(new Segment[] { new LineSeg(end + (outward * JoinReach), end) }.Concat(path.Segments).ToList());

                // Ближняя к концу дуги кромка переезда (продолжение проходит и через дальнюю).
                var hits = Enumerable.Range(0, 2).SelectMany(m => Hits(line, sides[m]).Select(x => (K: m, H: x))).ToList();
                var (k, h) = hits.OrderByDescending(x => x.H).Cast<(int K, double H)?>().FirstOrDefault() ?? (-1, 0);

                // Переезд целиком на дуге узла — не здесь (заходит на неё — да: ближняя к улице кромка до начала дуги);
                // дальше радиуса от конца дуги — сопряжение помещается на линии улицы.
                if (k < 0 || hits.Min(x => x.H) > JoinReach + JoinSnap || JoinReach - h >= c.Radius)
                {
                    continue;
                }

                var side = sides[k];
                var corner = line.PointAt(h);

                // Переезд заходит на дугу: часть дуги под ним убирается, даже если сопряжения нет (край тротуара).
                var onArc = h > JoinReach + JoinSnap;
                var cutOnly = new ArcJoin(e.Id, k, i, end, h - JoinReach, side, side.ClosestParameter(corner), corner, false, CutOnly: true, OnArc: true);
                // На дуге элементы по её сторонам — из самой дуги (поперечник улицы там уже расходится с кольцом узла).
                var at = curve.Path.ClosestParameter(corner);
                ElementType? TypeAt(Vec2 q) => curve.Path.TangentAt(at).PerpLeft.Dot(q - corner) > 0 ? curve.LeftFill : curve.RightFill;
                var normal = line.TangentAt(Math.Min(h, JoinReach - 1e-3)).PerpLeft * 0.2;
                var (one, two) = onArc
                    ? (TypeAt(corner + normal), TypeAt(corner - normal))
                    : (SlotAt(main, cs, c.S, corner + normal)?.Type, SlotAt(main, cs, c.S, corner - normal)?.Type);
                if (one is null || two is null || (LookOf(one, true), LookOf(two, true)) is not ((Look.None, Look.Edge) or (Look.Edge, Look.None)))
                {
                    if (onArc)
                    {
                        result.Add(cutOnly);
                    }

                    continue;
                }

                var t = side.ClosestParameter(corner);
                var ahead = side.PointAt(Math.Min(t + 0.25, side.Length));
                var toward = LookOf(onArc ? TypeAt(ahead) : SlotAt(main, cs, c.S, ahead)?.Type, true) == Look.Edge ? 1.0 : -1.0;

                // На дуге — до соседней дуги узла по кромке переезда (кольцо узла шире или уже полосы улицы).
                var room = onArc
                    ? curves.Where((x, n) => n != i && x.Role == RoadGenerator.Roles.Corner)
                        .SelectMany(x => Hits(side, x.Path))
                        .Select(u => (u - t) * toward)
                        .Where(u => u > Tolerance.Eps)
                        .DefaultIfEmpty(0)
                        .Min()
                    : RoomAlong(main, cs, c.S, side, t, toward);
                var fitted = Corner(side, t, toward, line, h, 1, c.Radius, room, true);
                var round = fitted is not null;
                if (fitted is null && room > Tolerance.Eps)
                {
                    fitted = Widen(side, t, toward, line, h, 1, c.Radius, room);
                }

                if (fitted is { } joined && joined.H > JoinReach)
                {
                    result.Add(new ArcJoin(e.Id, k, i, end, joined.H - JoinReach, joined.Path, joined.T, corner, round, OnArc: onArc));
                }
                else if (onArc)
                {
                    result.Add(cutOnly);
                }
            }
        }

        return result;
    }

    /// <summary>Дуги углов узла, укороченные сопряжениями велопереездов улицы (<see cref="JunctionJoins"/>).</summary>
    internal static void CutJunctionCorners(List<OutputCurve> curves, IReadOnlyList<ArcJoin> joins)
    {
        foreach (var group in joins.GroupBy(j => j.Curve))
        {
            var path = curves[group.Key].Path;
            var (from, to) = (0.0, path.Length);
            foreach (var j in group)
            {
                if (path.Start.DistanceTo(j.End) <= path.End.DistanceTo(j.End))
                {
                    from = Math.Max(from, j.Cut);
                }
                else
                {
                    to = Math.Min(to, path.Length - j.Cut);
                }
            }

            curves[group.Key] = curves[group.Key] with { Path = path.Sub(from, Math.Max(from, to)) };
        }

        // Дуга целиком ушла в сопряжение — её нет.
        curves.RemoveAll(c => c.Role == RoadGenerator.Roles.Corner && c.Path.Length <= 1e-3);
    }

    private static double Distance(Path2 side, Vec2 p) => side.PointAt(side.ClosestParameter(p)).DistanceTo(p);

    /// <summary>
    /// Длина участка кромки от <paramref name="t"/> в одном элементе улицы, который полоса режет (газон, тротуар) —
    /// до следующей линии улицы; за краем улицы — нет.
    /// </summary>
    private static double RoomAlong(Path2 main, CrossSection cs, double hint, Path2 side, double t, double toward)
    {
        const double step = 0.05;
        var first = SlotAt(main, cs, hint, side.PointAt(Math.Max(0, Math.Min(side.Length, t + (toward * step)))));
        bool Inside(double at) =>
            first is not null && at >= 0 && at <= side.Length && LookIn(first, true) == Look.Edge
            && ReferenceEquals(SlotAt(main, cs, hint, side.PointAt(at)), first);

        var u = 0.0;
        while (u < 10)
        {
            if (!Inside(t + (toward * (u + step))))
            {
                break;
            }

            u += step;
        }

        // Уточнение границы делением пополам.
        double lo = u, hi = u + step;
        for (var n = 0; n < 30; n++)
        {
            var mid = (lo + hi) / 2;
            if (Inside(t + (toward * mid)))
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return lo;
    }

    /// <summary>
    /// Фаска-расширение: от кромки полосы через <paramref name="room"/> (у бордюра) до линии улицы через
    /// <paramref name="along"/> от полосы; не на линиях — <c>null</c>.
    /// </summary>
    private static (Path2 Path, double T, double H)? Widen(Path2 side, double t, double toward, Path2 line, double h, double away, double along, double room)
    {
        // По кромке переезда — не дальше, чем вдоль линии улицы.
        var (tA, hB) = (t + (toward * Math.Min(room, along)), h + (away * along));
        return tA < 0 || tA > side.Length || hB < 0 || hB > line.Length
            ? null
            : (new Path2(new Segment[] { new LineSeg(side.PointAt(tA), line.PointAt(hB)) }), tA, hB);
    }

    /// <summary>
    /// Сопряжение кромки полосы (параметр <paramref name="t"/>, в сторону газона — <paramref name="toward"/>) с линией
    /// улицы (параметр <paramref name="h"/>, от полосы — <paramref name="away"/>): фаска <paramref name="size"/> × size
    /// или дуга радиуса size. Не помещается в газон (длина <paramref name="room"/> по кромке) или в линию — <c>null</c>:
    /// остаётся прямой угол (пользователь, 2026-12-06). T, H — концы сопряжения на кромке и на линии.
    /// </summary>
    private static (Path2 Path, double T, double H)? Corner(Path2 side, double t, double toward, Path2 line, double h, double away, double size, double room, bool round)
    {
        var d1 = side.TangentAt(t) * toward;
        var d2 = line.TangentAt(h) * away;
        var cos = Math.Max(-1, Math.Min(1, d1.Dot(d2)));
        var halfTan = Math.Sqrt((1 - cos) / (1 + cos + 1e-12));
        if ((round ? size / halfTan : size) > room + Tolerance.Eps)
        {
            return null;
        }

        if (!round)
        {
            var (tA, hB) = (t + (toward * size), h + (away * size));
            return tA < 0 || tA > side.Length || hB < 0 || hB > line.Length
                ? null
                : (new Path2(new Segment[] { new LineSeg(side.PointAt(tA), line.PointAt(hB)) }), tA, hB);
        }

        var corner = line.PointAt(h);
        var reach = (size * 20) + 10;
        try
        {
            // Вторая сторона — сама линия улицы (на кривой — дуга), иначе конец скругления с неё сходит.
            var along = away > 0 ? line.Sub(h, Math.Min(line.Length, h + reach)) : line.Sub(Math.Max(0, h - reach), h).Reversed();
            Segment second = along.Segments.Count > 0 && along.Segments[0].Length > size * 2
                ? along.Segments[0]
                : new LineSeg(corner, corner + (d2 * reach));
            var bent = new Path2(new Segment[] { new LineSeg(corner + (d1 * reach), corner), second });
            if (Fillets.Round(bent, 1, size)?.Segments.OfType<ArcSeg>().FirstOrDefault() is not { } arc)
            {
                return null;
            }

            var tA = side.ClosestParameter(arc.Start);
            var hB = line.ClosestParameter(arc.End);
            var onSide = side.PointAt(tA).DistanceTo(arc.Start) <= 1e-6;
            var onLine = line.PointAt(hB).DistanceTo(arc.End) <= 1e-3;
            return onSide && onLine ? (new Path2(new Segment[] { arc }), tA, hB) : null;
        }
        catch (GeometryException)
        {
            return null;
        }
    }

    /// <summary>Слот (любой стороны), в который попадает точка; снаружи улицы — <c>null</c>.</summary>
    private static Slot? SlotAt(Path2 main, CrossSection cs, double hint, Vec2 p)
    {
        var (s, offset, _) = OffsetProfile.Project(main, p, hint);
        return cs.Left.Concat(cs.Right).Where(x => x.Width.At(s) > Tolerance.Eps)
            .FirstOrDefault(x =>
            {
                var (lo, hi) = (Math.Min(x.InnerOffset.At(s), x.OuterOffset.At(s)), Math.Max(x.InnerOffset.At(s), x.OuterOffset.At(s)));
                return offset >= lo - Tolerance.Eps && offset <= hi + Tolerance.Eps;
            });
    }

    /// <summary>Интервал [a, b] без интервалов <paramref name="removed"/>.</summary>
    private static IEnumerable<(double From, double To)> Subtract(double a, double b, IEnumerable<(double From, double To)> removed)
    {
        var pieces = new List<(double From, double To)> { (a, b) };
        foreach (var (ra, rb) in removed)
        {
            pieces = pieces.SelectMany(p => new[] { (p.From, Math.Min(p.To, ra)), (Math.Max(p.From, rb), p.To) })
                .Where(p => p.Item2 - p.Item1 > Tolerance.Eps)
                .ToList();
        }

        return pieces;
    }

    private static IEnumerable<double> Hits(Path2 path, Path2 other) =>
        other.Segments.SelectMany(path.IntersectionParameters).Distinct().OrderBy(h => h);
}
