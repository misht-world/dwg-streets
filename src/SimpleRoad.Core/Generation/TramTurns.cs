using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

/// <summary>Путь трамвая на ветви узла: от точки пути у узла (<see cref="Origin"/>) по ветви наружу.</summary>
public sealed record TrackRay(TrackRef Ref, string RoadId, double Offset, Vec2 Origin, Vec2 Direction)
{
    public Vec2 At(double u) => Origin + (Direction * u);
}

/// <summary>Дуга поворота трамвая <see cref="Index"/> (номер в <see cref="Junction.TramTurns"/>) — для ручки радиуса.</summary>
public sealed record TramTurnArc(int Index, ArcSeg Arc);

/// <summary>
/// Повороты трамвая в узле (пользователь, 2026-12-07): дуга радиуса поворота касается путей двух ветвей (путь ветви —
/// прямая по касательной к оси в узле). Улица проходит узел насквозь — её пути целые, дуга отходит от них. Улица в узле
/// кончается — её путь обрезается у дальней точки касания поворотов с него; повороты, касающиеся ближе, достраиваются
/// прямой до конца пути.
/// </summary>
public static class TramTurns
{
    /// <summary>Отклонение от прямой и от разворота, при котором поворот не строится, рад (1°).</summary>
    private const double MinDeflection = Math.PI / 180;

    /// <summary>Шаг поиска конца пути, обрезанного узлом, м.</summary>
    private const double Step = 0.25;

    /// <summary>Пути на ветви ищутся не дальше этого от узла, м.</summary>
    private const double SearchLength = 200;

    /// <summary>Пути ветви: смещения путей поперечника у узла (справа налево), прямые по касательной к оси.</summary>
    internal static IEnumerable<TrackRay> Rays(int roadIndex, string roadId, Path2 axis, CrossSection cs, double d0, int dir)
    {
        var offsets = RoadGenerator.TrackOffsets(cs, d0);
        var tangent = axis.TangentAt(d0);
        var p = axis.PointAt(d0);
        for (var i = 0; i < offsets.Count; i++)
        {
            yield return new TrackRay(new TrackRef(roadIndex, dir, i), roadId, offsets[i], p + (tangent.PerpLeft * offsets[i]), tangent * dir);
        }
    }

    /// <summary>Путь ветви ближе всего к точке <paramref name="p"/> (не дальше <paramref name="maxDistance"/>); нет — <c>null</c>.</summary>
    public static TrackRay? Nearest(IEnumerable<TrackRay> rays, Vec2 p, double maxDistance = 3)
    {
        TrackRay? best = null;
        var bestDistance = maxDistance;
        foreach (var r in rays)
        {
            var u = Math.Max(0, (p - r.Origin).Dot(r.Direction));
            var d = r.At(u).DistanceTo(p);
            if (d <= bestDistance)
            {
                (best, bestDistance) = (r, d);
            }
        }

        return best;
    }

    /// <summary>Повороты узла: линии (слой трамвая), дуги для ручек, обрезка путей улиц, которые в узле кончаются.</summary>
    internal static List<TramTurnArc> Apply(Junction junction, IReadOnlyList<TrackRay> rays, IReadOnlyDictionary<string, RoadTrim> trims, List<OutputCurve> curves, List<string> warnings)
    {
        var arcs = new List<TramTurnArc>();
        var built = new List<(ArcSeg Arc, TrackRay A, double UA, TrackRay B, double UB)>();
        var (radius, inner) = Radii(junction, rays);
        for (var i = 0; i < junction.TramTurns.Count; i++)
        {
            var turn = junction.TramTurns[i];
            var a = rays.FirstOrDefault(r => r.Ref == turn.From);
            var b = rays.FirstOrDefault(r => r.Ref == turn.To);
            if (a is null || b is null)
            {
                warnings.Add($"Поворот трамвая {i + 1}: пути нет (поперечник улицы изменился?) — поворот не построен.");
                continue;
            }

            if (Fillet(a, b, radius[i]) is not { } f)
            {
                warnings.Add($"Поворот трамвая {i + 1}: пути на одной прямой, навстречу или дуга не помещается на ветви — поворот не построен.");
                continue;
            }

            // Ручка радиуса — только у внутреннего поворота: остальные концентричны ему.
            if (inner[i])
            {
                arcs.Add(new TramTurnArc(i, f.Arc));
            }

            built.Add((f.Arc, a, f.UA, b, f.UB));
        }

        // Путь улицы, которая в узле кончается: конец — у дальней точки касания, но не ближе, чем его обрезал узел.
        var ends = new Dictionary<(string Road, int Dir, int Track), double>();
        foreach (var (_, a, ua, b, ub) in built)
        {
            foreach (var (r, u) in new[] { (a, ua), (b, ub) })
            {
                if (!Through(trims, r))
                {
                    var key = (r.RoadId, r.Ref.Direction, r.Ref.Track);
                    ends[key] = Math.Max(ends.TryGetValue(key, out var e) ? e : End(trims[r.RoadId], r), u);
                }
            }
        }

        foreach (var (arc, a, ua, b, ub) in built)
        {
            var segments = new List<Segment>();
            if (ends.TryGetValue((a.RoadId, a.Ref.Direction, a.Ref.Track), out var ea) && ea > ua + Tolerance.Eps)
            {
                segments.Add(new LineSeg(a.At(ea), arc.Start));
            }

            segments.Add(arc);
            if (ends.TryGetValue((b.RoadId, b.Ref.Direction, b.Ref.Track), out var eb) && eb > ub + Tolerance.Eps)
            {
                segments.Add(new LineSeg(arc.End, b.At(eb)));
            }

            curves.Add(new OutputCurve(new Path2(segments), OutputLayer.Tram, RoadGenerator.Roles.TrackTurn));
        }

        foreach (var pair in ends)
        {
            trims[pair.Key.Road].TrackCuts.Add((pair.Key.Dir, rays.First(r => r.RoadId == pair.Key.Road && r.Ref.Direction == pair.Key.Dir && r.Ref.Track == pair.Key.Track).Offset, pair.Value));
        }

        return arcs;
    }

