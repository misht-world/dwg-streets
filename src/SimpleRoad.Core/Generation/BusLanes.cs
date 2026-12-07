using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;

namespace SimpleRoad.Core.Generation;

/// <summary>
/// Разметка выделенной полосы ОТ (пользователь, 2026-12-07): только буква «А» — в начале каждого участка полной
/// ширины полосы и после каждого перекрёстка, по середине полосы, низом к водителю. Высота 5 м; ширина и отступ —
/// <see cref="MarkingStyle"/> (не сверены). Линия полосы ОТ — на своём слое (<see cref="OutputLayer.LaneBus"/>).
/// </summary>
public static class BusLanes
{
    /// <summary>Места букв: низ буквы (середина полосы) и направление движения.</summary>
    public static IReadOnlyList<(Vec2 Base, Vec2 Direction)> Places(Path2 main, CrossSection cs, IReadOnlyList<JunctionArms>? junctions, MarkingStyle style)
    {
        var zones = Zones(main, junctions);
        var h = style.BusLetterHeight;
        var result = new List<(Vec2, Vec2)>();
        foreach (var slot in cs.Left.Concat(cs.Right).Where(x => x.Type == ElementType.Carriageway && x.Attr.Lane?.Usage == LaneUsage.BusDedicated))
        {
            var dir = slot.Side == Side.Right ? 1.0 : -1.0;
            foreach (var (a, b) in FullWidth(slot, main.Length))
            {
                // Начало участка по ходу и выезды из узлов на участке; попавшее в зону узла — за неё.
                var candidates = new List<double> { dir > 0 ? a : b };
                candidates.AddRange(zones.Where(z => z.Lo < b && z.Hi > a).Select(z => dir > 0 ? z.Hi : z.Lo));
                var placed = new List<double>();
                foreach (var c in candidates)
                {
                    var p = c;
                    for (var guard = 0; guard < zones.Count; guard++)
                    {
                        var inside = zones.Where(z => p > z.Lo + Tolerance.Eps && p < z.Hi - Tolerance.Eps).ToList();
                        if (inside.Count == 0)
                        {
                            break;
                        }

                        p = dir > 0 ? inside[0].Hi : inside[0].Lo;
                    }

                    var from = p + (dir * style.BusLetterGap);
                    var to = from + (dir * h);
                    var (lo, hi) = (Math.Min(from, to), Math.Max(from, to));
                    if (lo < a - Tolerance.Eps || hi > b + Tolerance.Eps || zones.Any(z => z.Lo < hi && z.Hi > lo) || placed.Any(x => Math.Abs(x - from) < h))
                    {
                        continue;
                    }

                    placed.Add(from);
                    var center = (slot.InnerOffset.At(from) + slot.OuterOffset.At(from)) / 2;
                    result.Add((main.PointAt(from) + (main.TangentAt(from).PerpLeft * center), main.TangentAt(from) * dir));
                }
            }
        }

        return result;
    }

    internal static void Apply(Path2 main, CrossSection cs, IReadOnlyList<JunctionArms>? junctions, List<OutputCurve> output, MarkingStyle style)
    {
        foreach (var (at, dir) in Places(main, cs, junctions, style))
        {
            output.AddRange(Letter(at, dir, style));
        }
    }

    /// <summary>Буква «А»: две ноги к вершине и перекладина — линии с шириной стержня стрелки.</summary>
    public static IEnumerable<OutputCurve> Letter(Vec2 at, Vec2 direction, MarkingStyle style)
    {
        var forward = direction.Normalized();
        var right = -forward.PerpLeft;
        var (h, w) = (style.BusLetterHeight, style.BusLetterWidth);
        Vec2 P(double x, double y) => at + (right * x) + (forward * y);
        var bar = 0.35 * h;
        var half = w / 2 * (1 - (bar / h));
        foreach (var (p, q) in new[] { (P(-w / 2, 0), P(0, h)), (P(w / 2, 0), P(0, h)), (P(-half, bar), P(half, bar)) })
        {
            yield return new OutputCurve(new Path2(new Segment[] { new LineSeg(p, q) }), OutputLayer.Marking, RoadGenerator.Roles.BusLetter) { Width = style.ArrowStem };
        }
    }

    /// <summary>Участки, где полоса полной ширины (без отгонов), по оси.</summary>
    private static List<(double A, double B)> FullWidth(Slot slot, double length)
    {
        var xs = new[] { 0.0, length }.Concat(slot.Width.BreaksWithin(0, length)).Distinct().OrderBy(x => x).ToList();
        var pieces = new List<(double A, double B, double W0, double W1)>();
        for (var i = 1; i < xs.Count; i++)
        {
            if (xs[i] - xs[i - 1] > Tolerance.Eps)
            {
                pieces.Add((xs[i - 1], xs[i], slot.Width.Right(xs[i - 1]), slot.Width.Left(xs[i])));
            }
        }

        var max = pieces.Count == 0 ? 0 : pieces.Max(p => Math.Max(p.W0, p.W1));
        var result = new List<(double A, double B)>();
        foreach (var p in pieces.Where(p => max > Tolerance.Eps && Math.Min(p.W0, p.W1) >= max - 1e-6))
        {
            if (result.Count > 0 && Math.Abs(result[result.Count - 1].B - p.A) <= Tolerance.Eps)
            {
                result[result.Count - 1] = (result[result.Count - 1].A, p.B);
            }
            else
            {
                result.Add((p.A, p.B));
            }
        }

        return result;
    }

    /// <summary>Зоны узлов по оси улицы: от точки узла на длину обрезки в обе стороны.</summary>
    private static List<(double Lo, double Hi)> Zones(Path2 main, IReadOnlyList<JunctionArms>? junctions)
    {
        var zones = new List<(double Lo, double Hi)>();
        foreach (var j in junctions ?? Array.Empty<JunctionArms>())
        {
            var (s, offset, _) = OffsetProfile.Project(main, j.Point);
            if (Math.Abs(offset) > JunctionGenerator.PointTolerance)
            {
                continue;
            }

            var back = j.Reach.TryGetValue(-1, out var r0) ? r0 : (s <= Tolerance.Eps ? 0 : main.Length);
            var ahead = j.Reach.TryGetValue(1, out var r1) ? r1 : (s >= main.Length - Tolerance.Eps ? 0 : main.Length);
            zones.Add((s - back, s + ahead));
        }

        return zones;
    }
}
