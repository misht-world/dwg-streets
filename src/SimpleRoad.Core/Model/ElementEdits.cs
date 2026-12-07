using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;

namespace SimpleRoad.Core.Model;

/// <summary>
/// Правки элементов улицы из чертежа и палитры (SPEC v2 §3): добавление щелчками, положение оси, соседи, ширина.
/// Элемент на плане стоит на месте — переезжает только его ось.
/// </summary>
public static class ElementEdits
{
    /// <summary>
    /// Новый присоединённый элемент по щелчкам у кромки: сторона — по первой точке, положение вдоль улицы — проекции
    /// точек на основную ось. Точка не у улицы или элемент не помещается — <see cref="GeometryException"/>.
    /// </summary>
    public static (Street Street, StreetElement Element) Add(Path2 main, Street street, ElementTemplate template, Vec2 p0, Vec2? p1 = null, bool taperFirst = true, bool taperSecond = true)
    {
        if (template.Kind == AttachKind.Driveway)
        {
            return AddCross(main, street, template, p0, p1, null);
        }

        if (template.Kind is AttachKind.CrossSidewalk or AttachKind.BikeCrossing or AttachKind.Arrows)
        {
            var crossing = template.CreateCrossSidewalk(street, main, p0, p1 ?? throw new GeometryException($"{template.Name}: укажите начало и конец."));
            return (street with { Elements = street.Elements.Append(crossing).ToList() }, crossing);
        }

        var (s0, offset, _) = OffsetProfile.Project(main, p0);
        if (Math.Abs(offset) <= Tolerance.Eps)
        {
            throw new GeometryException("Точка на основной оси — непонятно, с какой стороны. Щёлкните у кромки проезжей части.");
        }

        var side = offset > 0 ? Side.Left : Side.Right;
        if (template.Kind == AttachKind.Stop)
        {
            // Остановка: карман от щелчка, площадка — на его стоянке, связанная с ним.
            var pocketTemplate = template.Pocket ?? throw new GeometryException($"{template.Name}: нет шаблона кармана.");
            var platformTemplate = template.Platform ?? throw new GeometryException($"{template.Name}: нет шаблона площадки.");
            var pocket = pocketTemplate.Create(street, side, main.Length, s0);
            var withPocket = street with { Elements = street.Elements.Append(pocket).ToList() };
            var stop = StopOf(pocket) ?? throw new GeometryException($"{template.Name}: у кармана нет стоянки.");
            var platform = platformTemplate.Create(withPocket, side, main.Length, (stop.From + stop.To) / 2) with { HostId = pocket.Id };
            return (SyncStops(withPocket with { Elements = withPocket.Elements.Append(platform).ToList() }), pocket);
        }

        double? s1 = p1 is { } p ? OffsetProfile.Project(main, p, s0).S : null;
        if (template.Kind == AttachKind.ExtraLane && s1 is { } end)
        {
            var (merged, a, b, taperA, taperB) = MergeWithSideRoads(street, side, template.Width, Math.Min(s0, end), Math.Max(s0, end), main.Length);
            var (first, second) = s0 <= end ? (taperFirst && taperA, taperSecond && taperB) : (taperFirst && taperB, taperSecond && taperA);
            var lane = template.Create(merged, side, main.Length, s0 <= end ? a : b, s0 <= end ? b : a, first, second);
            return (merged with { Elements = merged.Elements.Append(lane).ToList() }, lane);
        }

        var element = template.Create(street, side, main.Length, s0, s1);
        return (street with { Elements = street.Elements.Append(element).ToList() }, element);
    }

    /// <summary>Конец доп. полосы ближе этого к началу съезда (или за ним) — полоса упирается в боковой проезд, м.</summary>
    public const double SideRoadSnap = 5;

