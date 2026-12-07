using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

/// <summary>
/// Вспомогательные оси элементов: построение по профилю на основной оси и обратная проекция отредактированной оси
/// в профиль (SPEC v2 §3.1). Смещение профиля — от основной кромки проезжей части своей стороны, наружу — плюс.
/// </summary>
public static class ElementAxes
{
    /// <summary>Знаковое смещение основной кромки стороны от основной оси.</summary>
    public static double SignedEdge(Street street, Side side) =>
        (side == Side.Left ? 1 : -1) * StreetTemplates.EdgeOf(street.Template, side);

    /// <summary>
    /// Ось элемента на плане; <c>null</c> — элемент за пределами основной оси. Изломы с радиусом в профиле
    /// скругляются дугой (FILLET пользователя); не помещается — излом остаётся, предупреждение в <paramref name="warnings"/>.
    /// </summary>
    public static Path2? Build(Path2 main, Street street, StreetElement element, ICollection<string>? warnings = null) =>
        element.IsCross ? Crossings.Axis(main, street, element) : BuildRounded(main, street, element, warnings, null);

    /// <summary>Ось элемента; дуги скруглений (участки основной оси под ними) — в <paramref name="arcs"/>.</summary>
    private static Path2? BuildRounded(Path2 main, Street street, StreetElement element, ICollection<string>? warnings, ICollection<(double From, double To)>? arcs)
    {
        if (element.Profile.On(main.Length) is not { } span)
        {
            return null;
        }

        var sign = element.Side == Side.Left ? 1.0 : -1.0;
        var signed = (FromEdge(street, element, span, main.Length) * sign) + PiecewiseLinear.Constant(SignedEdge(street, element.Side));
        var path = VariableOffset.Build(main, signed, span.From, span.To);
        if (path is null || !CanRound(element))
        {
            return path;
        }

        foreach (var p in element.Profile.Points.Where(p => p.Radius > Tolerance.Eps && p.S > span.From + Tolerance.Eps && p.S < span.To - Tolerance.Eps))
        {
            var corner = main.PointAt(p.S) + (main.TangentAt(p.S).PerpLeft * signed.At(p.S));
            var joint = Fillets.JointAt(path, corner, CornerTolerance);
            if (joint > 0 && Fillets.Round(path, joint, p.Radius) is { } rounded)
            {
                path = rounded;
                var arc = path.Segments[joint];
                arcs?.Add((OffsetProfile.Project(main, arc.Start, p.S).S, OffsetProfile.Project(main, arc.End, p.S).S));
            }
            else
            {
                warnings?.Add(FormattableString.Invariant($"Радиус {p.Radius:0.#} м на оси элемента {element.Id} около {p.S:0} м не помещается — излом без дуги."));
            }
        }

        return path;
    }

    /// <summary>Допуск поиска вершины излома на оси элемента, м.</summary>
    private const double CornerTolerance = 0.05;

    /// <summary>Скругление оси возможно: у присоединённого элемента ось по внутренней кромке не задаёт ширину.</summary>
    private static bool CanRound(StreetElement e) => !e.IsCross && (!e.IsAttached || e.OutwardFraction > 0);

    private static OffsetProfile WithoutRadii(OffsetProfile p) =>
        p.Points.All(x => x.Radius <= 0) ? p : new OffsetProfile(p.Points.Select(x => x with { Radius = 0 }), p.FromStart, p.ToEnd);

    /// <summary>
    /// Улица для построения плана: профили элементов со скруглёнными осями заменены выборками по дугам (шаг
    /// <see cref="OffsetProfile.SampleStep"/>), чтобы кромки и соседи шли по дуге. Участки основной оси под дугами — в
    /// <paramref name="arcs"/> (там не действует правило скругления шаблона).
    /// </summary>
    public static Street Rounded(Path2 main, Street street, ICollection<string> warnings, ICollection<(double From, double To)>? arcs = null)
    {
        var result = street;
        foreach (var e in street.Elements.Where(e => CanRound(e) && e.Profile.Points.Any(p => p.Radius > Tolerance.Eps)))
        {
            var found = new List<(double From, double To)>();
            if (BuildRounded(main, street, e, warnings, found) is not { } path || found.Count == 0)
            {
                continue;
            }

            foreach (var a in found)
            {
                arcs?.Add((Math.Min(a.From, a.To), Math.Max(a.From, a.To)));
            }

            try
            {
                var dense = ProfileOf(main, street, e, path, DenseTolerance);
                result = WithProfile(result, e.Id, new OffsetProfile(dense.Points, e.Profile.FromStart, e.Profile.ToEnd));
            }
            catch (GeometryException)
            {
                // Ось не легла на основную — план строится по профилю без дуг.
            }
        }

        return result;
    }

