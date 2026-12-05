using System;
using DwgStreets.Core.Geometry;
using Xunit;

namespace DwgStreets.Core.Tests.Geometry;

public class Vec2Tests
{
    [Fact]
    public void Arithmetic()
    {
        var a = new Vec2(1, 2);
        var b = new Vec2(3, -1);
        Assert.Equal(new Vec2(4, 1), a + b);
        Assert.Equal(new Vec2(-2, 3), a - b);
        Assert.Equal(new Vec2(2, 4), a * 2);
        Assert.Equal(new Vec2(2, 4), 2 * a);
        Assert.Equal(new Vec2(0.5, 1), a / 2);
        Assert.Equal(1.0, a.Dot(b));
        Assert.Equal(-7.0, a.Cross(b));
    }

    [Fact]
    public void PerpLeftRotatesCounterClockwise()
    {
        Assert.Equal(new Vec2(0, 1), new Vec2(1, 0).PerpLeft);
        Assert.True(new Vec2(1, 0).Cross(new Vec2(1, 0).PerpLeft) > 0);
    }

    [Fact]
    public void NormalizedAndAngle()
    {
        Near.Equal(new Vec2(0.6, 0.8), new Vec2(3, 4).Normalized());
        Near.Equal(Math.PI / 2, new Vec2(0, 5).Angle);
        Near.Equal(new Vec2(0, 1), Vec2.FromAngle(Math.PI / 2));
    }

    [Fact]
    public void NormalizingZeroVectorThrows() =>
        Assert.Throws<GeometryException>(() => new Vec2(1e-9, 0).Normalized());

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-Math.PI / 2, 3 * Math.PI / 2)]
    [InlineData(5 * Math.PI, Math.PI)]
    [InlineData(2 * Math.PI, 0)]
    public void AngleNormalization(double input, double expected) =>
        Near.Equal(expected, Angles.Normalize(input), 1e-12);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3 * Math.PI / 2, -Math.PI / 2)]
    [InlineData(-Math.PI, Math.PI)]
    [InlineData(Math.PI / 3, Math.PI / 3)]
    public void SignedAngleNormalization(double input, double expected) =>
        Near.Equal(expected, Angles.NormalizeSigned(input), 1e-12);
}
