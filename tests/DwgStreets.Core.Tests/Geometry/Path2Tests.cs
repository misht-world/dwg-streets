using System;
using DwgStreets.Core.Geometry;
using Xunit;

namespace DwgStreets.Core.Tests.Geometry;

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

    [Fact]
    public void OffsetWithKinkIsNotSupportedYet()
    {
        var kinked = Path2.FromBulgeVertices(
            new[] { new Vec2(0, 0), new Vec2(10, 0), new Vec2(10, 10) },
            new double[] { 0, 0, 0 },
            closed: false);
        Assert.False(kinked.IsSmoothAt(1));
        Assert.Throws<GeometryException>(() => kinked.Offset(1));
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
