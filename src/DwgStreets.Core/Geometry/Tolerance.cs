using System;

namespace DwgStreets.Core.Geometry;

/// <summary>
/// Единственное место, где задан допуск сравнения геометрии.
/// Все сравнения длин и координат в Core идут через эту константу.
/// </summary>
public static class Tolerance
{
    /// <summary>Допуск сравнения длин и координат, м.</summary>
    public const double Eps = 1e-6;

    public static bool IsZero(double value) => Math.Abs(value) <= Eps;

    public static bool AreEqual(double a, double b) => Math.Abs(a - b) <= Eps;
}