    /// <summary>Допуск упрощения выборок по дуге скругления, м: точки дуги сохраняются.</summary>
    private const double DenseTolerance = 1e-4;

    /// <summary>
    /// Смещение оси от основной кромки наружу: обычный элемент — профиль плюс сдвиг от доп. полос; присоединённый —
    /// ширина нижележащих присоединённых плюс доля своей ширины (<see cref="StreetElement.OutwardFraction"/>).
    /// </summary>
    private static PiecewiseLinear FromEdge(Street street, StreetElement element, ProfileSpan span, double length) =>
        element.IsIsland
            ? Attached.IslandBase(street, element, length) + (span.Offset * element.OutwardFraction)
            : element.Attach == AttachKind.SideRoad
            ? PiecewiseLinear.Parallel(Attached.Below(street, element, length) + Attached.Island(street, element.Side, length) + span.Offset, PiecewiseLinear.Constant(element.AxisShift))
            : element.IsAttached
            ? Attached.Below(street, element, length) + Attached.Island(street, element.Side, length) + (span.Offset * element.OutwardFraction) + PiecewiseLinear.Constant(element.AxisShift)
            : OverBase(Attached.Shift(street, element.Side, length), span.Offset, Nominal(street, element));

    /// <summary>
    /// Смещение оси обычного элемента: параллель сдвинутой основы <paramref name="base"/> на номинальное смещение
    /// элемента (на отходе и отгибе ширины и промежутки поперёк те же) плюс отклонение профиля от номинала по нормали
    /// к основной оси — так ось, отредактированная на чертеже, переходит в профиль и обратно точно, без лишних точек.
    /// </summary>
    public static PiecewiseLinear OverBase(PiecewiseLinear @base, PiecewiseLinear offset, double nominal) =>
        PiecewiseLinear.Parallel(@base, PiecewiseLinear.Constant(nominal)) + offset - PiecewiseLinear.Constant(nominal);

    /// <summary>Номинальное смещение оси обычного элемента (см. <see cref="StreetTemplates.NominalOffsets"/>).</summary>
    private static double Nominal(Street street, StreetElement element) =>
        StreetTemplates.NominalOffsets(street).TryGetValue(element.Id, out var v) ? v : element.Profile.Points[0].Offset;

    /// <summary>Оси всех элементов улицы (id элемента → путь).</summary>
    public static IReadOnlyDictionary<string, Path2> BuildAll(Path2 main, Street street)
    {
        var result = new Dictionary<string, Path2>(StringComparer.Ordinal);
        foreach (var e in street.Elements)
        {
            if (Build(main, street, e) is { } path)
            {
                result[e.Id] = path;
            }
        }

        return result;
    }

    /// <summary>
    /// Профиль элемента по его оси <paramref name="drawn"/>, отредактированной на чертеже. Дуги, которых нет в оси
    /// по профилю (FILLET пользователя), становятся изломом с радиусом. Вырожденная ось — <see cref="GeometryException"/>.
    /// </summary>
    public static OffsetProfile ProfileFrom(Path2 main, Street street, StreetElement element, Path2 drawn)
    {
        if (!CanRound(element))
        {
            return ProfileOf(main, street, element, drawn, OffsetProfile.SimplifyTolerance);
        }

        var reference = BuildRounded(main, street, element with { Profile = WithoutRadii(element.Profile) }, null, null);
        var (sharp, fillets) = Unfilleted(main, drawn, reference);
        var profile = ProfileOf(main, street, element, sharp, OffsetProfile.SimplifyTolerance);
        if (fillets.Count == 0)
        {
            return profile;
        }

        var points = profile.Points.ToList();
        foreach (var (corner, radius) in fillets)
        {
            var s = OffsetProfile.Project(main, corner).S;
            var k = Enumerable.Range(1, Math.Max(0, points.Count - 2)).OrderBy(i => Math.Abs(points[i].S - s)).Cast<int?>().FirstOrDefault();
            if (k is { } i && Math.Abs(points[i].S - s) <= CornerTolerance)
            {
                points[i] = points[i] with { Radius = radius };
            }
        }

        return new OffsetProfile(points, profile.FromStart, profile.ToEnd);
    }

