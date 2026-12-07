using System;
using SimpleRoad.Core.Geometry;
using Xunit;

namespace SimpleRoad.Core.Tests.Geometry;

public class Path2Tests
{
    /// <summary>Прямая 50 м → дуга R=40 на 90° влево → прямая 30 м (гладкие стыки).</summary>
    internal static Path2 LineArcLine()
    {
        var bulge = Math.Tan(Math.PI / 8);
        return Path2.FromBulgeVertices(
            new[] { new Vec2(0, 0), new Vec2(50, 0), new Vec2(90, 40), new Vec2(90, 70) },
            new[] { 0, bulge, 0, 0 },
            closed: false);
    }

    [Fact]
    public void FromBulgeVerticesBuildsLinesAndArcs()
    {
        var path = LineArcLine();
        Assert.Equal(3, path.Segments.Count);
        Assert.IsType<LineSeg>(path.Segments[0]);
        var arc = Assert.IsType<ArcSeg>(path.Segments[1]);
        Near.Equal(new Vec2(50, 40), arc.Center);
        Near.Equal(50 + (20 * Math.PI) + 30, path.Length);
        Assert.True(path.IsSmoothAt(1));
        Assert.True(path.IsSmoothAt(2));
    }

    [Fact]
    public void LocateAndPointAt()
    {
        var path = LineArcLine();
        Assert.Equal((0, 10.0), path.Locate(10));
        Assert.Equal(1, path.Locate(50).Index);
        Assert.Equal(2, path.Locate(path.Length).Index);
        Near.Equal(new Vec2(90, 70), path.PointAt(path.Length + 5));
        Near.Equal(new Vec2(0, 0), path.PointAt(-1));
        Near.Equal(new Vec2(50 + (40 * Math.Sin(Math.PI / 4)), 40 - (40 * Math.Cos(Math.PI / 4))), path.PointAt(50 + (10 * Math.PI)));
        Near.Equal(new Vec2(0, 1), path.TangentAt(path.Length - 1));
    }

    [Fact]
    public void ZeroLengthPartsAreSkipped()
    {
        var path = Path2.FromBulgeVertices(
            new[] { new Vec2(0, 0), new Vec2(10, 0), new Vec2(10, 0), new Vec2(20, 0) },
            new double[] { 0, 0.5, 0, 0 },
            closed: false);
        Assert.Equal(2, path.Segments.Count);
    }

    [Fact]
    public void ClosedPolylineAddsClosingSegment()
    {
        var path = Path2.FromBulgeVertices(
            new[] { new Vec2(0, 0), new Vec2(10, 0), new Vec2(10, 10) },
            new double[] { 0, 0, 0 },
            closed: true);
        Assert.Equal(3, path.Segments.Count);
        Assert.True(path.IsClosed);
    }

    [Fact]
    public void GapBetweenSegmentsThrows() =>
        Assert.Throws<GeometryException>(() => new Path2(new Segment[]
        {
            new LineSeg(new Vec2(0, 0), new Vec2(10, 0)),
            new LineSeg(new Vec2(10, 0.001), new Vec2(20, 0)),
        }));

    [Fact]
    public void OffsetOfSmoothPathIsContinuous()
    {
        var path = LineArcLine();
        foreach (var d in new[] { 7.0, -7.0, 20.0 })
        {
            var offset = path.Offset(d);
            Assert.Equal(3, offset.Segments.Count);
            Near.Equal(new Vec2(0, d), offset.Start);
            Near.Equal(new Vec2(90 - d, 70), offset.End);
            Near.Equal(40 - d, ((ArcSeg)offset.Segments[1]).Radius);
        }
    }

    [Fact]
    public void OffsetBeyondArcRadiusThrows() =>
        Assert.Throws<GeometryException>(() => LineArcLine().Offset(40));

    private static Path2 Kinked() => Path2.FromBulgeVertices(
        new[] { new Vec2(0, 0), new Vec2(10, 0), new Vec2(10, 10) },
        new double[] { 0, 0, 0 },
        closed: false);

    [Fact]
    public void OffsetInsideKinkIsTrimmed()
    {
        var inside = Kinked().Offset(1);
        Assert.Equal(2, inside.Segments.Count);
        Near.Equal(new Vec2(0, 1), inside.Start);
        Near.Equal(new Vec2(9, 1), inside.Segments[0].End);
        Near.Equal(new Vec2(9, 10), inside.End);
    }

    [Fact]
    public void OffsetOutsideKinkIsMitred()
    {
        var outside = Kinked().Offset(-1);
        Assert.Equal(2, outside.Segments.Count);
        Near.Equal(new Vec2(11, -1), outside.Segments[0].End);
        Near.Equal(new Vec2(11, 10), outside.End);
    }

