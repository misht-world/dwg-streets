using System;
using System.Collections.Generic;
using System.Linq;

namespace DwgStreets.Core.Model;

/// <summary>Событие по длине оси. Пикеты — абсолютные (как в подписях ПК), не расстояния от начала оси.</summary>
public abstract record RoadEvent
{
    public Side Side { get; init; }

    /// <summary>Начальный пикет события (для списка и сортировки).</summary>
    public abstract double StartStation { get; }

    /// <summary>Конечный пикет события.</summary>
    public abstract double EndStation { get; }

    /// <summary>Название для списка событий.</summary>
    public abstract string Title { get; }
}

/// <summary>Что уширяется.</summary>
public enum WideningMode
{
    /// <summary>Новая полоса у внешней кромки проезжей части (правый поворот, полоса разгона).</summary>
    LaneOuter,

    /// <summary>Новая полоса у внутренней кромки, со стороны оси (левый поворот).</summary>
    LaneInner,

    /// <summary>Сам элемент становится шире на <see cref="Widening.Width"/> (газон, тротуар…).</summary>
    Element,
}

/// <summary>
/// Локальное уширение элемента <see cref="ElementIndex"/> (индекс на стороне в шаблоне, действующем на <see cref="From"/>).
/// Ширина нарастает на [From, From + TransitionIn], держится, спадает на [To − TransitionOut, To].
/// </summary>
public sealed record Widening(double From, double To, int ElementIndex, double Width, double TransitionIn, double TransitionOut, WideningMode Mode) : RoadEvent
{
    /// <summary>Радиус скругления изломов кромки в начале и конце отгонов, м (0 — без скругления).</summary>
    public double Radius { get; init; }

    public override double StartStation => From;

    public override double EndStation => To;

    public override string Title => Mode switch
    {
        WideningMode.LaneOuter => "Уширение: полоса снаружи",
        WideningMode.LaneInner => "Уширение: полоса у оси",
        _ => "Уширение элемента",
    };
}

/// <summary>
/// Автобусный карман у внешней кромки крайней основной проезжей части. <see cref="Station"/> — начало отгона въезда
/// по ходу движения: справа карман идёт в сторону роста пикета, слева — в сторону убывания (правостороннее движение).
/// Далее отгон въезда, площадка, отгон выезда. Карман занимает соседний газон (если хватает ширины),
/// иначе внешние элементы сдвигаются наружу.
/// </summary>
public sealed record BusPocket(double Station, double Approach, double Platform, double Exit, double Width, double PlatformWidth) : RoadEvent
{
    public double Length => Approach + Platform + Exit;

    public override double StartStation => Side == Side.Right ? Station : Station - Length;

    public override double EndStation => Side == Side.Right ? Station + Length : Station;

    public override string Title => "Карман";
}

/// <summary>
/// Остановка на полосе: посадочная площадка у внешней кромки проезжей части длиной <see cref="Length"/>
/// от <see cref="Station"/> по ходу движения (слева — в сторону убывания пикета).
/// </summary>
public sealed record BusStopOnLane(double Station, double Length, double PlatformWidth) : RoadEvent
{
    public override double StartStation => Side == Side.Right ? Station : Station - Length;

    public override double EndStation => Side == Side.Right ? Station + Length : Station;

    public override string Title => "Остановка на полосе";
}

/// <summary>Как начинается или кончается боковой проезд.</summary>
public enum SideRoadEnd
{
    /// <summary>Отгоном: разделительная и полосы нарастают от нуля на длине отгона (как в 0.2–0.3).</summary>
    Taper,

    /// <summary>
    /// Полосой маневрирования: у основной проезжей части полоса (сужение <see cref="SideRoad.LaneTaper"/> + полоса
    /// <see cref="SideRoad.LaneLength"/>), затем косой заезд под углом <see cref="SideRoad.EntryAngle"/> со скруглением
    /// <see cref="SideRoad.EntryRadius"/>; островок начинается торцом со скруглениями <see cref="SideRoad.IslandRadius"/>.
    /// </summary>
    Lane,

    /// <summary>Сразу полной шириной (например, от перекрёстка — дальше его обрезает узел).</summary>
    Plain,
}