    /// <summary>
    /// Доп. полоса, упирающаяся в боковой проезд своей стороны (конец — на его съезде или оси, начало — на въезде):
    /// у этого конца отгона нет, полоса доходит до места, где наружная кромка съезда отходит на её ширину, и съезд
    /// начинается от кромки полосы (профиль проезда — с этой точки). Возвращает улицу с изменённым проездом, концы
    /// полосы и нужны ли отгоны у них.
    /// </summary>
    private static (Street Street, double A, double B, bool TaperA, bool TaperB) MergeWithSideRoads(Street street, Side side, double width, double a, double b, double length)
    {
        var (taperA, taperB) = (true, true);
        foreach (var road in street.Elements.Where(e => e.Side == side && e.Attach == AttachKind.SideRoad).ToList())
        {
            if (road.Profile.On(length) is not { } span)
            {
                continue;
            }

            var pts = road.Profile.Points.ToList();
            var full = pts.Max(p => p.Offset);
            if (width >= full - Tolerance.Eps)
            {
                continue;
            }

            // Конец полосы — у съезда (от начала проезда): съезд от кромки полосы.
            if (taperB && b >= span.From - SideRoadSnap && b <= span.To && a < span.From - Tolerance.Eps
                && pts.Count >= 2 && Tolerance.IsZero(pts[0].Offset) && pts[1].Offset > Tolerance.Eps)
            {
                var at = pts[0].S + ((pts[1].S - pts[0].S) * width / pts[1].Offset);
                pts[0] = new ProfilePoint(at, width);
                street = Update(street, road.Id, e => e with { Profile = new OffsetProfile(pts, e.Profile.FromStart, e.Profile.ToEnd) });
                (b, taperB) = (at, false);
                continue;
            }

            // Начало полосы — у въезда (конец проезда): полоса от кромки въезда.
            var n = pts.Count;
            if (taperA && a <= span.To + SideRoadSnap && a >= span.From && b > span.To + Tolerance.Eps
                && n >= 2 && Tolerance.IsZero(pts[n - 1].Offset) && pts[n - 2].Offset > Tolerance.Eps)
            {
                var at = pts[n - 1].S - ((pts[n - 1].S - pts[n - 2].S) * width / pts[n - 2].Offset);
                pts[n - 1] = new ProfilePoint(at, width);
                street = Update(street, road.Id, e => e with { Profile = new OffsetProfile(pts, e.Profile.FromStart, e.Profile.ToEnd) });
                (a, taperA) = (at, false);
            }
        }

        return (street, a, b, taperA, taperB);
    }

    /// <summary>Стоянка кармана — участок полной ширины профиля; нет — <c>null</c>.</summary>
    public static (double From, double To)? StopOf(StreetElement pocket)
    {
        var max = pocket.Profile.Points.Max(p => p.Offset);
        var flat = pocket.Profile.Points.Where(p => p.Offset >= max - Tolerance.Eps).Select(p => p.S).ToList();
        return flat.Count >= 2 && flat.Max() - flat.Min() > Tolerance.Eps ? (flat.Min(), flat.Max()) : null;
    }

    /// <summary>
    /// Связанные пары «карман — площадка»: площадка встаёт на стоянку своего кармана (ширина — своя); карман удалён —
    /// площадка тоже.
    /// </summary>
    public static Street SyncStops(Street street)
    {
        if (!street.Elements.Any(e => e.HostId is not null))
        {
            return street;
        }

        var byId = street.Elements.ToDictionary(e => e.Id, StringComparer.Ordinal);
        var elements = new List<StreetElement>();
        foreach (var e in street.Elements)
        {
            if (e.HostId is null)
            {
                elements.Add(e);
                continue;
            }

            if (!byId.TryGetValue(e.HostId, out var host) || host.Attach != AttachKind.Pocket)
            {
                continue; // карман удалён — площадка вместе с ним
            }

            if (StopOf(host) is not { } stop)
            {
                elements.Add(e);
                continue;
            }

            var w = e.Profile.Points.Max(p => p.Offset);
            elements.Add(e with { Side = host.Side, Profile = new OffsetProfile(new[] { new ProfilePoint(stop.From, w), new ProfilePoint(stop.To, w) }, false, false) });
        }

        return street with { Elements = elements };
    }