    [Fact]
    public void OffsetKinkBetweenLineAndArc()
    {
        // Прямая на восток, затем под углом 90° дуга R=20 по часовой (из (10,0) на север, центр (30,0)).
        // Проверяем непрерывность и то, что концы лежат на нужных эквидистантах.
        var line = new LineSeg(new Vec2(0, 0), new Vec2(10, 0));
        var arc = new ArcSeg(new Vec2(30, 0), 20, Math.PI, -Math.PI / 2); // из (10,0) на север по часовой
        var path = new Path2(new Segment[] { line, arc });
        Assert.False(path.IsSmoothAt(1));
        foreach (var d in new[] { 2.0, -2.0 })
        {
            var off = path.Offset(d);
            Near.Equal(new Vec2(0, d), off.Start);
            Near.Equal(arc.Radius + d, ((ArcSeg)off.Segments[off.Segments.Count - 1]).Radius);
        }
    }

    [Fact]
    public void OffsetWiderThanShortLegThrows()
    {
        var path = Path2.FromBulgeVertices(
            new[] { new Vec2(0, 0), new Vec2(10, 0), new Vec2(10, 1), new Vec2(20, 1) },
            new double[] { 0, 0, 0, 0 },
            closed: false);
        Assert.Throws<GeometryException>(() => path.Offset(3));
    }

    [Fact]
    public void SignedAreaOfSquareAndHalfDisc()
    {
        var square = Path2.FromBulgeVertices(
            new[] { new Vec2(0, 0), new Vec2(10, 0), new Vec2(10, 10), new Vec2(0, 10) },
            new double[] { 0, 0, 0, 0 },
            closed: true);
        Near.Equal(100, square.SignedArea);
        Near.Equal(-100, square.Reversed().SignedArea);

        // Полукруг R=10 над диаметром: дуга (10,0)→(−10,0) против часовой, замыкается хордой.
        var half = new Path2(new Segment[] { ArcSeg.FromBulge(new Vec2(10, 0), new Vec2(-10, 0), 1) });
        Near.Equal(50 * Math.PI, half.SignedArea, 1e-9);
    }

    [Fact]
    public void Reversed()
    {
        var path = LineArcLine();
        var rev = path.Reversed();
        Near.Equal(path.End, rev.Start);
        Near.Equal(path.Start, rev.End);
        Near.Equal(path.Length, rev.Length);
    }
}

public class Path2EditTests
{
    [Fact]
    public void SubSpansSegments()
    {
        var p = Path2Tests.LineArcLine();
        var sub = p.Sub(40, 50 + (20 * Math.PI) + 10);
        Assert.Equal(3, sub.Segments.Count);
        Near.Equal(new Vec2(40, 0), sub.Start);
        Near.Equal(new Vec2(90, 50), sub.End);
        Near.Equal(20 + (20 * Math.PI), sub.Length);
    }

    [Fact]
    public void ClosestParameterAndWithout()
    {
        var p = Path2Tests.LineArcLine();
        Near.Equal(25, p.ClosestParameter(new Vec2(25, 7)));
        var parts = p.Without(new[] { (10.0, 20.0), (30.0, 40.0) });
        Assert.Equal(3, parts.Count);
        Near.Equal(10, parts[0].Length);
        Near.Equal(new Vec2(40, 0), parts[2].Start);
    }

    [Fact]
    public void IntersectionParameters()
    {
        var p = Path2Tests.LineArcLine();
        var cut = new LineSeg(new Vec2(30, -5), new Vec2(30, 5));
        var s = Assert.Single(p.IntersectionParameters(cut));
        Near.Equal(30, s);
    }

    [Fact]
    public void SimplifiedMergesCollinear()
    {
        var p = new Path2(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(10, 0)), new LineSeg(new Vec2(10, 0), new Vec2(30, 0)) });
        var s = p.Simplified();
        Assert.Single(s.Segments);
        var arc = new ArcSeg(Vec2.Zero, 10, 0, 1);
        var two = new Path2(new Segment[] { arc.Sub(0, 4), arc.Sub(4, 10) }).Simplified();
        var merged = Assert.IsType<ArcSeg>(Assert.Single(two.Segments));
        Near.Equal(1, merged.Sweep);
    }

    [Fact]
    public void ArcThroughThreePoints()
    {
        var arc = ArcSeg.Through(new Vec2(10, 0), new Vec2(0, 10), new Vec2(-10, 0))!;
        Near.Equal(Vec2.Zero, arc.Center);
        Near.Equal(10, arc.Radius);
        Assert.True(arc.IsCcw);
        Near.Equal(Math.PI, arc.Sweep);
        var cw = ArcSeg.Through(new Vec2(-10, 0), new Vec2(0, 10), new Vec2(10, 0))!;
        Assert.False(cw.IsCcw);
        Assert.Null(ArcSeg.Through(new Vec2(0, 0), new Vec2(1, 0), new Vec2(2, 0)));
    }
}
