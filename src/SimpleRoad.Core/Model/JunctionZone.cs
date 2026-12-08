using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;

namespace SimpleRoad.Core.Model;

/// <summary>
/// Зона перекрёстка по основной оси улицы, м: <see cref="At"/> — точка узла, [<see cref="From"/>, <see cref="To"/>] —
/// где кончаются обрезки узла. Вычисляется при перестроении (<see cref="Of"/>) и хранится с улицей: по ней обход
/// остановки у перекрёстка идёт без изгиба до узла (<see cref="Generation.Attached.Displacement"/>) — так же и при
/// проекции правленых осей элементов.
/// </summary>
public sealed record JunctionZone(double From, double At, double To)
{
    /// <summary>Зоны узлов улицы <paramref name="roadId"/> по их геометрии (обрезкам ветвей), по порядку вдоль оси.</summary>
    public static IReadOnlyList<JunctionZone> Of(string roadId, double length, IEnumerable<JunctionGeometry> junctions)
    {
        var zones = new List<JunctionZone>();
        foreach (var g in junctions)
        {
            if (!g.Trims.TryGetValue(roadId, out var trim))
            {
                continue;
            }

            var at = trim.D0;
            var back = trim.Arms.TryGetValue(-1, out var b) ? b.Reach : 0;
            var ahead = trim.Arms.TryGetValue(1, out var a) ? a.Reach : 0;
            zones.Add(new JunctionZone(Math.Max(0, at - back), at, Math.Min(length, at + ahead)));
        }

        return zones.OrderBy(z => z.At).ToList();
    }

    /// <summary>Те же зоны (с точностью до допуска геометрии) — улицу не нужно перезаписывать.</summary>
    public static bool Same(IReadOnlyList<JunctionZone> a, IReadOnlyList<JunctionZone> b) =>
        a.Count == b.Count && a.Zip(b, (x, y) =>
            Geometry.Tolerance.AreEqual(x.From, y.From) && Geometry.Tolerance.AreEqual(x.At, y.At) && Geometry.Tolerance.AreEqual(x.To, y.To)).All(s => s);
}
