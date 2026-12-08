using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

/// <summary>Удалённый пользователем автоматический узел: на этом пересечении узел сам не появится.</summary>
public sealed record SuppressedJunction(IReadOnlyList<string> RoadIds, Vec2 Point);

/// <summary>Итог сверки узлов с осями: что добавить, изменить, удалить; подавленные — после сверки.</summary>
public sealed record AutoJunctionChanges(
    IReadOnlyList<Junction> Added,
    IReadOnlyList<Junction> Updated,
    IReadOnlyList<Junction> Removed,
    IReadOnlyList<SuppressedJunction> Suppressed)
{
    public bool Any => Added.Count > 0 || Updated.Count > 0 || Removed.Count > 0;
}

/// <summary>
/// Автоматические перекрёстки: оси двух улиц пересекаются или конец одной лежит на другой (допуск
/// <see cref="JunctionGenerator.PointTolerance"/>) — там узел. Проезды не участвуют (у них примыкания), прямое
/// продолжение (конец одной оси в начале другой по прямой) — не узел.
/// <para>
/// Пересечения сопоставляются с имеющимися узлами и подавленными (ближайшие с общими улицами): узел следует за
/// осями; автоматический без пересечения удаляется, созданный вручную остаётся как есть; пересечение без узла и без
/// подавления — новый автоматический узел.
/// </para>
/// </summary>
public static class AutoJunctions
{
    /// <summary>Пересечение осей: точка и улицы, которые в ней сходятся.</summary>
    public sealed record Crossing(Vec2 Point, IReadOnlyList<string> RoadIds);

    /// <summary>Все пересечения осей улиц <paramref name="axes"/> (id → ось), без проездов.</summary>
    public static List<Crossing> Find(IReadOnlyDictionary<string, Path2> axes)
    {
        var ids = axes.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        var boxes = ids.ToDictionary(id => id, id => axes[id].Bounds.Expand(JunctionGenerator.PointTolerance));
        var clusters = new List<(Vec2 Point, List<string> Roads)>();
        for (var i = 0; i < ids.Count; i++)
        {
            for (var k = i + 1; k < ids.Count; k++)
            {
                var (a, b) = (ids[i], ids[k]);
                if (!Overlap(boxes[a], boxes[b]))
                {
                    continue;
                }

                foreach (var p in JunctionGenerator.IntersectionPoints(axes[a], axes[b]).Where(p => !Continuation(axes[a], axes[b], p)))
                {
                    var c = clusters.FindIndex(x => x.Point.DistanceTo(p) <= JunctionGenerator.PointTolerance);
                    if (c < 0)
                    {
                        clusters.Add((p, new List<string> { a, b }));
                        continue;
                    }

                    foreach (var id in new[] { a, b }.Where(id => !clusters[c].Roads.Contains(id)))
                    {
                        clusters[c].Roads.Add(id);
                    }
                }
            }
        }

        return clusters.Select(c => new Crossing(c.Point, c.Roads)).ToList();
    }

