using System.Collections.Generic;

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

/// <summary>
/// Боковой (местный) проезд за крайней основной проезжей частью: разделительная + полосы.
/// Нарастает на [From, From + TransitionIn], спадает на [To − TransitionOut, To]. Внешние элементы сдвигаются наружу.
/// </summary>
public sealed record SideRoad(double From, double To, double SeparatorWidth, IReadOnlyList<Lane> Lanes, double TransitionIn, double TransitionOut) : RoadEvent
{
    public override double StartStation => From;

    public override double EndStation => To;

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
