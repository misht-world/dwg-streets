using System;
using System.Collections.Generic;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

/// <summary>Какую часть события двигает ручка.</summary>
public enum HandleKind
{
    /// <summary>Начало отгона (меньший пикет): длина первого отгона, полная ширина остаётся на месте.</summary>
    Start,

    /// <summary>Начало полной ширины: вдоль — длина первого отгона, поперёк — ширина.</summary>
    FullStart,

    /// <summary>Конец полной ширины: вдоль — длина второго отгона, поперёк — ширина.</summary>
    FullEnd,

    /// <summary>Конец отгона (больший пикет).</summary>
    End,

    /// <summary>Сдвиг всего события вдоль оси.</summary>
    Move,
}

/// <summary>
/// Ручка правки события на плане. <see cref="Station"/> и <see cref="Offset"/> — положение (пикет, знаковое смещение),
/// <see cref="Point"/> — та же точка в координатах чертежа. <see cref="WidthSign"/>: +1 — сдвиг от оси расширяет,
/// −1 — сдвиг от оси сужает (полоса у оси раздвигает внутреннюю границу), 0 — ручка двигает только вдоль оси.
/// </summary>
public sealed record EditHandle(int EventIndex, HandleKind Kind, double Station, double Offset, Vec2 Point, int WidthSign, string Tip)
{
    public bool Across => WidthSign != 0;
}

/// <summary>
/// Ручки событий дороги и их перенос: правка «по месту» — вдоль оси меняются пикеты и длины отгонов, поперёк — ширина.
/// Уширение, карман и боковой проезд описываются одинаково — трапецией a ≤ b ≤ c ≤ e (начало отгона, начало полной
/// ширины, конец полной ширины, конец отгона); ручки двигают по одной из этих точек.
/// </summary>
public static class EditHandles
{
    /// <summary>Шаг округления значений после переноса ручки, м.</summary>
    public const double Step = 0.01;

    /// <summary>Наименьшая ширина, до которой можно сжать ручкой, м.</summary>
    public const double MinWidth = 0.1;

    /// <summary>Ручки всех событий дороги, попадающих на ось.</summary>
    public static IReadOnlyList<EditHandle> For(Road road, Path2 axis)
    {
        var alignment = new Alignment(axis, road.StationStart);
        var cs = CrossSection.Build(road, axis.Length);
        var result = new List<EditHandle>();
        for (var i = 0; i < road.Events.Count; i++)
        {
            var e = road.Events[i];
            var slot = cs.SlotOf(e);
            foreach (var (kind, station, across) in Stations(e, cs))
            {
                if (!alignment.Contains(station))
                {
                    continue;
                }

                var d = station - road.StationStart;
                if (OffsetAt(cs, e, slot, d) is not { } at)
                {
                    continue;
                }

                var widthSign = across ? (at.Inner ? -1 : 1) : 0;
                result.Add(new EditHandle(i, kind, station, at.Offset, alignment.PointAt(station, at.Offset), widthSign, Tip(e, kind)));
            }
        }

        return result;
    }

    /// <summary>Перенести ручку в точку <paramref name="target"/>: дорога с изменённым событием.</summary>
    public static Road Move(Road road, Path2 axis, EditHandle handle, Vec2 target)
    {
        if (handle.EventIndex < 0 || handle.EventIndex >= road.Events.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(handle), "Ручка не относится к событиям этой дороги.");
        }

        var alignment = new Alignment(axis, road.StationStart);
        var projected = alignment.Project(target);
        var e = road.Events[handle.EventIndex];
        var sign = e.Side == Side.Left ? 1.0 : -1.0;

