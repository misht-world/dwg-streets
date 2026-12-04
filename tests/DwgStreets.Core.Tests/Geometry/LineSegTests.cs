using DwgStreets.Core.Geometry;
using Xunit;

namespace DwgStreets.Core.Tests.Geometry;

public class LineSegTests
{
    private readonly LineSeg _line = new(new Vec2(0, 0), new Vec2(10, 0));

    [Fact]
    public void LengthPointTangent()
    {
        Near.Equal(10, _line.Length);
        Near.Equal(new Vec2(4, 0), _line.PointAt(4));
        Near.Equal(new Vec2(1, 0), _line.TangentAt(4));
        Near.Equal(new Vec2(0, 1), _line.LeftNormalAt(4));
    }

    [Fact]
    public void OffsetLeftIsPositive()
    {
        var left = _line.Offset(3);
        Near.Equal(new Vec2(0, 3), left.Start);
        Near.Equal(new Vec2(10, 3), left.End);

        var right = _line.Offset(-2);
        Near.Equal(new Vec2(0, -2), right.Start);
    }

    [Theory]
    [InlineData(5, 7, 5)]
    [InlineData(-3, 1, 0)]
    [InlineData(14, -1, 10)]
    public void ClosestParameterIsClamped(double x, double y, double expected) =>
        Near.Equal(expected, _line.ClosestParameter(new Vec2(x, y)));

    [Fact]
    public void SubAndReversed()
    {
        var sub = _line.Sub(2, 5);
        Near.Equal(new Vec2(2, 0), sub.Start);
        Near.Equal(new Vec2(5, 0), sub.End);

        var rev = _line.Reversed();
        Near.Equal(new Vec2(10, 0), rev.Start);
        Near.Equal(new Vec2(-1, 0), rev.TangentAt(0));
    }

    [Fact]
    public void ZeroLengthThrows() =>
        Assert.Throws<GeometryException>(() => new LineSeg(new Vec2(1, 1), new Vec2(1, 1 + 1e-7)));
}
