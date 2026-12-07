using SimpleRoad.Core.Geometry;
using Xunit;

namespace SimpleRoad.Core.Tests;

internal static class Near
{
    public static void Equal(double expected, double actual, double tol = Tolerance.Eps) =>
        Assert.True(System.Math.Abs(expected - actual) <= tol, $"Ожидалось {expected}, получено {actual}.");

    public static void Equal(Vec2 expected, Vec2 actual, double tol = Tolerance.Eps) =>
        Assert.True(expected.AlmostEquals(actual, tol), $"Ожидалось {expected}, получено {actual}.");
}
