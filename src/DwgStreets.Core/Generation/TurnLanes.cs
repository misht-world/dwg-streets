using System;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

/// <summary>Поворотная полоса у перекрёстка: правый поворот — у кромки, левый — у оси.</summary>
public enum TurnDirection
{
    Right,
    Left,
}

/// <summary>
/// Типовая поворотная полоса как уширение: полоса полной ширины длиной <c>length</c> от точки узла по ветви,
/// за ней отгон <c>taper</c> (сужение) — в сторону от узла. Ширина — как у соседней полосы проезжей части.
/// Правостороннее движение: на подходе к узлу полоса со стороны, по которой едут к узлу; «после» — со стороны отъезда.
/// Полоса начинается в точке узла: в зоне узла её обрезает перекрёсток, а закругление идёт уже от новой кромки.
/// </summary>
public static class TurnLanes
{
    /// <param name="junctionStation">Пикет точки узла на оси.</param>
    /// <param name="armDirection">+1 — ветвь идёт от узла в сторону роста пикета, −1 — убывания.</param>
    /// <param name="after">Полоса после узла (отъезд, разгон); иначе — перед узлом (подход).</param>
    public static Widening Make(Road road, double axisLength, double junctionStation, int armDirection, TurnDirection turn, bool after, double length, double taper, double radius = 0)
    {
        if (armDirection is not (1 or -1))
        {
            throw new ArgumentOutOfRangeException(nameof(armDirection));
        }

        if (!(length > 0) || taper < 0)
        {
            throw new GeometryException("Длина полосы должна быть больше нуля, отгон — не меньше нуля.");
        }

        // К узлу по ветви «+» едут против пикетажа (левая сторона), по ветви «−» — по пикетажу (правая).
        var approachSide = armDirection > 0 ? Side.Left : Side.Right;
        var side = after ? (approachSide == Side.Left ? Side.Right : Side.Left) : approachSide;

        var cs = CrossSection.Build(road, axisLength);
        var probe = Math.Max(0, Math.Min(axisLength, junctionStation - road.StationStart + armDirection));
        var lanes = cs.On(side)
            .Where(s => s.Type == ElementType.Carriageway && !s.IsSideRoad && s.Width.At(probe) > Tolerance.Eps)
            .ToList();
        if (lanes.Count == 0)
        {
            throw new GeometryException("На этой стороне ветви нет проезжей части.");
        }

        // Правый поворот — у кромки крайней проезжей части, левый — у оси, у ближайшей к оси.
        var outermostGroup = lanes[lanes.Count - 1].Group;
        var innermostGroup = lanes[0].Group;
        var neighbor = turn == TurnDirection.Right ? lanes.Last(s => s.Group == outermostGroup) : lanes.First(s => s.Group == innermostGroup);
        var index = cs.ElementIndexAt(neighbor, probe)
            ?? throw new GeometryException("Проезжая часть у узла добавлена событием — поворотную полосу к ней не добавить.");
        var width = neighbor.Width.At(probe);

        var total = length + taper;
        var (from, to, tIn, tOut) = armDirection > 0
            ? (junctionStation, junctionStation + total, 0.0, taper)
            : (junctionStation - total, junctionStation, taper, 0.0);
        var mode = turn == TurnDirection.Right ? WideningMode.LaneOuter : WideningMode.LaneInner;
        return new Widening(from, to, index, Math.Round(width, 3), tIn, tOut, mode) { Side = side, Radius = Math.Max(0, radius) };
    }
}