    /// <summary>
    /// Ось без скруглений пользователя: дуга, не концентричная основной оси и не совпадающая с дугой оси по профилю
    /// (<paramref name="reference"/>), заменяется двумя отрезками до точки пересечения касательных. Возвращает
    /// найденные изломы с радиусами.
    /// </summary>
    internal static (Path2 Sharp, List<(Vec2 Corner, double Radius)> Fillets) Unfilleted(Path2 main, Path2 drawn, Path2? reference)
    {
        var known = main.Segments.OfType<ArcSeg>().Select(a => (a.Center, Radius: -1.0))
            .Concat((reference?.Segments ?? Array.Empty<Segment>()).OfType<ArcSeg>().Select(a => (a.Center, a.Radius)))
            .ToList();
        var fillets = new List<(Vec2 Corner, double Radius)>();
        var segments = new List<Segment>();
        for (var i = 0; i < drawn.Segments.Count; i++)
        {
            var seg = drawn.Segments[i];
            if (seg is not ArcSeg arc || i == 0 || i == drawn.Segments.Count - 1 || Math.Abs(arc.Sweep) >= Math.PI - 1e-3
                || known.Any(k => k.Center.DistanceTo(arc.Center) <= ConcentricTolerance && (k.Radius < 0 || Math.Abs(k.Radius - arc.Radius) <= ConcentricTolerance)))
            {
                segments.Add(seg);
                continue;
            }

            // Пересечение касательных в концах дуги.
            var t1 = arc.StartTangent;
            var t2 = arc.EndTangent;
            var denominator = t1.Cross(t2);
            if (Math.Abs(denominator) < 1e-9)
            {
                segments.Add(seg);
                continue;
            }

            var along = (arc.End - arc.Start).Cross(t2) / denominator;
            var corner = arc.Start + (t1 * along);
            segments.Add(new LineSeg(arc.Start, corner));
            segments.Add(new LineSeg(corner, arc.End));
            fillets.Add((corner, arc.Radius));
        }

        return (fillets.Count == 0 ? drawn : new Path2(segments), fillets);
    }

    /// <summary>Центры (и радиусы) дуг считаются совпадающими в пределах, м.</summary>
    private const double ConcentricTolerance = 1e-3;

    /// <summary>Профиль по оси без поиска скруглений; <paramref name="tolerance"/> — допуск упрощения на чертеже.</summary>
    private static OffsetProfile ProfileOf(Path2 main, Street street, StreetElement element, Path2 drawn, double tolerance)
    {
        var sign = element.Side == Side.Left ? 1.0 : -1.0;
        var edge = SignedEdge(street, element.Side);
        var length = main.Length;
        var samples = OffsetProfile.Sample(main, drawn);
        if (!element.IsAttached)
        {
            // Обратное к построению по профилю (OverBase): отклонение от номинальной оси со сдвигом соседей. В изломах
            // сдвига — тоже точки, чтобы профиль повторял нарисованную ось точно.
            var nominal = Nominal(street, element);
            var over = OverBase(Attached.Shift(street, element.Side, length), PiecewiseLinear.Constant(nominal), nominal);
            return OffsetProfile.FromSamples(
                WithBreaks(samples, over).Select(p => new ProfilePoint(p.S, ((p.Offset - edge) * sign) - over.At(p.S) + nominal)),
                length,
                tolerance);
        }

        if (element.Attach is AttachKind.Platform or AttachKind.TramPlatform)
        {
            // Площадка и платформа — постоянной ширины, она задаётся в палитре: правка оси меняет только место и длину
            // (иначе на отгоне кармана или от неточной ручки ширина пересчитывалась по смещению оси — замечание 5).
            return Stretched(element.Profile, length, samples.Min(p => p.S), samples.Max(p => p.S));
        }

        var below = element.IsIsland
            ? Attached.IslandBase(street, element, length)
            : Attached.Below(street, element, length) + Attached.Island(street, element.Side, length);
        if (element.Attach == AttachKind.SideRoad)
        {
            // Ось проезда — параллель внешней кромки внутрь на половину ширины: кромка — параллель оси наружу.
            var axis = new PiecewiseLinear(samples.Select(p => (p.S, ((p.Offset - edge) * sign) - below.At(p.S))));
            var outer = PiecewiseLinear.Parallel(axis, PiecewiseLinear.Constant(-element.AxisShift));
            var at = samples.Select(p => p.S).Concat(outer.BreaksWithin(samples[0].S, samples[samples.Count - 1].S)).OrderBy(x => x);
            return OffsetProfile.FromSamples(at.Select(x => new ProfilePoint(x, Math.Max(0, outer.At(x)))), length, tolerance);
        }

        var f = element.OutwardFraction;
        if (f > 0)
        {
            // Погрешность на чертеже — та же, что у обычных осей: в ширине она делится на долю f.
            return OffsetProfile.FromSamples(
                samples.Select(p => new ProfilePoint(p.S, Math.Max(0, (((p.Offset - edge) * sign) - below.At(p.S) - element.AxisShift) / f))),
                length,
                tolerance / f);
        }

        // Ось по внутренней кромке лежит на кромке проезжей части: ширину по ней не узнать. Берутся только концы оси —
        // профиль сдвигается и растягивается между ними, длины отгонов сохраняются.
        return Stretched(element.Profile, length, samples.Min(p => p.S), samples.Max(p => p.S));
    }