    /// <summary>
    /// Сверка узлов <paramref name="junctions"/> и подавленных <paramref name="suppressed"/> с осями
    /// <paramref name="axes"/> (улицы без проездов). Новые узлы — радиус <paramref name="radius"/>, id — из
    /// <paramref name="newId"/>.
    /// </summary>
    public static AutoJunctionChanges Sync(
        IReadOnlyDictionary<string, Path2> axes, IReadOnlyList<Junction> junctions, IReadOnlyList<SuppressedJunction> suppressed, double radius, Func<string> newId)
    {
        var crossings = Find(axes);

        // Кандидаты: (узел или подавленный, пересечение) с двумя и более общими улицами — ближайшие первыми.
        var holders = junctions.Select(j => (Junction: (Junction?)j, Ghost: (SuppressedJunction?)null, j.RoadIds, j.Point))
            .Concat(suppressed.Select(g => (Junction: (Junction?)null, Ghost: (SuppressedJunction?)g, g.RoadIds, g.Point)))
            .ToList();
        var pairs = new List<(int Holder, int Crossing, double Distance)>();
        for (var h = 0; h < holders.Count; h++)
        {
            for (var c = 0; c < crossings.Count; c++)
            {
                if (holders[h].RoadIds.Count(crossings[c].RoadIds.Contains) >= 2)
                {
                    pairs.Add((h, c, holders[h].Point.DistanceTo(crossings[c].Point)));
                }
            }
        }

        var holderOf = new Dictionary<int, int>();
        var crossingOf = new Dictionary<int, int>();
        foreach (var (h, c, _) in pairs.OrderBy(p => p.Distance).ThenBy(p => holders[p.Holder].Junction is null ? 1 : 0))
        {
            if (!holderOf.ContainsKey(h) && !crossingOf.ContainsKey(c))
            {
                holderOf[h] = c;
                crossingOf[c] = h;
            }
        }

        var added = new List<Junction>();
        var updated = new List<Junction>();
        var removed = new List<Junction>();
        var ghosts = new List<SuppressedJunction>();
        for (var h = 0; h < holders.Count; h++)
        {
            var (junction, ghost, _, _) = holders[h];
            var matched = holderOf.TryGetValue(h, out var c) ? crossings[c] : null;
            if (ghost is not null)
            {
                // Подавление следует за осями; оси разошлись — забывается.
                if (matched is not null)
                {
                    ghosts.Add(new SuppressedJunction(matched.RoadIds, matched.Point));
                }
            }
            else if (junction is { IsAuto: true })
            {
                if (matched is null)
                {
                    removed.Add(junction);
                }
                else if (Follow(junction, matched) is { } moved)
                {
                    updated.Add(moved);
                }
            }
        }

        for (var c = 0; c < crossings.Count; c++)
        {
            if (!crossingOf.ContainsKey(c))
            {
                added.Add(new Junction(newId(), crossings[c].Point, crossings[c].RoadIds.ToArray(), radius) { IsAuto = true });
            }
        }

        return new AutoJunctionChanges(added, updated, removed, ghosts);
    }

    /// <summary>Автоматический узел на новом месте и с новым составом улиц; не изменился — <c>null</c>.</summary>
    private static Junction? Follow(Junction junction, Crossing crossing)
    {
        var roads = junction.RoadIds.Where(crossing.RoadIds.Contains).Concat(crossing.RoadIds.Where(id => !junction.RoadIds.Contains(id))).ToArray();
        var lost = junction.RoadIds.Any(id => !crossing.RoadIds.Contains(id));
        var moved = junction.Point.DistanceTo(crossing.Point) > Tolerance.Eps;
        if (!moved && roads.SequenceEqual(junction.RoadIds))
        {
            return null;
        }

        // Улица ушла из узла — номера ветвей сдвинулись: свои радиусы углов и повороты трамвая сбрасываются.
        return lost
            ? junction with { Point = crossing.Point, RoadIds = roads, CornerRadii = new Dictionary<string, double>(), TramTurns = Array.Empty<TramTurn>() }
            : junction with { Point = crossing.Point, RoadIds = roads };
    }

    /// <summary>Прямое продолжение: точка — конец одной оси и начало (конец) другой, направления по одной прямой.</summary>
    private static bool Continuation(Path2 a, Path2 b, Vec2 p)
    {
        Vec2? Out(Path2 path)
        {
            if (path.Start.DistanceTo(p) <= JunctionGenerator.PointTolerance)
            {
                return path.TangentAt(0);
            }

            if (path.End.DistanceTo(p) <= JunctionGenerator.PointTolerance)
            {
                return path.TangentAt(path.Length) * -1;
            }

            return null;
        }

        if (Out(a) is not { } da || Out(b) is not { } db)
        {
            return false;
        }

        var angle = Math.Acos(Math.Max(-1, Math.Min(1, da.Dot(db))));
        return Math.Abs(angle - Math.PI) <= JunctionGenerator.StraightTolerance;
    }

    private static bool Overlap(BBox a, BBox b) => a.MinX <= b.MaxX && b.MinX <= a.MaxX && a.MinY <= b.MaxY && b.MinY <= a.MaxY;
}