    /// <summary>
    /// Въезд: место — проекция <paramref name="p0"/> на основную ось (сторона — по ней же), длина — от кромки до
    /// <paramref name="p1"/> по перпендикуляру или до границы <paramref name="boundary"/> (handle, путь).
    /// </summary>
    public static (Street Street, StreetElement Element) AddCross(Path2 main, Street street, ElementTemplate template, Vec2 p0, Vec2? p1, (string Handle, Path2 Path)? boundary)
    {
        // Две точки оси (в любом порядке) — ось продлевается до кромки, угол и длина по ней.
        if (boundary is null && p1 is { } end)
        {
            var drawn = Crossings.AxisFromPoints(main, street, p0, end);
            var (es, eo, _) = OffsetProfile.Project(main, drawn.Start);
            var placed = template.CreateCross(street, eo > 0 ? Side.Left : Side.Right, es, 1, null);
            var withPlaced = street with { Elements = street.Elements.Append(placed).ToList() };
            placed = Crossings.FromAxis(main, withPlaced, placed, drawn);
            return (street with { Elements = street.Elements.Append(placed).ToList() }, placed);
        }

        var (s, offset, _) = OffsetProfile.Project(main, p0);
        if (Math.Abs(offset) <= Tolerance.Eps)
        {
            throw new GeometryException("Точка на основной оси — непонятно, с какой стороны. Щёлкните у кромки проезжей части.");
        }

        var side = offset > 0 ? Side.Left : Side.Right;
        var cs = CrossSection.Build(street, main.Length);
        if (Crossings.EdgeOffset(cs, side, s) is not { } edge)
        {
            throw new GeometryException($"{template.Name}: в этом месте нет проезжей части.");
        }

        var element = template.CreateCross(street, side, s, 0, boundary?.Handle);
        if (boundary is { } b)
        {
            var length = Crossings.LengthTo(main, street, element, b.Path)
                         ?? throw new GeometryException($"{template.Name}: ось от кромки не пересекает границу — укажите другую линию или точку конца.");
            element = element with { Cross = element.Cross! with { Length = length } };
        }
        else if (p1 is { } p)
        {
            var length = Math.Abs(OffsetProfile.Project(main, p, s).Offset) - Math.Abs(edge);
            if (length <= Tolerance.Eps)
            {
                throw new GeometryException($"{template.Name}: конец должен быть снаружи от кромки проезжей части.");
            }

            element = element with { Cross = element.Cross! with { Length = length } };
        }
        else
        {
            throw new GeometryException($"{template.Name}: укажите конец въезда или границу.");
        }

        return (street with { Elements = street.Elements.Append(element).ToList() }, element);
    }

    /// <summary>Положение оси элемента; элемент на месте (у обычного профиль сдвигается на разницу).</summary>
    public static Street SetJustification(Street street, string id, Justification justification) =>
        Update(street, id, e => Justified(e, justification));

    /// <summary>Элемент с новым положением оси; элемент на месте.</summary>
    public static StreetElement Justified(StreetElement e, Justification justification)
    {
        // Присоединённый — ось считается от кромки; поперечный — положение у середины полосы (см.
        // CrossSidewalks.AxisShift): полоса на месте, ось переезжает при построении.
        var moved = e with { Justification = justification };
        return e.IsAttached || e.IsCross ? moved : moved with { Profile = Shifted(e.Profile, moved.AxisFromCenter - e.AxisFromCenter) };
    }

    /// <summary>Соседи присоединённого элемента: сдвигать или занимать газон.</summary>
    public static Street SetNeighbors(Street street, string id, NeighborMode mode) =>
        Update(street, id, e => e.IsAttached ? e with { Neighbors = mode } : e);

    /// <summary>Въезд: закругления или срезы.</summary>
    public static Street SetCorners(Street street, string id, CornerKind corners) =>
        Update(street, id, e => e.Cross is { } c ? e with { Cross = c with { Corners = corners } } : e);

    /// <summary>Разметка перехода (велопереезда): зебра через проезжую часть и/или через велодорожку.</summary>
    public static Street SetZebra(Street street, string id, bool? zebra = null, bool? onBike = null) =>
        Update(street, id, e => e.Cross is { } c ? e with { Cross = c with { Zebra = zebra ?? c.Zebra, ZebraOnBike = onBike ?? c.ZebraOnBike } } : e);