    /// <summary>Выборки оси плюс точки в изломах <paramref name="f"/> внутри них (смещение — по соседним выборкам).</summary>
    private static List<ProfilePoint> WithBreaks(List<ProfilePoint> samples, PiecewiseLinear f)
    {
        var sorted = samples.OrderBy(p => p.S).ToList();
        var result = new List<ProfilePoint>(sorted);
        foreach (var x in f.BreaksWithin(sorted[0].S, sorted[sorted.Count - 1].S))
        {
            var i = sorted.FindIndex(p => p.S > x);
            if (i <= 0 || sorted[i].S - sorted[i - 1].S <= Tolerance.Eps)
            {
                continue;
            }

            var (a, b) = (sorted[i - 1], sorted[i]);
            result.Add(new ProfilePoint(x, a.Offset + ((b.Offset - a.Offset) * (x - a.S) / (b.S - a.S))));
        }

        return result;
    }

    /// <summary>
    /// Профиль присоединённого элемента с новыми концами [<paramref name="from"/>, <paramref name="to"/>]: отгоны у концов
    /// сохраняют длину, средний участок растягивается.
    /// </summary>
    public static OffsetProfile Stretched(OffsetProfile profile, double length, double from, double to)
    {
        var old = profile.On(length) ?? throw new GeometryException("Элемент за пределами основной оси.");
        var pts = profile.Points.Select(p => p with { S = Math.Min(Math.Max(p.S, old.From), old.To) }).ToList();
        pts[0] = pts[0] with { S = old.From };
        pts[pts.Count - 1] = pts[pts.Count - 1] with { S = old.To };
        if (to - from <= Tolerance.Eps)
        {
            throw new GeometryException("Ось элемента вырождена.");
        }

        // Первый и последний отгоны (до первой и после последней точки полной ширины) — на месте у своих концов.
        var max = pts.Max(p => p.Offset);
        var firstFull = pts.FindIndex(p => p.Offset >= max - Tolerance.Eps);
        var lastFull = pts.FindLastIndex(p => p.Offset >= max - Tolerance.Eps);
        var result = new List<ProfilePoint>();
        for (var i = 0; i < pts.Count; i++)
        {
            var s = i <= firstFull ? from + (pts[i].S - old.From)
                : i >= lastFull ? to - (old.To - pts[i].S)
                : from + ((pts[i].S - old.From) * (to - from) / (old.To - old.From));
            result.Add(pts[i] with { S = Math.Min(Math.Max(s, from), to) });
        }

        var anchoredStart = profile.FromStart && from <= OffsetProfile.EndSnap;
        var anchoredEnd = profile.ToEnd && to >= length - OffsetProfile.EndSnap;
        return new OffsetProfile(result, anchoredStart, anchoredEnd);
    }

    /// <summary>Улица с новым профилем элемента <paramref name="id"/>.</summary>
    public static Street WithProfile(Street street, string id, OffsetProfile profile) =>
        street with { Elements = street.Elements.Select(e => e.Id == id ? e with { Profile = profile } : e).ToList() };