    /// <summary>
    /// Радиусы поворотов (пользователь, 2026-12-07): повороты между теми же двумя ветвями концентричны — у внутреннего
    /// (ближе к углу между ветвями) радиус его, не меньше <see cref="TramTurn.MinRadius"/>; у остальных — больше на
    /// расстояние между их путями и путями внутреннего. <c>Inner</c> — поворот задаёт радиус сам (внутренний или один).
    /// </summary>
    internal static (double[] Radius, bool[] Inner) Radii(Junction junction, IReadOnlyList<TrackRay> rays)
    {
        var turns = junction.TramTurns;
        var radius = turns.Select(t => Math.Max(t.Radius, TramTurn.MinRadius)).ToArray();
        var inner = turns.Select(_ => true).ToArray();
        var groups = new Dictionary<(int, int, int, int), List<(int I, TrackRay A, TrackRay B, Vec2 Vertex)>>();
        for (var i = 0; i < turns.Count; i++)
        {
            var a = rays.FirstOrDefault(r => r.Ref == turns[i].From);
            var b = rays.FirstOrDefault(r => r.Ref == turns[i].To);
            if (a is null || b is null)
            {
                continue;
            }

            // Ветви по порядку (дорога, направление): у поворотов «туда» и «обратно» — одна группа.
            if ((a.Ref.Road, a.Ref.Direction).CompareTo((b.Ref.Road, b.Ref.Direction)) > 0)
            {
                (a, b) = (b, a);
            }

            if (Vertex(a, b) is not { } vertex)
            {
                continue;
            }

            var key = (a.Ref.Road, a.Ref.Direction, b.Ref.Road, b.Ref.Direction);
            if (!groups.TryGetValue(key, out var list))
            {
                groups[key] = list = new();
            }

            list.Add((i, a, b, vertex));
        }

        foreach (var list in groups.Values.Where(l => l.Count > 1))
        {
            // Внутренний — вершина дальше всех по биссектрисе угла между ветвями.
            var bisector = list[0].A.Direction + list[0].B.Direction;
            var first = list.OrderByDescending(x => x.Vertex.Dot(bisector)).First();
            foreach (var other in list.Where(x => x.I != first.I))
            {
                var da = Math.Abs((other.A.Origin - first.A.Origin).Cross(first.A.Direction));
                var db = Math.Abs((other.B.Origin - first.B.Origin).Cross(first.B.Direction));
                radius[other.I] = radius[first.I] + Math.Max(da, db);
                inner[other.I] = false;
            }
        }

        return (radius, inner);
    }

    /// <summary>Пересечение прямых путей; параллельны — <c>null</c>.</summary>
    private static Vec2? Vertex(TrackRay a, TrackRay b)
    {
        var cross = a.Direction.Cross(b.Direction);
        return Math.Abs(cross) < 1e-9 ? null : a.At((b.Origin - a.Origin).Cross(b.Direction) / cross);
    }

    /// <summary>Дуга радиуса <paramref name="radius"/> с пути <paramref name="a"/> (к узлу) на путь <paramref name="b"/> (от узла).</summary>
    internal static (ArcSeg Arc, double UA, double UB)? Fillet(TrackRay a, TrackRay b, double radius)
    {
        if (Vertex(a, b) is not { } vertex)
        {
            return null;
        }

        var handle = new FilletHandle(vertex, -a.Direction, b.Direction);
        if (handle.Deflection < MinDeflection || handle.Deflection > Math.PI - MinDeflection)
        {
            return null;
        }

        var arc = handle.Arc(radius);
        var (ua, ub) = ((arc.Start - a.Origin).Dot(a.Direction), (arc.End - b.Origin).Dot(b.Direction));
        return ua < -Tolerance.Eps || ub < -Tolerance.Eps ? null : (arc, ua, ub);
    }

    /// <summary>Улица проходит узел насквозь — её пути целые.</summary>
    private static bool Through(IReadOnlyDictionary<string, RoadTrim> trims, TrackRay r) =>
        trims.TryGetValue(r.RoadId, out var t) && t.Arms.ContainsKey(1) && t.Arms.ContainsKey(-1);

    /// <summary>Где начинается путь ветви после обрезки узлом (расстояние от узла по ветви).</summary>
    private static double End(RoadTrim trim, TrackRay r)
    {
        bool Removed(double u) => trim.Removes(trim.D0 + (r.Ref.Direction * u), r.Offset);
        if (!Removed(0))
        {
            return 0;
        }

        for (var u = Step; u <= SearchLength; u += Step)
        {
            if (Removed(u))
            {
                continue;
            }

            var (lo, hi) = (u - Step, u);
            for (var k = 0; k < 40; k++)
            {
                var m = (lo + hi) / 2;
                (lo, hi) = Removed(m) ? (m, hi) : (lo, m);
            }

            return hi;
        }

        return SearchLength;
    }
}