    /// <summary>
    /// Стрелки: манёвры полосы <paramref name="side"/> / <paramref name="index"/> (номер от основной оси) вручную;
    /// <c>null</c> — снова автоматически.
    /// </summary>
    public static Street SetManeuver(Street street, string id, Side side, int index, Maneuver? kinds) =>
        Update(street, id, e =>
        {
            if (e.Attach != AttachKind.Arrows || e.Cross is not { } c)
            {
                return e;
            }

            var rest = c.Maneuvers.Where(m => m.Side != side || m.Index != index);
            var list = kinds is { } k ? rest.Append(new LaneManeuver(side, index, k)) : rest;
            return e with { Cross = c with { Maneuvers = list.OrderBy(m => m.Side).ThenBy(m => m.Index).ToList() } };
        });

    /// <summary>Въезд больше не дотягивается до границы: длина остаётся последней.</summary>
    public static Street ClearBoundary(Street street, string id) =>
        Update(street, id, e => e.Cross is { } c ? e with { Cross = c with { Boundary = null } } : e);

    /// <summary>Ширина элемента <paramref name="id"/> (см. <see cref="Resized"/>).</summary>
    public static Street SetWidth(Street street, string id, double width) => Update(street, id, e => Resized(e, width));

    /// <summary>
    /// Элемент новой ширины. Присоединённый — профиль ширины масштабируется (отгоны те же); у бокового проезда
    /// ширина — проезжей части, островок прежний. Обычный — центр на месте.
    /// </summary>
    public static StreetElement Resized(StreetElement e, double width)
    {
        if (width <= Tolerance.Eps)
        {
            throw new GeometryException("Ширина должна быть больше 0.");
        }

        if (e.IsAttached)
        {
            var old = e.Profile.Points.Max(p => p.Offset);
            var island = e.Attach == AttachKind.SideRoad ? Math.Max(0, old - e.Element.TotalWidth) : 0;
            var k = old > Tolerance.Eps ? (width + island) / old : 1;
            var profile = new OffsetProfile(e.Profile.Points.Select(p => p with { Offset = p.Offset * k }).ToList(), e.Profile.FromStart, e.Profile.ToEnd);
            return e with { Profile = profile, Element = WithWidth(e.Element, width) };
        }

        var resized = e with { Element = WithWidth(e.Element, width) };
        return resized with { Profile = Shifted(e.Profile, resized.AxisFromCenter - e.AxisFromCenter) };
    }

    /// <summary>Ширина элемента для правки: у присоединённого — полная ширина по профилю, у бокового проезда — проезжей части.</summary>
    public static double WidthOf(StreetElement e) =>
        e.IsAttached && e.Attach != AttachKind.SideRoad ? e.Profile.Points.Max(p => p.Offset) : e.Element.TotalWidth;

    private static TemplateElement WithWidth(TemplateElement element, double width)
    {
        if (element.Type != ElementType.Carriageway)
        {
            return element with { Width = width };
        }

        if (element.Lanes.Count != 1)
        {
            throw new GeometryException("Ширину проезжей части из нескольких полос меняйте в поперечнике.");
        }

        return element with { Lanes = new[] { element.Lanes[0] with { Width = width } } };
    }

    private static OffsetProfile Shifted(OffsetProfile profile, double delta) =>
        Math.Abs(delta) <= Tolerance.Eps
            ? profile
            : new OffsetProfile(profile.Points.Select(p => p with { Offset = p.Offset + delta }).ToList(), profile.FromStart, profile.ToEnd);

    private static Street Update(Street street, string id, Func<StreetElement, StreetElement> change)
    {
        if (street.Elements.All(e => e.Id != id))
        {
            throw new GeometryException($"Элемент {id} не найден в улице.");
        }

        return street with { Elements = street.Elements.Select(e => e.Id == id ? change(e) : e).ToList() };
    }
}
