using System;

namespace DwgStreets.Core.Geometry;

/// <summary>
/// Ручка радиуса скругления двух прямых (угол узла, кривая оси): стоит на середине дуги и ходит по биссектрисе.
/// Новый радиус — по проекции курсора на биссектрису; дуга остаётся касательной к обеим прямым.
/// </summary>
/// <param name="Vertex">Вершина угла — пересечение прямых.</param>
/// <param name="In">Направление первой прямой (к вершине), единичное.</param>
/// <param name="Out">Направление второй прямой (от вершины), единичное.</param>
public sealed record FilletHandle(Vec2 Vertex, Vec2 In, Vec2 Out)
{
    /// <summary>Наибольший угол поворота, при котором ручка имеет смысл (почти разворот — нет), рад.</summary>
    private const double MaxDeflection = Math.PI - 0.01;

    /// <summary>Угол поворота между прямыми, рад (0…π).</summary>
    public double Deflection => Math.Acos(Math.Max(-1, Math.Min(1, In.Dot(Out))));

    /// <summary>+1 — поворот влево (против часовой), −1 — вправо.</summary>
    public int Turn => In.Cross(Out) >= 0 ? 1 : -1;

    /// <summary>Биссектриса от вершины к центру дуги, единичная.</summary>
    public Vec2 Inward => (Out - In).Normalized();

    /// <summary>Расстояние от вершины до середины дуги на единицу радиуса.</summary>
    private double Rise => (1 / Math.Cos(Deflection / 2)) - 1;

    /// <summary>Ручка дуги <paramref name="arc"/>, касательной к двум прямым; поворот слишком мал или почти разворот — <c>null</c>.</summary>
    public static FilletHandle? Of(ArcSeg arc)
    {
        var deflection = Math.Abs(arc.Sweep);
        if (deflection < 1e-3 || deflection > MaxDeflection)
        {
            return null;
        }

        var tangentIn = arc.TangentAt(0);
        var vertex = arc.Start + (tangentIn * (arc.Radius * Math.Tan(deflection / 2)));
        return new FilletHandle(vertex, tangentIn, arc.TangentAt(arc.Length));
    }

    /// <summary>Касательная (от вершины до точки касания) при радиусе <paramref name="radius"/>.</summary>
    public double Tangent(double radius) => radius * Math.Tan(Deflection / 2);

    /// <summary>Положение ручки (середина дуги) при радиусе <paramref name="radius"/>.</summary>
    public Vec2 PointAt(double radius) => Vertex + (Inward * (radius * Rise));

    /// <summary>Радиус, при котором середина дуги — проекция <paramref name="p"/> на биссектрису (не меньше 0).</summary>
    public double RadiusAt(Vec2 p) => Math.Max(0, (p - Vertex).Dot(Inward)) / Rise;

    /// <summary>Дуга радиуса <paramref name="radius"/>: от касания с первой прямой до касания со второй.</summary>
    public ArcSeg Arc(double radius)
    {
        var t = Tangent(radius);
        return ArcSeg.FromBulge(Vertex - (In * t), Vertex + (Out * t), Turn * Math.Tan(Deflection / 4));
    }

    /// <summary>
    /// Радиус для ручки: округлён до шага <paramref name="step"/> (0 — без округления), не меньше шага (или
    /// <paramref name="min"/>, если он больше) и не больше <paramref name="max"/>.
    /// </summary>
    public static double Snap(double radius, double step, double min = 0, double max = double.PositiveInfinity)
    {
        var r = step > 0 ? Math.Round(radius / step, MidpointRounding.AwayFromZero) * step : radius;
        var low = Math.Max(min, step > 0 ? step : Tolerance.Eps);
        if (max < low)
        {
            return max;
        }

        return Math.Max(low, Math.Min(max, r));
    }

    /// <summary>
    /// Наибольший радиус, при котором точки касания остаются на отрезках от <paramref name="before"/> до вершины и от
    /// вершины до <paramref name="after"/> (концы соседних прямых), с запасом <paramref name="margin"/>.
    /// </summary>
    public double MaxRadius(Vec2 before, Vec2 after, double margin = 1e-3)
    {
        var room = Math.Min(Vertex.DistanceTo(before), Vertex.DistanceTo(after)) - margin;
        return room <= 0 ? 0 : room / Math.Tan(Deflection / 2);
    }

    /// <summary>
    /// Дуга полилинии между двумя прямыми: <paramref name="before"/> — начало прямой перед дугой, <paramref name="after"/> —
    /// конец прямой после неё. Ручка есть, только если прямые касаются дуги (скругление, а не произвольная дуга).
    /// </summary>
    public static FilletHandle? OfPolylineArc(Vec2 before, ArcSeg arc, Vec2 after, double angleTolerance = 1e-4)
    {
        if (Of(arc) is not { } handle || before.DistanceTo(arc.Start) < Tolerance.Eps || after.DistanceTo(arc.End) < Tolerance.Eps)
        {
            return null;
        }

        var lineIn = (arc.Start - before).Normalized();
        var lineOut = (after - arc.End).Normalized();
        return Math.Abs(lineIn.Cross(handle.In)) <= angleTolerance && lineIn.Dot(handle.In) > 0
            && Math.Abs(lineOut.Cross(handle.Out)) <= angleTolerance && lineOut.Dot(handle.Out) > 0
            ? handle
            : null;
    }
}
