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
    [Fact]
    public void TwoArcsRampOnLineIsReverseCurveTangentAtEnds()
    {
        var f = new PiecewiseLinear(new[] { (20.0, 3.0), (40.0, 6.0) });
        var v = VariableOffset.Build(Straight, f, TransitionShape.TwoArcs)!;
        Assert.Equal(4, v.Segments.Count); // прямая, дуга, дуга, прямая
        var first = Assert.IsType<ArcSeg>(v.Segments[1]);
        var second = Assert.IsType<ArcSeg>(v.Segments[2]);
        var radius = VariableOffset.TwoArcsRadius(20, 3);
        Near.Equal((400 + 9) / 12.0, radius);
        Near.Equal(radius, first.Radius);
        Near.Equal(radius, second.Radius);
        Assert.Equal(-first.Sign, second.Sign);
        Near.Equal(new Vec2(20, 3), first.Start);
        Near.Equal(new Vec2(30, 4.5), first.End);
        Near.Equal(new Vec2(40, 6), second.End);

        // Касательные: на концах вдоль оси, в перегибе — без излома.
        Near.Equal(new Vec2(1, 0), first.StartTangent);
        Near.Equal(new Vec2(1, 0), second.EndTangent);
        Near.Equal(first.EndTangent, second.StartTangent);
    }

    [Fact]
    public void ShortRampStaysStraight()
    {
        // Длина 5 м меньше двойного сдвига 2·3 м — S-кривая загнулась бы назад.
        var f = new PiecewiseLinear(new[] { (20.0, 3.0), (25.0, 6.0) });
        var v = VariableOffset.Build(Straight, f, TransitionShape.TwoArcs)!;
        Assert.Equal(3, v.Segments.Count);
        Assert.IsType<LineSeg>(v.Segments[1]);
    }

    [Fact]
    public void TwoArcsRampAcrossAxisJointAndOnArcFollowsProfile()
    {
        var axis = Path2Tests.LineArcLine();
        // Отгон 3 → 6 м с прямой на дугу (40 … 80), дуга начинается на 50.
        var f = new PiecewiseLinear(new[] { (40.0, 3.0), (80.0, 6.0) });
        var v = VariableOffset.Build(axis, f, TransitionShape.TwoArcs)!;
        var alignment = new Alignment(axis);
        var radius = VariableOffset.TwoArcsRadius(40, 3);
        double Expected(double x) => x <= 40 ? 3
            : x >= 80 ? 6
            : x <= 60 ? 3 + radius - Math.Sqrt((radius * radius) - ((x - 40) * (x - 40)))
            : 6 - (radius - Math.Sqrt((radius * radius) - ((80 - x) * (80 - x))));
        foreach (var t in Enumerable.Range(0, 41).Select(i => i / 40.0))
        {
            var so = alignment.Project(v.PointAt(v.Length * t));
            Near.Equal(Expected(so.Station), so.Offset, 0.01);
        }
    }

    [Fact]
    public void RoundedRampIsArcLineArcWithGivenRadius()
    {
        // Отгон 0 → 3 м на 60 м, R 100 м (две дуги вписались бы с R 300.75).
        var f = new PiecewiseLinear(new[] { (20.0, 0.0), (80.0, 3.0) });
        var v = VariableOffset.Build(Straight, f, 0, 100, rounded: new[] { new RoundedRamp(20, 80, 100) })!;
        Assert.Equal(5, v.Segments.Count); // прямая, дуга, прямая, дуга, прямая
        var first = Assert.IsType<ArcSeg>(v.Segments[1]);
        Assert.IsType<LineSeg>(v.Segments[2]);
        var second = Assert.IsType<ArcSeg>(v.Segments[3]);
        Near.Equal(100, first.Radius);
        Near.Equal(100, second.Radius);
        Assert.Equal(-first.Sign, second.Sign);
        Near.Equal(new Vec2(20, 0), first.Start);
        Near.Equal(new Vec2(80, 3), second.End);

        // Касательные без изломов, на концах — вдоль оси.
        Near.Equal(new Vec2(1, 0), first.StartTangent);
        Near.Equal(first.EndTangent, v.Segments[2].StartTangent);
        Near.Equal(v.Segments[2].EndTangent, second.StartTangent);
        Near.Equal(new Vec2(1, 0), second.EndTangent);
    }

    [Fact]
    public void RoundedRampTooLargeRadiusBecomesTwoArcs()
    {
        var f = new PiecewiseLinear(new[] { (20.0, 0.0), (80.0, 3.0) });
        var v = VariableOffset.Build(Straight, f, 0, 100, rounded: new[] { new RoundedRamp(20, 80, 1000) })!;
        Assert.Equal(4, v.Segments.Count);
        Near.Equal(VariableOffset.TwoArcsRadius(60, 3), Assert.IsType<ArcSeg>(v.Segments[1]).Radius);
        Near.Equal(60, VariableOffset.RequiredLength(3, VariableOffset.TwoArcsRadius(60, 3)));
    }

    [Fact]
    public void RoundedRampAppliesOnlyToWholeRamp()
    {
        var f = new PiecewiseLinear(new[] { (20.0, 0.0), (80.0, 3.0) });
        var v = VariableOffset.Build(Straight, f, 0, 100, rounded: new[] { new RoundedRamp(25, 80, 100) })!;
        Assert.Equal(3, v.Segments.Count);
        Assert.IsType<LineSeg>(v.Segments[1]);
    }
}
