using System;

namespace DwgStreets.Core.Geometry;

/// <summary>Операции с углами (радианы, отсчёт от оси X против часовой стрелки).</summary>
public static class Angles
{
    public const double TwoPi = 2 * Math.PI;

    /// <summary>Приводит угол к диапазону [0, 2π).</summary>
    public static double Normalize(double angle)
    {
        var a = angle % TwoPi;
        if (a < 0)
        {
            a += TwoPi;
        }

        return a >= TwoPi ? 0 : a;
    }
}
