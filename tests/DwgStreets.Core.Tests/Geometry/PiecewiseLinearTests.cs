using System;
using DwgStreets.Core.Geometry;
using Xunit;

namespace DwgStreets.Core.Tests.Geometry;

public class PiecewiseLinearTests
{
    [Fact]
    public void ZeroAndConstant()
    {
        Assert.Equal(0, PiecewiseLinear.Zero.At(10));
        Assert.True(PiecewiseLinear.Zero.IsZero);
        Assert.Equal(3.5, PiecewiseLinear.Constant(3.5).At(-100));
        Assert.Equal(3.5, PiecewiseLinear.Constant(3.5).At(1e6));
    }

    [Fact]
    public void TrapezoidInterpolates()
    {
        var f = PiecewiseLinear.Trapezoid(10, 20, 50, 60, 3);
        Assert.Equal(0, f.At(5));
        Near.Equal(1.5, f.At(15));
        Assert.Equal(3, f.At(35));
        Near.Equal(1.5, f.At(55));
        Assert.Equal(0, f.At(70));
        Assert.True(f.IsZeroOn(60, 100));
        Assert.False(f.IsZeroOn(0, 15));
    }

    [Fact]
    public void JumpHasLeftAndRightValues()
    {
        var f = PiecewiseLinear.Trapezoid(10, 10, 50, 50, 3);
        Assert.Equal(0, f.Left(10));
        Assert.Equal(3, f.Right(10));
        Assert.Equal(3, f.Left(50));
        Assert.Equal(0, f.Right(50));
        Assert.True(f.HasJumpAt(10));
        Assert.False(f.HasJumpAt(30));
    }

    [Fact]
    public void AddSubtractScale()
    {
        var f = PiecewiseLinear.Constant(2) + PiecewiseLinear.Trapezoid(0, 10, 20, 30, 4);
        Near.Equal(4, f.At(5));
        Near.Equal(6, f.At(15));
        var g = f - PiecewiseLinear.Constant(2);
        Near.Equal(2, g.At(5));
        Near.Equal(-12, (f * -2).At(15));
    }

    [Fact]
    public void MinInsertsCrossing()
    {
        // Рост 0→4 на [0, 40] против константы 2: излом в x = 20.
        var ramp = new PiecewiseLinear(new[] { (0.0, 0.0), (40.0, 4.0) });
        var m = PiecewiseLinear.Min(ramp, PiecewiseLinear.Constant(2));
        Near.Equal(1, m.At(10));
        Near.Equal(2, m.At(20));
        Near.Equal(2, m.At(30));
        Assert.Contains(m.Points, p => Tolerance.AreEqual(p.X, 20));
    }

    [Fact]
    public void ClampNonNegative()
    {
        var f = new PiecewiseLinear(new[] { (0.0, -2.0), (40.0, 2.0) }).ClampNonNegative();
        Assert.Equal(0, f.At(0));
        Assert.Equal(0, f.At(20));
        Near.Equal(1, f.At(30));
    }

    [Fact]
    public void RedundantPointsAreRemoved()
    {
        var f = new PiecewiseLinear(new[] { (0.0, 1.0), (10.0, 2.0), (20.0, 3.0), (30.0, 3.0), (40.0, 3.0) });
        Assert.Equal(new[] { (0.0, 1.0), (20.0, 3.0) }, f.Points);
    }

    [Fact]
    public void ParallelKeepsTheDistanceAcrossASlope()
    {
        // Ступень 0 → 10 на 10 м (45°): параллель на 2 — по нормали к каждому куску, углы «в ус».
        var f = new PiecewiseLinear(new[] { (0.0, 0.0), (10.0, 10.0) });
        var p = PiecewiseLinear.Parallel(f, PiecewiseLinear.Constant(2));
        Near.Equal(2, p.At(-5));
        Near.Equal(12, p.At(20));
        Near.Equal(5 + (2 * Math.Sqrt(2)), p.At(5));

        // Расстояние от точки параллели до наклонного куска — ровно 2.
        var y = p.At(5);
        Near.Equal(2, Math.Abs(y - 5) / Math.Sqrt(2));

        // Углы: пересечение y = 2 с y = x + 2√2 и y = 12 с той же прямой.
        Near.Equal(2, p.At(2 - (2 * Math.Sqrt(2))));
        Near.Equal(12, p.At(12 - (2 * Math.Sqrt(2))));
    }

    [Fact]
    public void ParallelOfAFlatFunctionIsASumAndJumpsStay()
    {
        var f = PiecewiseLinear.Trapezoid(10, 10, 30, 30, 4);
        var p = PiecewiseLinear.Parallel(f, PiecewiseLinear.Constant(1));
        Assert.Equal(1, p.Left(10));
        Assert.Equal(5, p.Right(10));
        Assert.Equal(5, p.Left(30));
        Assert.Equal(1, p.Right(30));
        Assert.Equal(3, PiecewiseLinear.Parallel(PiecewiseLinear.Zero, PiecewiseLinear.Constant(3)).At(7));
    }

    [Fact]
    public void ParallelDistanceInvertsParallel()
    {
        var f = new PiecewiseLinear(new[] { (0.0, 0.0), (10.0, 7.0), (40.0, 7.0), (50.0, 0.0) });
        foreach (var d in new[] { -3.5, 0.75, 4.0 })
        {
            var p = PiecewiseLinear.Parallel(f, PiecewiseLinear.Constant(d));
            foreach (var x in new[] { -5.0, 3.0, 9.9, 10.1, 25.0, 45.0, 60.0 })
            {
                Near.Equal(d, PiecewiseLinear.ParallelDistance(f, x, p.At(x)), 1e-7);
            }
        }
    }
}
