using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Serialization;

namespace SimpleRoad.Core.Model;

/// <summary>
/// Шаблон присоединённого элемента (data/elements/*.json, SPEC v2 §6): ширина, отгоны, соседи, положение оси.
/// <see cref="Length"/> — длина полной ширины (карман); у доп. полосы она задаётся щелчками.
/// </summary>
public sealed record ElementTemplate(
    string Id,
    string Name,
    AttachKind Kind,
    double Width,
    double TaperIn,
    double TaperOut,
    double? Length,
    NeighborMode Neighbors,
    Justification Justification)
{
    /// <summary>Щелчок ближе этого к концу основной оси — элемент идёт до конца без отгона, м.</summary>
    public const double EndClickSnap = 1.0;

    /// <summary>
    /// Длина перехода внешних элементов при огибании, м, если в шаблоне не задана. ⚠ Предложено, не проверено
    /// (в data/elements/stop_platform.json — "verified": false).
    /// </summary>
    public const double DefaultBendLength = 15;

    /// <summary>Длина перехода внешних элементов при огибании (<see cref="NeighborMode.Wrap"/>), м.</summary>
    public double BendLength { get; init; } = DefaultBendLength;

    /// <summary>Боковой проезд: ширина островка между основной проезжей частью и проездом, м.</summary>
    public double Island { get; init; }

    /// <summary>Боковой проезд: угол отворота (съезд / въезд) к направлению движения, градусы (145° — отклонение 35°).</summary>
    public double TurnoutAngle { get; init; } = 180;

    /// <summary>Длина съезда (въезда) вдоль кромки: от кромки до полной ширины островка и проезда под углом отворота, м.</summary>
    public double RampLength => (Width + Island) / Math.Tan((180 - TurnoutAngle) * Math.PI / 180);

    /// <summary>Въезд: угол оси к направлению основной оси, градусы (90 — перпендикулярно кромке).</summary>
    public double Angle { get; init; } = 90;

    /// <summary>Въезд: закругления или срезы.</summary>
    public CornerKind Corners { get; init; } = CornerKind.Radius;

    /// <summary>Въезд: радиус закруглений, м.</summary>
    public double CornerRadius { get; init; }

    /// <summary>Въезд: срез вдоль кромки и вдоль оси, м.</summary>
    public double Cut { get; init; }

    /// <summary>Доп. полоса: назначение (выделенная полоса ОТ — плитка «Полоса ОТ»).</summary>
    public LaneUsage Usage { get; init; } = LaneUsage.General;

    /// <summary>Остановка: id шаблонов кармана и площадки (data/elements).</summary>
    public string? PocketId { get; init; }

    /// <summary>Остановка: id шаблона площадки.</summary>
    public string? PlatformId { get; init; }

    /// <summary>Остановка: шаблон кармана (подставляется при загрузке по <see cref="PocketId"/>).</summary>
    public ElementTemplate? Pocket { get; init; }

    /// <summary>Остановка: шаблон площадки (по <see cref="PlatformId"/>).</summary>
    public ElementTemplate? Platform { get; init; }

    public static ElementTemplate Parse(string json)
    {
        var o = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("Шаблон элемента: ожидается объект.");
        var kind = ModelJson.ParseEnum<AttachKind>(o.String("kind"), "kind");
        if (kind == AttachKind.Stop)
        {
            // Остановка — только ссылки на шаблоны кармана и площадки.
            return new ElementTemplate(o.String("id"), o.OptString("name") ?? o.String("id"), kind, 0, 0, 0, null, NeighborMode.Displace, Justification.Center)
            {
                PocketId = o.OptString("pocket") ?? throw new JsonException($"Шаблон {o.String("id")}: нужен id шаблона кармана (pocket)."),
                PlatformId = o.OptString("platform") ?? throw new JsonException($"Шаблон {o.String("id")}: нужен id шаблона площадки (platform)."),
            };
        }

        var t = new ElementTemplate(
            o.String("id"),
            o.OptString("name") ?? o.String("id"),
            kind,
            kind == AttachKind.Arrows ? o.OptNumber("width", 1) : o.Number("width"),
            o.OptNumber("taperIn", 0),
            o.OptNumber("taperOut", 0),
            o.Has("length") ? o.Number("length") : null,
            ModelJson.ParseEnum<NeighborMode>(o.OptString("neighbors") ?? "Displace", "neighbors"),
            ModelJson.ParseEnum<Justification>(o.OptString("justification") ?? "Center", "justification"))
        {
            BendLength = o.OptNumber("bendLength", DefaultBendLength),
            Island = o.OptNumber("island", 0),
            TurnoutAngle = o.OptNumber("turnoutAngle", 180),
            Angle = o.OptNumber("angle", 90),
            Corners = ModelJson.ParseEnum<CornerKind>(o.OptString("corners") ?? "Radius", "corners"),
            CornerRadius = o.OptNumber("radius", 0),
            Cut = o.OptNumber("cut", o.OptNumber("chamfer", 0)),
            Usage = ModelJson.ParseEnum<LaneUsage>(o.OptString("usage") ?? "General", "usage"),
        };
        if (t.Kind == AttachKind.Driveway && (t.Angle < 15 || t.Angle > 165 || t.CornerRadius < 0 || t.Cut < 0))
        {
            throw new JsonException($"Шаблон элемента {t.Id}: угол въезда — от 15 до 165°, радиус и срез ≥ 0.");
        }

        if (t.Kind is AttachKind.CrossSidewalk or AttachKind.BikeCrossing && (t.CornerRadius < 0 || t.Cut < 0))
        {
            throw new JsonException($"Шаблон элемента {t.Id}: радиус и фаска ≥ 0.");
        }

        if (t.Kind == AttachKind.SideRoad && (t.Island < 0 || t.TurnoutAngle <= 90 || t.TurnoutAngle >= 180))
        {
            throw new JsonException($"Шаблон элемента {t.Id}: островок ≥ 0, угол отворота (turnoutAngle) — от 90 до 180°.");
        }
        if (t.Width <= 0 || t.TaperIn < 0 || t.TaperOut < 0 || t.Length is <= 0)
        {
            throw new JsonException($"Шаблон элемента {t.Id}: ширина и длины должны быть больше 0.");
        }

        if (t.Kind is AttachKind.Pocket or AttachKind.Platform or AttachKind.TramPlatform && t.Length is null)
        {
            throw new JsonException($"Шаблон элемента {t.Id}: нужна длина (length).");
        }

        if (t.BendLength < 0)
        {
            throw new JsonException($"Шаблон элемента {t.Id}: длина перехода (bendLength) не может быть меньше 0.");
        }

        return t;
    }

    /// <summary>Шаблоны из папок по порядку (более поздний с тем же id заменяет прежний); ошибки — в <paramref name="errors"/>.</summary>
    public static IReadOnlyList<ElementTemplate> Load(ICollection<string> errors, params string[] directories)
    {
        var result = new Dictionary<string, ElementTemplate>(StringComparer.Ordinal);
        foreach (var dir in directories.Where(Directory.Exists))
        {
            foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var t = Parse(File.ReadAllText(file));
                    result[t.Id] = t;
                }
                catch (JsonException ex)
                {
                    errors.Add($"{file}: {ex.Message}");
                }
            }
        }

        // Остановки: ссылки на карман и площадку.
        foreach (var stop in result.Values.Where(t => t.Kind == AttachKind.Stop).ToList())
        {
            var pocket = result.TryGetValue(stop.PocketId!, out var p) && p.Kind == AttachKind.Pocket ? p : null;
            var platform = result.TryGetValue(stop.PlatformId!, out var q) && q.Kind == AttachKind.Platform ? q : null;
            if (pocket is null || platform is null)
            {
                errors.Add($"Шаблон {stop.Id}: нет шаблона кармана «{stop.PocketId}» или площадки «{stop.PlatformId}».");
                result.Remove(stop.Id);
                continue;
            }

            result[stop.Id] = stop with { Pocket = pocket, Platform = platform };
        }

        return result.Values.OrderBy(t => t.Kind).ThenBy(t => t.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>
    /// Почему элемент нельзя добавить на улицу <paramref name="street"/>; <c>null</c> — можно. Платформе трамвая нужно
    /// трамвайное полотно у оси (в основной части), элементам у кромки и стрелкам — проезжая часть; поперечные
    /// элементы ставятся на любую улицу (палитра, docs/palette-plan.md, П2).
    /// </summary>
    public string? CannotAddReason(Street street)
    {
        bool Has(ElementType type) => new[] { Side.Left, Side.Right }.Any(side => StreetTemplates.CoreOf(street.Template, side).Any(e => e.Type == type));
        return Kind switch
        {
            AttachKind.TramPlatform when !Has(ElementType.TramBed) => "На улице нет трамвайного полотна у оси — платформа встаёт между полотном и проезжей частью.",
            AttachKind.CrossSidewalk or AttachKind.BikeCrossing or AttachKind.Driveway or AttachKind.TramPlatform => null,
            _ when !Has(ElementType.Carriageway) => "На улице нет проезжей части.",
            _ => null,
        };
    }

    /// <summary>
    /// Новый элемент улицы. Доп. полоса — между <paramref name="s0"/> и <paramref name="s1"/> с отгонами внутри
    /// (щелчок у конца основной оси — до конца без отгона). Карман — от <paramref name="s0"/> по движению на своей
    /// стороне (правостороннее: справа — по ходу оси, слева — против). Не помещается — <see cref="GeometryException"/>.
    /// Доп. полоса: <paramref name="taperFirst"/> / <paramref name="taperSecond"/> = false — без отгона у первой / второй точки.
    /// </summary>
    public StreetElement Create(Street street, Side side, double length, double s0, double? s1 = null, bool taperFirst = true, bool taperSecond = true)
    {
        if (Kind is AttachKind.Driveway or AttachKind.CrossSidewalk or AttachKind.BikeCrossing or AttachKind.Arrows)
        {
            throw new GeometryException($"{Name}: поперечный элемент создаётся по точкам (CreateCross, CreateCrossSidewalk).");
        }

        if (Kind == AttachKind.Stop)
        {
            throw new GeometryException($"{Name}: остановка — карман и площадка (ElementEdits.Add).");
        }

        var w = Width;
        List<ProfilePoint> points;
        bool fromStart = false, toEnd = false;
        if (Kind == AttachKind.SideRoad)
        {
            // Как доп. полоса: между щелчками, съезд и въезд внутри; у конца улицы — до конца.
            var a = Math.Max(0, Math.Min(s0, s1 ?? s0));
            var b = Math.Min(length, Math.Max(s0, s1 ?? s0));
            fromStart = a <= EndClickSnap;
            toEnd = b >= length - EndClickSnap;
            a = fromStart ? 0 : a;
            b = toEnd ? length : b;
            var ramp = RampLength;
            var full = Width + Island;
            var rin = fromStart ? 0 : ramp;
            var rout = toEnd ? 0 : ramp;
            if (b - a <= rin + rout + Tolerance.Eps)
            {
                throw new GeometryException($"{Name}: между точками {b - a:0.#} м, а съезд и въезд — {rin + rout:0.#} м. Укажите точки дальше друг от друга.");
            }

            points = new List<ProfilePoint> { new(a, rin > 0 ? 0 : full), new(a + rin, full), new(b - rout, full), new(b, rout > 0 ? 0 : full) };
        }
        else if (Kind == AttachKind.ExtraLane)
        {
            var a = Math.Max(0, Math.Min(s0, s1 ?? s0));
            var b = Math.Min(length, Math.Max(s0, s1 ?? s0));
            fromStart = a <= EndClickSnap;
            toEnd = b >= length - EndClickSnap;
            a = fromStart ? 0 : a;
            b = toEnd ? length : b;
            var (taperA, taperB) = s0 <= (s1 ?? s0) ? (taperFirst, taperSecond) : (taperSecond, taperFirst);
            var tin = fromStart || !taperA ? 0 : TaperIn;
            var tout = toEnd || !taperB ? 0 : TaperOut;
            if (b - a <= tin + tout + Tolerance.Eps)
            {
                throw new GeometryException($"{Name}: между точками {b - a:0.#} м, а отгоны — {tin + tout:0.#} м. Укажите точки дальше друг от друга.");
            }

            points = new List<ProfilePoint> { new(a, tin > 0 ? 0 : w), new(a + tin, w), new(b - tout, w), new(b, tout > 0 ? 0 : w) };
        }
        else if (Kind == AttachKind.TramPlatform)
        {
            // Островная платформа: от щелчка по движению своей стороны; с переходами отгиба — в пределах улицы.
            var dir = side == Side.Right ? 1.0 : -1.0;
            var full = Length ?? 0;
            var (a, b) = dir > 0 ? (s0, s0 + full) : (s0 - full, s0);
            var bend = Generation.Attached.IslandTransition(street, side, Generation.Attached.IslandBendWidth(street.Template, side, w), Math.Max(0, BendLength));
            if (a - bend < -Tolerance.Eps || b + bend > length + Tolerance.Eps)
            {
                throw new GeometryException($"{Name} длиной {full:0.#} м с отгибами по {bend:0.#} м не помещается до конца улицы.");
            }

            points = new List<ProfilePoint> { new(a, w), new(b, w) };
        }
        else if (Kind == AttachKind.Platform)
        {
            // В кармане — на его стоянку (участок полной ширины); иначе от щелчка по движению своей стороны.
            var dir = side == Side.Right ? 1.0 : -1.0;
            var full = Length ?? 0;
            var (a, b) = PocketStop(street, side, length, s0) ?? (dir > 0 ? (s0, s0 + full) : (s0 - full, s0));
            if (a < -Tolerance.Eps || b > length + Tolerance.Eps)
            {
                throw new GeometryException($"{Name} длиной {full:0.#} м не помещается до конца улицы.");
            }

            points = new List<ProfilePoint> { new(a, w), new(b, w) };
        }
        else
        {
            var dir = side == Side.Right ? 1.0 : -1.0;
            var full = Length ?? 0;
            var xs = new[] { s0, s0 + (dir * TaperIn), s0 + (dir * (TaperIn + full)), s0 + (dir * (TaperIn + full + TaperOut)) };
            if (xs.Any(x => x < -Tolerance.Eps || x > length + Tolerance.Eps))
            {
                throw new GeometryException($"{Name} длиной {TaperIn + full + TaperOut:0.#} м не помещается до конца улицы.");
            }

            points = new List<ProfilePoint> { new(xs[0], 0), new(xs[1], w), new(xs[2], w), new(xs[3], 0) };
        }

        var distinct = points.GroupBy(p => Math.Round(p.S, 9)).Select(g => g.First()).ToList();
        var element = Kind is AttachKind.Platform or AttachKind.TramPlatform ? TemplateElement.Of(ElementType.Sidewalk, w) : TemplateElement.Carriageway(new Lane(w, Usage));
        return new StreetElement(StreetTemplates.NextId(street.Elements, side), side, element, new OffsetProfile(distinct, fromStart, toEnd))
        {
            Attach = Kind,
            Neighbors = Neighbors,
            Justification = Justification,
            BendLength = BendLength,
        };
    }

    /// <summary>Въезд в точке <paramref name="s"/> кромки длиной <paramref name="length"/> от неё.</summary>
    public StreetElement CreateCross(Street street, Side side, double s, double length, string? boundary = null) =>
        new(StreetTemplates.NextId(street.Elements, side), side, TemplateElement.Carriageway(new Lane(Width)), OffsetProfile.Constant(0))
        {
            Attach = Kind,
            Neighbors = Neighbors,
            Cross = new CrossPlacement(s, Angle, length) { Corners = Corners, Radius = CornerRadius, Cut = Cut, Boundary = boundary },
        };

    /// <summary>
    /// Поперечный тротуар (фаски) или велопереезд (скругления) по двум точкам оси (см.
    /// <see cref="Generation.CrossSidewalks.Place"/>).
    /// </summary>
    public StreetElement CreateCrossSidewalk(Street street, Path2 main, Vec2 p0, Vec2 p1)
    {
        var (s, angle, start, end) = Generation.CrossSidewalks.Place(main, p0, p1);
        var side = end + start >= 0 ? Side.Left : Side.Right;
        var bike = Kind == AttachKind.BikeCrossing;
        var element = Kind == AttachKind.Arrows ? TemplateElement.Carriageway(new Lane(Width)) : TemplateElement.Of(bike ? ElementType.Bike : ElementType.Sidewalk, Width);
        var created = new StreetElement(StreetTemplates.NextId(street.Elements, side), side, element, OffsetProfile.Constant(0))
        {
            Attach = Kind,
            Neighbors = Neighbors,
            Justification = Kind == AttachKind.Arrows ? Justification.Center : Justification,
            Cross = new CrossPlacement(s, angle, end)
            {
                Start = start,
                Cut = Cut,
                Radius = CornerRadius,
                Corners = bike ? CornerKind.Radius : CornerKind.Cut,
            },
        };

        // Ось шаблона по краю — щёлкнутая прямая и есть этот край, полоса рядом с ней.
        return Generation.CrossSidewalks.AxisShift(created) == 0
            ? created
            : Generation.CrossSidewalks.FromAxis(main, created, new Path2(new Segment[] { new LineSeg(p0, p1) }));
    }

    /// <summary>Стоянка (участок полной ширины) кармана своей стороны, в который попал щелчок; нет — <c>null</c>.</summary>
    private static (double From, double To)? PocketStop(Street street, Side side, double length, double s)
    {
        foreach (var pocket in street.Elements.Where(e => e.Side == side && e.Attach == AttachKind.Pocket))
        {
            if (pocket.Profile.On(length) is not { } span || s < span.From - Tolerance.Eps || s > span.To + Tolerance.Eps)
            {
                continue;
            }

            var max = pocket.Profile.Points.Max(p => p.Offset);
            var flat = pocket.Profile.Points.Where(p => p.Offset >= max - Tolerance.Eps).Select(p => p.S).ToList();
            if (flat.Count >= 2 && flat.Max() - flat.Min() > Tolerance.Eps)
            {
                return (flat.Min(), flat.Max());
            }
        }

        return null;
    }
}
