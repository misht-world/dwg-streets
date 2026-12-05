using System;
using System.Linq;
using DwgStreets.Core.Geometry;
using Xunit;

namespace DwgStreets.Core.Tests.Geometry;

public class VariableOffsetTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(100, 0)) });

    [Fact]
    public void ConstantOffsetEqualsPathOffset()
    {
        var axis = Path2Tests.LineArcLine();
        var v = VariableOffset.Build(axis, PiecewiseLinear.Constant(5))!;
        var o = axis.Offset(5);
        Assert.Equal(o.Segments.Count, v.Segments.Count);
        Near.Equal(o.Length, v.Length);
        Assert.IsType<ArcSeg>(v.Segments[1]);
    }

    [Fact]
    public void LinearRampOnLineIsStraight()
    {
        var f = new PiecewiseLinear(new[] { (20.0, 3.0), (40.0, 6.0) });
        var v = VariableOffset.Build(Straight, f)!;
        Assert.Equal(3, v.Segments.Count);
        Near.Equal(new Vec2(0, 3), v.Start);
        Near.Equal(new Vec2(20, 3), v.Segments[1].Start);
        Near.Equal(new Vec2(40, 6), v.Segments[1].End);
        Near.Equal(new Vec2(100, 6), v.End);
    }

    [Fact]
    public void NegativeOffsetGoesRight()
    {
        var v = VariableOffset.Build(Straight, PiecewiseLinear.Constant(-2))!;
        Near.Equal(new Vec2(0, -2), v.Start);
    }

    [Fact]
    public void JumpAddsTransverseLine()
    {
        var f = PiecewiseLinear.Trapezoid(30, 30, 60, 60, 2) + PiecewiseLinear.Constant(3);
        var v = VariableOffset.Build(Straight, f)!;
        Assert.Equal(5, v.Segments.Count);
        Near.Equal(new Vec2(30, 3), v.Segments[1].Start);
        Near.Equal(new Vec2(30, 5), v.Segments[1].End);
    }

    [Fact]
    public void RampOnArcFollowsOffsetWithinTolerance()
    {
        var axis = Path2Tests.LineArcLine();
        // Отгон 3 → 6 м вдоль всей дуги (50 … 50 + 20π).
        var arcEnd = 50 + (20 * Math.PI);
        var f = new PiecewiseLinear(new[] { (50.0, 3.0), (arcEnd, 6.0) });
        var v = VariableOffset.Build(axis, f)!;
        var alignment = new Alignment(axis);
        foreach (var t in Enumerable.Range(0, 21).Select(i => i / 20.0))
        {
            var p = v.PointAt(v.Length * t);
            var so = alignment.Project(p);
            Near.Equal(f.At(so.Station), so.Offset, 0.01);
        }

        Assert.True(v.IsClosed == false);
        Near.Equal(new Vec2(90 - 6, 70), v.End);
    }

    [Fact]
    public void KinkedAxisIsTrimmedAtCorner()
    {
        var axis = Path2.FromBulgeVertices(new[] { new Vec2(0, 0), new Vec2(50, 0), new Vec2(50, 50) }, new double[] { 0, 0, 0 }, false);
        var v = VariableOffset.Build(axis, PiecewiseLinear.Constant(2))!;
        Assert.Equal(2, v.Segments.Count);
        Near.Equal(new Vec2(48, 2), v.Segments[0].End);
    }

    [Fact]
    public void SubRange()
    {
        var v = VariableOffset.Build(Straight, PiecewiseLinear.Constant(1), 20, 70)!;
        Near.Equal(new Vec2(20, 1), v.Start);
        Near.Equal(new Vec2(70, 1), v.End);
        Assert.Null(VariableOffset.Build(Straight, PiecewiseLinear.Constant(1), 20, 20));
    }

    [Fact]
    public void DegenerateArcThrows()
    {
        var axis = Path2Tests.LineArcLine();
        Assert.Throws<GeometryException>(() => VariableOffset.Build(axis, new PiecewiseLinear(new[] { (50.0, 0.0), (60.0, 45.0) })));
    }
}
