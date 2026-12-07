using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;

namespace SimpleRoad.Core.Model;

/// <summary>Положение оси элемента: по левой кромке, по центру, по правой кромке (лево/право — по ходу основной оси).</summary>
public enum Justification
{
    Left,
    Center,
    Right,
}

/// <summary>Поведение соседей, когда элемент расширяет проезжую часть (SPEC v2 §3.2).</summary>
public enum NeighborMode
{
    /// <summary>Сдвигать внешние элементы.</summary>
    Displace,

    /// <summary>Занимать газон, внешние элементы на месте.</summary>
    FillGreen,

    /// <summary>
    /// Огибать: внешние элементы отходят ровно настолько, чтобы обойти элемент, с плавными переходами
    /// длиной <see cref="StreetElement.BendLength"/> (площадка остановки).
    /// </summary>
    Wrap,
}

/// <summary>
/// Элемент, привязанный к кромке проезжей части. Продольные (доп. полоса … боковой проезд) лежат от кромки наружу и
/// расширяют её (SPEC v2 §3.4); поперечный (въезд) отходит от кромки в одной точке (SPEC v2 §2.2, §3.6).
/// </summary>
public enum AttachKind
{
    /// <summary>Дополнительная полоса: отгон — полная ширина — возврат.</summary>
    ExtraLane,

    /// <summary>Остановочный карман: заезд — площадка — выезд.</summary>
    Pocket,

    /// <summary>Посадочная площадка остановки у кромки (за карманом, если он есть): прямоугольник, соседи огибают.</summary>
    Platform,

    /// <summary>
    /// Только шаблон (плитка «Остановка»): карман и площадка на его стоянке — связанная пара, площадка следует за
    /// карманом и удаляется вместе с ним (<see cref="StreetElement.HostId"/>). Элементов такого вида нет.
    /// </summary>
    Stop,

    /// <summary>
    /// Боковой проезд (SPEC v2 §3.4, §4): съезд под углом от крайней кромки, островок, проезжая часть, въезд.
    /// Профиль — внешняя кромка проезда от кромки (островок + проезжая часть), ширина проезжей части — у элемента.
    /// </summary>
    SideRoad,

    /// <summary>
    /// Въезд с территории — поперечный элемент: ось от кромки в точке <see cref="CrossPlacement.S"/> под углом,
    /// закругления (срезы) к кромке, режет газон; тротуар и велодорожка через него — пунктир.
    /// </summary>
    Driveway,

    /// <summary>
    /// Поперечный тротуар — поперечный элемент: ось поперёк улицы (<see cref="CrossPlacement.Start"/> …
    /// <see cref="CrossPlacement.Length"/> от основной оси), режет газон и разделительную, через проезжую часть — переход.
    /// </summary>
    CrossSidewalk,

    /// <summary>
    /// Велопереезд — как поперечный тротуар, но велодорожка: сливается с продольной велодорожкой, в газоне — кромки
    /// велодорожки со скруглениями, через проезжую часть и тротуар — пунктир.
    /// </summary>
    BikeCrossing,

    /// <summary>
    /// Стрелки манёвров — линия поперёк полос (как ось перехода): на каждой пересечённой полосе стрелка по ходу
    /// движения; манёвры — по перекрёстку впереди, правка по полосам — <see cref="CrossPlacement.Maneuvers"/>.
    /// </summary>
    Arrows,

    /// <summary>
    /// Островная платформа трамвая (пользователь, 2026-12-07): прямоугольник между трамвайным полотном и проезжей
    /// частью своей стороны; проезжая часть и всё снаружи отгибаются на ширину платформы с переходами
    /// <see cref="StreetElement.BendLength"/> до и после неё. Профиль — как у площадки остановки (ширина по длине).
    /// </summary>
    TramPlatform,
}

/// <summary>Сопряжение кромок въезда с кромкой проезжей части.</summary>
public enum CornerKind
{
    /// <summary>Закругления радиусом <see cref="CrossPlacement.Radius"/>.</summary>
    Radius,

    /// <summary>Срезы <see cref="CrossPlacement.Cut"/> × <see cref="CrossPlacement.Cut"/>.</summary>
    Cut,
}

/// <summary>
/// Положение поперечного элемента в локальной системе улицы (SPEC v2 §2.2): точка примыкания на крайней кромке
/// проезжей части своей стороны на расстоянии <see cref="S"/> вдоль основной оси, угол оси к направлению основной оси
/// (90° — перпендикулярно, меньше — наклон по ходу оси), длина от кромки.
/// </summary>
public sealed record CrossPlacement(double S, double Angle, double Length)
{
    public CornerKind Corners { get; init; } = CornerKind.Radius;

    /// <summary>Радиус закруглений, м.</summary>
    public double Radius { get; init; }

    /// <summary>Срез вдоль кромки и вдоль оси въезда, м.</summary>
    public double Cut { get; init; }

    /// <summary>Handle линии границы (контур участка): ось дотягивается до неё и обрезается; <c>null</c> — по длине.</summary>
    public string? Boundary { get; init; }

    /// <summary>
    /// Поперечный тротуар: начало оси от основной оси вдоль её направления, м (до конца — <see cref="Length"/>; справа от
    /// основной оси — отрицательные). Угол — к направлению основной оси против часовой стрелки.
    /// </summary>
    public double Start { get; init; }

    /// <summary>Разметка перехода через проезжую часть: зебра (у велопереезда — чёрточки по бокам).</summary>
    public bool Zebra { get; init; } = true;

    /// <summary>Зебра перехода через велодорожку (велодорожка идёт сквозь переход).</summary>
    public bool ZebraOnBike { get; init; } = true;

