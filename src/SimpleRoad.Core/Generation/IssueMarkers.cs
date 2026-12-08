using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Geometry;

namespace SimpleRoad.Core.Generation;

/// <summary>
/// Маркеры проблем на слое проверок (SPEC §7, этап 6): кружок R 1,5 м; внутри «!» — предупреждение, «i» — сведение
/// (обрыв). Маркеры в блоке своей улицы или узла: исправили — при перестроении маркер исчез. Слой не печатается.
/// </summary>
public static class IssueMarkers
{
    /// <summary>Радиус кружка, м.</summary>
    public const double Radius = 1.5;

    /// <summary>Толщина штрихов знака внутри, м.</summary>
    private const double Stroke = 0.25;

    /// <summary>
    /// Маркеры проблем: место — точка проблемы (<see cref="Issue.Place"/>), без места — <paramref name="fallback"/>
    /// (точка узла); нет и его — маркера нет (проблема только в списке). В одной точке — один маркер.
    /// </summary>
    public static List<OutputCurve> Draw(IEnumerable<Issue> issues, Path2? axis, Vec2? fallback = null)
    {
        var result = new List<OutputCurve>();
        var placed = new List<(Vec2 At, IssueLevel Level)>();
        foreach (var issue in issues)
        {
            if ((issue.Place(axis) ?? fallback) is not { } at)
            {
                continue;
            }

            var same = placed.FindIndex(p => p.At.DistanceTo(at) < Radius);
            if (same >= 0)
            {
                // Предупреждение важнее сведения в той же точке.
                if (placed[same].Level == IssueLevel.Info && issue.Level == IssueLevel.Warning)
                {
                    placed[same] = (placed[same].At, IssueLevel.Warning);
                }

                continue;
            }

            placed.Add((at, issue.Level));
        }

        foreach (var (at, level) in placed)
        {
            result.AddRange(Marker(at, level));
        }

        return result;
    }

    /// <summary>Кружок и знак: «!» — штрих сверху и точка снизу, «i» — точка сверху и штрих снизу.</summary>
    public static IEnumerable<OutputCurve> Marker(Vec2 at, IssueLevel level)
    {
        var up = new Vec2(0, 1);
        yield return Curve(new Path2(new Segment[] { new ArcSeg(at, Radius, 0, Math.PI), new ArcSeg(at, Radius, Math.PI, Math.PI) }));
        var (stem, dot) = level == IssueLevel.Warning ? ((-0.2, 0.9), (-0.8, -0.55)) : ((-0.9, 0.2), (0.55, 0.8));
        yield return Curve(Line(at + (up * stem.Item1), at + (up * stem.Item2))) with { Width = Stroke };
        yield return Curve(Line(at + (up * dot.Item1), at + (up * dot.Item2))) with { Width = Stroke };
    }

    private static Path2 Line(Vec2 a, Vec2 b) => new(new Segment[] { new LineSeg(a, b) });

    private static OutputCurve Curve(Path2 path) => new(path, OutputLayer.Check, RoadGenerator.Roles.Issue);
}
