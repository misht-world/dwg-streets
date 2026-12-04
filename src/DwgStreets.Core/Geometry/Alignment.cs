using System;

namespace DwgStreets.Core.Geometry;

/// <summary>Положение точки относительно оси по длине.</summary>
public enum StationPosition
{
    /// <summary>Проекция до начала оси.</summary>
    Before,

    /// <summary>Проекция в пределах оси.</summary>
    Within,

    /// <summary>Проекция за концом оси.</summary>
    After,
}

/// <summary>Пикет и смещение точки относительно оси. Смещение &gt; 0 — слева по ходу пикетажа.</summary>
public readonly record struct StationOffset(double Station, double Offset, Vec2 AxisPoint, StationPosition Position);

/// <summary>
/// Ось дороги с пикетажем. Пикет = <see cref="StationStart"/> + расстояние вдоль оси от её начала.
/// </summary>
public sealed class Alignment
{
    public Alignment(Path2 path, double stationStart = 0)
    {
        Path = path;
        StationStart = stationStart;
    }

    public Path2 Path { get; }

    public double StationStart { get; }

    public double Length => Path.Length;

    public double StationEnd => StationStart + Length;

    public bool Contains(double station) =>
        station >= StationStart - Tolerance.Eps && station <= StationEnd + Tolerance.Eps;

    /// <summary>Точка на пикете <paramref name="station"/> со смещением <paramref name="offset"/> (влево — плюс).</summary>
    public Vec2 PointAt(double station, double offset = 0)
    {
        var s = ToDistance(station);
        return Path.PointAt(s) + (Path.TangentAt(s).PerpLeft * offset);
    }

    /// <summary>Единичное направление оси на пикете.</summary>
    public Vec2 DirectionAt(double station) => Path.TangentAt(ToDistance(station));

    /// <summary>Ближайшая точка оси: пикет и знаковое смещение.</summary>
    public StationOffset Project(Vec2 p)
    {
        var bestIndex = 0;
        var bestLocal = 0.0;
        var bestDist = double.PositiveInfinity;
        var segments = Path.Segments;
        for (var i = 0; i < segments.Count; i++)
        {
            var local = segments[i].ClosestParameter(p);
            var dist = segments[i].PointAt(local).DistanceTo(p);
            if (dist < bestDist - Tolerance.Eps)
            {
                bestIndex = i;
                bestLocal = local;
                bestDist = dist;
            }
        }

        var seg = segments[bestIndex];
        var foot = seg.PointAt(bestLocal);
        var tangent = seg.TangentAt(bestLocal);
        var along = (p - foot).Dot(tangent);
        var distance = Path.SegmentStart(bestIndex) + bestLocal;

        var position = StationPosition.Within;
        if (distance <= Tolerance.Eps && along < -Tolerance.Eps)
        {
            position = StationPosition.Before;
        }
        else if (distance >= Length - Tolerance.Eps && along > Tolerance.Eps)
        {
            position = StationPosition.After;
        }

        var offset = bestDist <= Tolerance.Eps ? 0 : Math.Sign(tangent.Cross(p - foot)) * bestDist;
        return new StationOffset(StationStart + distance, offset, foot, position);
    }

    private double ToDistance(double station)
    {
        if (!Contains(station))
        {
            throw new ArgumentOutOfRangeException(
                nameof(station), station, $"Пикет вне оси [{StationStart}; {StationEnd}].");
        }

        return Math.Max(0, Math.Min(Length, station - StationStart));
    }
}