    /// <summary>Стрелки: манёвры, заданные вручную (остальные полосы — автоматически).</summary>
    public IReadOnlyList<LaneManeuver> Maneuvers { get; init; } = Array.Empty<LaneManeuver>();

    public bool Equals(CrossPlacement? other) =>
        other is not null && S.Equals(other.S) && Angle.Equals(other.Angle) && Length.Equals(other.Length)
        && Corners == other.Corners && Radius.Equals(other.Radius) && Cut.Equals(other.Cut) && Boundary == other.Boundary
        && Start.Equals(other.Start) && Zebra == other.Zebra && ZebraOnBike == other.ZebraOnBike
        && Maneuvers.SequenceEqual(other.Maneuvers);

    public override int GetHashCode() => (S.GetHashCode() * 397) ^ Angle.GetHashCode();
}

/// <summary>
/// Продольный элемент улицы на своей вспомогательной оси (SPEC v2 §2.2). <see cref="Profile"/> — смещение оси элемента
/// от основной кромки проезжей части своей стороны, наружу — плюс. У присоединённого элемента (<see cref="Attach"/>)
/// профиль — его ширина по длине: внутренняя кромка — кромка проезжей части в этом месте, внешняя — на ширине.
/// </summary>
public sealed record StreetElement
{
    public StreetElement(string id, Side side, TemplateElement element, OffsetProfile profile)
    {
        Id = id;
        Side = side;
        Element = element;
        Profile = profile;
    }

    /// <summary>Id элемента в пределах улицы.</summary>
    public string Id { get; init; }

    public Side Side { get; init; }

    /// <summary>Тип, ширина и свойства элемента (как в шаблоне).</summary>
    public TemplateElement Element { get; init; }

    /// <summary>Смещение оси от основной кромки проезжей части, наружу — плюс.</summary>
    public OffsetProfile Profile { get; init; }

    public Justification Justification { get; init; } = Justification.Center;

    public NeighborMode Neighbors { get; init; } = NeighborMode.Displace;

    /// <summary>Длина перехода внешних элементов при огибании (<see cref="NeighborMode.Wrap"/>), м.</summary>
    public double BendLength { get; init; } = ElementTemplate.DefaultBendLength;

    /// <summary>Присоединённый элемент (доп. полоса, карман); <c>null</c> — обычный продольный.</summary>
    public AttachKind? Attach { get; init; }

    /// <summary>Продольный присоединённый элемент (от кромки наружу, по длине).</summary>
    public bool IsAttached => Attach is not null && !IsCross;

    /// <summary>Островная платформа трамвая: в основной части за полотном, а не у кромки (<see cref="AttachKind.TramPlatform"/>).</summary>
    public bool IsIsland => Attach == AttachKind.TramPlatform;

    /// <summary>Поперечный элемент (въезд): положение — <see cref="Cross"/>, профиль не используется.</summary>
    public bool IsCross => Attach is AttachKind.Driveway or AttachKind.CrossSidewalk or AttachKind.BikeCrossing or AttachKind.Arrows;

    /// <summary>Поперечная прямая по двум точкам (начало и конец от основной оси): переход, велопереезд, линия стрелок.</summary>
    public bool IsCrossLine => IsCrossStrip || Attach == AttachKind.Arrows;

    /// <summary>Поперечная полоса по оси через улицу: поперечный тротуар или велопереезд.</summary>
    public bool IsCrossStrip => Attach is AttachKind.CrossSidewalk or AttachKind.BikeCrossing;

    /// <summary>Положение поперечного элемента.</summary>
    public CrossPlacement? Cross { get; init; }

    /// <summary>
    /// Где ось присоединённого элемента в долях ширины от внутренней кромки: 0 — внутренняя кромка, ½ — центр,
    /// 1 — внешняя (лево/право — по ходу основной оси).
    /// </summary>
    public double OutwardFraction => Attach == AttachKind.SideRoad ? 1 : Justification switch
    {
        Justification.Center => 0.5,
        Justification.Left => Side == Side.Left ? 1 : 0,
        _ => Side == Side.Left ? 0 : 1,
    };

    /// <summary>
    /// Сдвиг оси присоединённого элемента от точки «доля ширины», наружу — плюс: у бокового проезда ось — по центру
    /// его проезжей части, на половину ширины внутрь от внешней кромки.
    /// </summary>
    public double AxisShift => Attach == AttachKind.SideRoad ? -Element.TotalWidth / 2 : 0;

    /// <summary>Handle полилинии вспомогательной оси.</summary>
    public string? AxisHandle { get; init; }

    /// <summary>
    /// Площадка остановки, связанная с карманом: id кармана, на стоянке которого она стоит. Следует за правкой
    /// кармана и удаляется вместе с ним; свойства (ширина, соседи) — свои.
    /// </summary>
    public string? HostId { get; init; }

    public ElementType Type => Element.Type;

    public double Width => Element.Width;

    /// <summary>
    /// Внутренняя и внешняя кромки элемента от основной кромки наружу при смещении оси <paramref name="axis"/>.
    /// </summary>
    public (double Inner, double Outer) Extent(double axis)
    {
        var w = Width;

        // «Влево по ходу» — наружу слева и к оси справа.
        var leftIsOutward = Side == Side.Left;
        return Justification switch
        {
            Justification.Center => (axis - (w / 2), axis + (w / 2)),
            Justification.Left => leftIsOutward ? (axis - w, axis) : (axis, axis + w),
            _ => leftIsOutward ? (axis, axis + w) : (axis - w, axis),
        };
    }

    /// <summary>Сдвиг оси относительно центра элемента, наружу — плюс.</summary>
    public double AxisFromCenter
    {
        get
        {
            var (inner, outer) = Extent(0);
            return -(inner + outer) / 2;
        }
    }
}