    /// <summary>
    /// Улица после правки осей элементов на чертеже: id элемента → ось. Ось, которую нельзя спроецировать
    /// на основную, не меняет профиль — в <paramref name="warnings"/> сообщение.
    /// </summary>
    public static Street ApplyEdits(Path2 main, Street street, IReadOnlyDictionary<string, Path2> drawn, ICollection<string> warnings)
    {
        var result = street;
        foreach (var e in street.Elements)
        {
            if (!drawn.TryGetValue(e.Id, out var path))
            {
                continue;
            }

            try
            {
                if (e.IsCross)
                {
                    result = result with { Elements = result.Elements.Select(x => x.Id == e.Id ? Crossings.FromAxis(main, street, e, path) : x).ToList() };
                    continue;
                }

                // Ось та же по форме (добавлена точка на прямой, сдвиг в пределах допуска) — профиль прежний.
                var profile = ProfileFrom(main, street, e, path);
                if (OffsetProfile.Equivalent(e.Profile, profile, main.Length))
                {
                    continue;
                }

                // Площадку остановки двигали или тянули сами по себе — стоянка кармана под ней следует за ней.
                result = e.HostId is { } pocket && !drawn.ContainsKey(pocket)
                    ? StopUnder(WithProfile(result, e.Id, profile), pocket, profile, main.Length)
                    : WithProfile(result, e.Id, profile);
            }
            catch (GeometryException ex)
            {
                warnings.Add($"ось элемента {e.Id} не легла на основную ось ({ex.Message}) — элемент не изменён");
            }
        }

        return ElementEdits.SyncStops(result);
    }

    /// <summary>
    /// Карман <paramref name="pocketId"/> со стоянкой там, где площадка с профилем <paramref name="platform"/>: заезд
    /// и выезд прежней длины. Не помещается на улице — <see cref="GeometryException"/>.
    /// </summary>
    private static Street StopUnder(Street street, string pocketId, OffsetProfile platform, double length)
    {
        if (street.Elements.FirstOrDefault(x => x.Id == pocketId) is not { } pocket || ElementEdits.StopOf(pocket) is not { } stop
            || pocket.Profile.On(length) is not { } span || platform.On(length) is not { } place)
        {
            return street;
        }

        var (from, to) = (span.From + place.From - stop.From, span.To + place.To - stop.To);
        if (from < -Tolerance.Eps || to > length + Tolerance.Eps)
        {
            throw new GeometryException("остановка с заездом и выездом не помещается до конца улицы");
        }

        return WithProfile(street, pocketId, Stretched(pocket.Profile, length, Math.Max(0, from), Math.Min(length, to)));
    }

    /// <summary>Ось на чертеже считается совпадающей с осью по профилю в пределах, м.</summary>
    public const double AxisMatch = 0.01;

    /// <summary>
    /// Ось на чертеже <paramref name="drawn"/> совпадает по форме с осью по профилю <paramref name="built"/>: те же
    /// концы, все вершины и середины кусков каждой — не дальше <paramref name="tolerance"/> от другой. Тогда ось на
    /// чертеже не перерисовывается: остаются точки пользователя (в том числе на прямой), новые не появляются.
    /// </summary>
    public static bool Matches(Path2 drawn, Path2 built, double tolerance = AxisMatch)
    {
        if (drawn.Start.DistanceTo(built.Start) > tolerance || drawn.End.DistanceTo(built.End) > tolerance)
        {
            return false;
        }

        static IEnumerable<Vec2> Probes(Path2 p) => p.Segments.SelectMany(s => new[] { s.Start, s.PointAt(s.Length / 4), s.PointAt(s.Length / 2), s.PointAt(3 * s.Length / 4), s.End });
        static bool Near(Path2 path, Vec2 q, double tol) => path.PointAt(path.ClosestParameter(q)).DistanceTo(q) <= tol;
        return Probes(drawn).All(q => Near(built, q, tolerance)) && Probes(built).All(q => Near(drawn, q, tolerance));
    }

    /// <summary>Улица без элементов <paramref name="ids"/>.</summary>
    public static Street Without(Street street, ICollection<string> ids) =>
        ElementEdits.SyncStops(street with { Elements = street.Elements.Where(e => !ids.Contains(e.Id)).ToList() });

    /// <summary>Элементы без связи с осями на чертеже (копия улицы получает свои оси).</summary>
    public static Street Unlinked(Street street) =>
        street with { Elements = street.Elements.Select(e => e with { AxisHandle = null }).ToList() };
}