        // Изменение ширины: сдвиг ручки от оси (плюс — наружу) с учётом того, какую границу она держит.
        var delta = (projected.Offset - handle.Offset) * sign * handle.WidthSign;
        var changed = e is SideRoad r && HasEnds(r) && handle.Kind is HandleKind.FullStart or HandleKind.FullEnd
            ? EntryAngle(road, axis, r, handle.Kind, projected.Station)
            : Apply(e, handle.Kind, projected.Station, handle.Kind == HandleKind.Move ? projected.Station - handle.Station : 0, delta);
        var events = road.Events.ToArray();
        events[handle.EventIndex] = changed;
        return road with { Events = events };
    }

    // ---------------- положения ----------------

    private static IEnumerable<(HandleKind Kind, double Station, bool Across)> Stations(RoadEvent e, CrossSection cs)
    {
        switch (e)
        {
            case SideRoad r when HasEnds(r):
                // Проезд с полосами маневрирования: ручки — торцы островка и сдвиг; полосы и заезды идут за торцами.
                yield return (HandleKind.Start, r.From, false);
                yield return (HandleKind.Move, (r.From + r.To) / 2, false);
                yield return (HandleKind.End, r.To, false);

                // Начало косого заезда (излом кромки): вдоль оси — угол заезда.
                if (cs.EntriesOf(r) is { } entries)
                {
                    if (r.StartEnd == SideRoadEnd.Lane && entries.StartLength > Tolerance.Eps)
                    {
                        yield return (HandleKind.FullStart, r.From - entries.StartLength, false);
                    }

                    if (r.EndEnd == SideRoadEnd.Lane && entries.EndLength > Tolerance.Eps)
                    {
                        yield return (HandleKind.FullEnd, r.To + entries.EndLength, false);
                    }
                }

                break;
            case Widening or BusPocket or SideRoad:
                var t = TrapezoidOf(e);
                var across = e is not SideRoad;
                yield return (HandleKind.Start, t.A, false);
                yield return (HandleKind.FullStart, t.B, across);
                yield return (HandleKind.Move, (t.B + t.C) / 2, false);
                yield return (HandleKind.FullEnd, t.C, across);
                yield return (HandleKind.End, t.E, false);
                break;
            case BusStopOnLane s:
                yield return (HandleKind.Start, s.StartStation, false);
                yield return (HandleKind.Move, (s.StartStation + s.EndStation) / 2, false);
                yield return (HandleKind.End, s.EndStation, false);
                break;
            case Driveway d:
                yield return (HandleKind.Move, d.Station, false);
                break;
        }
    }

    /// <summary>Смещение границы, на которой стоит ручка; <c>Inner</c> — граница со стороны оси.</summary>
    private static (double Offset, bool Inner)? OffsetAt(CrossSection cs, RoadEvent e, Slot? slot, double d)
    {
        var sign = e.Side == Side.Left ? 1.0 : -1.0;
        switch (e)
        {
            case Widening w when slot is not null:
                // Полоса у оси раздвигает внутреннюю границу, остальное — внешнюю.
                return w.Mode == WideningMode.LaneInner && slot.Type == ElementType.Carriageway && IsNewLane(cs, slot, d)
                    ? (slot.InnerOffset.At(d), true)
                    : (slot.OuterOffset.At(d), false);
            case BusPocket or SideRoad when slot is not null:
                return (slot.OuterOffset.At(d), false);
            case BusStopOnLane s when slot is not null:
                return (slot.OuterOffset.At(d) + (sign * s.PlatformWidth), false);
            case Driveway:
                var curb = cs.OutermostCarriagewayAt(e.Side, d);
                return curb.Count == 0 ? null : (curb[curb.Count - 1].OuterOffset.At(d), false);
            default:
                return null;
        }
    }

    /// <summary>Слот добавлен событием (полоса уширения), а не взят из шаблона.</summary>
    private static bool IsNewLane(CrossSection cs, Slot slot, double d) => cs.ElementIndexAt(slot, d) is null;

    private static string Tip(RoadEvent e, HandleKind kind) => kind switch
    {
        HandleKind.Start when e is SideRoad { StartEnd: not SideRoadEnd.Taper } => e.Title + ": торец островка (начало)",
        HandleKind.End when e is SideRoad { EndEnd: not SideRoadEnd.Taper } => e.Title + ": торец островка (конец)",
        HandleKind.FullStart when e is SideRoad { StartEnd: SideRoadEnd.Lane } => e.Title + ": начало косого заезда (вдоль — угол)",
        HandleKind.FullEnd when e is SideRoad { EndEnd: SideRoadEnd.Lane } => e.Title + ": конец косого выезда (вдоль — угол)",
        HandleKind.Start => e.Title + ": начало отгона",
        HandleKind.FullStart => e is SideRoad ? e.Title + ": конец отгона въезда" : e.Title + ": начало полной ширины (вдоль — отгон, поперёк — ширина)",
        HandleKind.FullEnd => e is SideRoad ? e.Title + ": начало отгона выезда" : e.Title + ": конец полной ширины (вдоль — отгон, поперёк — ширина)",
        HandleKind.End => e.Title + ": конец отгона",
        _ => e.Title + ": сдвинуть",
    };

    // ---------------- перенос ----------------

    /// <summary>Трапеция события в пикетах: a ≤ b ≤ c ≤ e.</summary>
    private readonly record struct Trap(double A, double B, double C, double E);

    private static Trap TrapezoidOf(RoadEvent e)
    {
        switch (e)
        {
            case Widening w:
                return Fit(w.From, w.To, w.TransitionIn, w.TransitionOut);
            case SideRoad r:
                return Fit(r.From, r.To, r.TransitionIn, r.TransitionOut);
            case BusPocket p:
                // По ходу движения: въезд, площадка, выезд; слева движение против пикетажа.
                var first = p.Side == Side.Right ? p.Approach : p.Exit;
                var last = p.Side == Side.Right ? p.Exit : p.Approach;
                var a = p.StartStation;
                return new Trap(a, a + first, a + first + p.Platform, a + first + p.Platform + last);
            default:
                throw new ArgumentException("Событие без отгонов.", nameof(e));
        }
    }

    /// <summary>Как в поперечнике: отгоны длиннее участка укорачиваются пропорционально.</summary>
    private static Trap Fit(double from, double to, double tIn, double tOut)
    {
        tIn = Math.Max(0, tIn);
        tOut = Math.Max(0, tOut);
        if (tIn + tOut > to - from && tIn + tOut > 0)
        {
            var k = Math.Max(0, to - from) / (tIn + tOut);
            tIn *= k;
            tOut *= k;
        }

        return new Trap(from, from + tIn, to - tOut, to);
    }

    private static RoadEvent Apply(RoadEvent e, HandleKind kind, double station, double shift, double delta)
    {
        station = Round(station);
        shift = Round(shift);
        switch (e)
        {
            case SideRoad r when HasEnds(r):
                return kind switch
                {
                    HandleKind.Start => r with { From = Math.Min(station, r.To - Step) },
                    HandleKind.End => r with { To = Math.Max(station, r.From + Step) },
                    HandleKind.Move => r with { From = Round(r.From + shift), To = Round(r.To + shift) },
                    _ => r,
                };

            case Widening or BusPocket or SideRoad:
            {
                var t = Moved(TrapezoidOf(e), kind, station, shift);
                return e switch
                {
                    Widening w => w with
                    {
                        From = t.A,
                        To = t.E,
                        TransitionIn = Round(t.B - t.A),
                        TransitionOut = Round(t.E - t.C),
                        Width = Across(kind) ? Wider(w.Width, delta) : w.Width,
                    },
                    SideRoad r => r with { From = t.A, To = t.E, TransitionIn = Round(t.B - t.A), TransitionOut = Round(t.E - t.C) },
                    BusPocket p => p with
                    {
                        Station = p.Side == Side.Right ? t.A : t.E,
                        Approach = Round(p.Side == Side.Right ? t.B - t.A : t.E - t.C),
                        Platform = Round(t.C - t.B),
                        Exit = Round(p.Side == Side.Right ? t.E - t.C : t.B - t.A),
                        Width = Across(kind) ? Wider(p.Width, delta) : p.Width,
                    },
                    _ => e,
                };
            }

            case BusStopOnLane s:
            {
                var a = s.StartStation;
                var b = s.EndStation;
                switch (kind)
                {
                    case HandleKind.Start:
                        a = Math.Min(station, b - Step);
                        break;
                    case HandleKind.End:
                        b = Math.Max(station, a + Step);
                        break;
                    case HandleKind.Move:
                        a += shift;
                        b += shift;
                        break;
                }

                return s with { Station = Round(s.Side == Side.Right ? a : b), Length = Round(b - a) };
            }

            case Driveway d when kind == HandleKind.Move:
                return d with { Station = Round(d.Station + shift) };
            default:
                return e;
        }
    }

    /// <summary>Угол заезда по новому началу косого заезда: сдвиг кромки тот же, длина — до торца островка.</summary>
    private static SideRoad EntryAngle(Road road, Path2 axis, SideRoad r, HandleKind kind, double station)
    {
        if (CrossSection.Build(road, axis.Length).EntriesOf(r) is not { } entries)
        {
            return r;
        }

        var rise = kind == HandleKind.FullStart ? entries.StartRise : entries.EndRise;
        var length = Math.Max(MinWidth, kind == HandleKind.FullStart ? r.From - station : station - r.To);
        if (rise <= Tolerance.Eps)
        {
            return r;
        }

        var angle = 180 - (Math.Atan2(rise, length) * 180 / Math.PI);
        return r with { EntryAngle = Math.Round(angle, 1) };
    }

    private static bool HasEnds(SideRoad r) => r.StartEnd != SideRoadEnd.Taper || r.EndEnd != SideRoadEnd.Taper;

    private static bool Across(HandleKind kind) => kind is HandleKind.FullStart or HandleKind.FullEnd;

    private static double Wider(double width, double delta) => Math.Max(MinWidth, Round(width + delta));

    private static Trap Moved(Trap t, HandleKind kind, double station, double shift)
    {
        var (a, b, c, e) = (t.A, t.B, t.C, t.E);
        switch (kind)
        {
            case HandleKind.Start:
                a = Math.Min(station, b);
                break;
            case HandleKind.FullStart:
                b = Math.Max(a, Math.Min(station, c));
                break;
            case HandleKind.FullEnd:
                c = Math.Max(b, Math.Min(station, e));
                break;
            case HandleKind.End:
                e = Math.Max(station, c);
                break;
            case HandleKind.Move:
                (a, b, c, e) = (a + shift, b + shift, c + shift, e + shift);
                break;
        }

        return new Trap(Round(a), Round(b), Round(c), Round(e));
    }

    private static double Round(double v) => Math.Round(v / Step, MidpointRounding.AwayFromZero) * Step;
}