/// <summary>
/// Боковой (местный) проезд за крайней основной проезжей частью: островок (разделительная) + полосы.
/// <see cref="From"/> … <see cref="To"/> — проезд полной ширины (от торца до торца островка); концы — <see cref="StartEnd"/>,
/// <see cref="EndEnd"/>. Для концов <see cref="SideRoadEnd.Taper"/> — нарастание на [From, From + TransitionIn] и спад
/// на [To − TransitionOut, To]. Внешние элементы (велодорожка, тротуар) сдвигаются наружу, если не хватает газона;
/// <see cref="BikeGap"/> — отступ проезда от велодорожки (к тротуару проезд примыкает вплотную).
/// </summary>
public sealed record SideRoad(double From, double To, double SeparatorWidth, IReadOnlyList<Lane> Lanes, double TransitionIn, double TransitionOut) : RoadEvent
{
    public SideRoadEnd StartEnd { get; init; } = SideRoadEnd.Taper;

    public SideRoadEnd EndEnd { get; init; } = SideRoadEnd.Taper;

    /// <summary>Длина полосы маневрирования полной ширины, м.</summary>
    public double LaneLength { get; init; }

    /// <summary>Длина сужения (отгона) полосы маневрирования, м.</summary>
    public double LaneTaper { get; init; }

    /// <summary>Угол по умолчанию между кромкой дороги и косым заездом, ° (значение пользователя, 2026-12-06).</summary>
    public const double DefaultEntryAngle = 146;

    /// <summary>
    /// Угол между кромкой полосы маневрирования и косым заездом на проезд, ° (больше 90 и меньше 180).
    /// Длина заезда считается из угла и сдвига кромки: от внешней кромки полосы маневрирования до внешней кромки проезда.
    /// </summary>
    public double EntryAngle { get; init; } = DefaultEntryAngle;

    /// <summary>Радиус скругления кромки в начале косого заезда, м (0 — без скругления).</summary>
    public double EntryRadius { get; init; }

    /// <summary>Радиус скругления углов торца островка, м (0 — прямой торец).</summary>
    public double IslandRadius { get; init; }

    /// <summary>Отступ проезда от велодорожки, м (если за проездом велодорожка).</summary>
    public double BikeGap { get; init; }

    /// <summary>Ширина островка и полос проезда, м.</summary>
    public double FullWidth => Math.Max(0, SeparatorWidth) + Lanes.Sum(l => l.Width);

    /// <summary>Длина косого заезда при ширине полосы маневрирования <paramref name="laneWidth"/>, м; угол вне (90°, 180°) — 0.</summary>
    public double EntryLengthFor(double laneWidth)
    {
        var rise = Math.Max(0, FullWidth - laneWidth);
        return EntryAngle > 90 && EntryAngle < 180 ? rise / Math.Tan((180 - EntryAngle) * Math.PI / 180) : 0;
    }

    /// <summary>
    /// Длина въезда/выезда за торцом островка (полоса маневрирования и заезд) — с запасом: заезд считается от кромки
    /// основной проезжей части (точная длина зависит от ширины полосы маневрирования); для других концов — 0.
    /// </summary>
    public double Approach(SideRoadEnd end) => end == SideRoadEnd.Lane ? LaneTaper + LaneLength + EntryLengthFor(0) : 0;

    public override double StartStation => From - Approach(StartEnd);

    public override double EndStation => To + Approach(EndEnd);

    public override string Title => "Боковой проезд";
}

/// <summary>
/// Примыкание проезда с прилегающей территории к крайней проезжей части на пикете <see cref="Station"/> (ось проезда).
/// <see cref="Angle"/> — угол между направлением пикетажа и проездом, градусы (90 — перпендикулярно).
/// <see cref="Radius"/> — радиусы закругления кромок. <see cref="ThroughSidewalk"/> — тротуар не прерывается
/// (проезд пересекает его в уровне тротуара). <see cref="Extension"/> — длина кромок проезда за внешней границей улицы.
/// <see cref="Curb"/> — в створе примыкания бортовой камень отделяет проезд от проезжей части (линия на слое
/// <c>SF_DRIVEWAY_CURB</c>); иначе створ открыт.
/// </summary>
public sealed record Driveway(double Station, double Width, double Radius, double Angle = 90, bool ThroughSidewalk = true, double Extension = 5, bool Curb = true) : RoadEvent
{
    public override double StartStation => Station;

    public override double EndStation => Station;

    public override string Title => "Примыкание";
}
