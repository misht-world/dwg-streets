using System;
using System.Linq;
using SimpleRoad.Core.Geometry;
using Xunit;

namespace SimpleRoad.Core.Tests.Geometry;

public class PiPolylineTests
{
    private static PiPolyline Pis(double[] radii, params (double X, double Y)[] points) =>
        new(points.Select(p => new Vec2(p.X, p.Y)).ToArray(), radii);

    [Fact]
    public void LeftTurnFillet()
    {
        var pis = Pis(new double[] { 0, 30, 0 }, (0, 0), (100, 0), (100, 100));
        Near.Equal(Math.PI / 2, pis.DeflectionAt(1));
        Near.Equal(30, pis.TangentLengthAt(1));
        Assert.Empty(pis.Check());

        var path = pis.ToPath();
        Assert.Equal(3, path.Segments.Count);
        var arc = Assert.IsType<ArcSeg>(path.Segments[1]);
        Assert.True(arc.IsCcw);
        Near.Equal(new Vec2(70, 30), arc.Center);
        Near.Equal(30, arc.Radius);
        Near.Equal(new Vec2(70, 0), arc.Start);
        Near.Equal(new Vec2(100, 30), arc.End);
        Near.Equal(70 + (15 * Math.PI) + 70, path.Length);
        Assert.True(path.IsSmoothAt(1));
        Assert.True(path.IsSmoothAt(2));
    }

    [Fact]
    public void RightTurnFillet()
    {
        var pis = Pis(new double[] { 0, 50, 0 }, (0, 0), (100, 0), (200, -100));
        Near.Equal(-Math.PI / 4, pis.DeflectionAt(1));
        var arc = Assert.IsType<ArcSeg>(pis.ToPath().Segments[1]);
        Assert.False(arc.IsCcw);
        Near.Equal(-Math.PI / 4, arc.Sweep);
        Near.Equal(-50, arc.Center.Y);
    }

    [Fact]
    public void ZeroRadiusKeepsKink()
    {
        var path = Pis(new double[] { 0, 0, 0 }, (0, 0), (100, 0), (100, 100)).ToPath();
        Assert.Equal(2, path.Segments.Count);
        Assert.False(path.IsSmoothAt(1));
    }

    [Fact]
    public void CollinearVertexHasNoCurve()
    {
        var pis = Pis(new double[] { 0, 40, 0 }, (0, 0), (50, 0), (100, 0));
        Near.Equal(0, pis.TangentLengthAt(1));
        Assert.True(double.IsPositiveInfinity(pis.MaxRadiusAt(1)));
        Assert.All(pis.ToPath().Segments, s => Assert.IsType<LineSeg>(s));
    }

    [Fact]
    public void CurveExactlyFillingTheLegIsAllowed()
    {
        // Т = 50 = длина первого участка: прямой вставки перед кривой нет.
        var path = Pis(new double[] { 0, 50, 0 }, (0, 0), (50, 0), (50, 100)).ToPath();
        Assert.IsType<ArcSeg>(path.Segments[0]);
        Near.Equal(new Vec2(0, 0), path.Start);
    }

    [Fact]
    public void TooLargeRadiusReportsMaximum()
    {
        var pis = Pis(new double[] { 0, 60, 0 }, (0, 0), (50, 0), (50, 100));
        var problem = Assert.Single(pis.Check());
        Assert.Equal(1, problem.Vertex);
        Near.Equal(50, problem.MaxRadius);
        Assert.Contains("НТ–ВУ1", problem.Message);
        Assert.Throws<GeometryException>(() => pis.ToPath());
    }

    [Fact]
    public void NeighbourCurvesShareTheLeg()
    {
        // Участок ВУ1–ВУ2 длиной 60, обе кривые по 90° с R=40 требуют 80.
        var pis = Pis(new double[] { 0, 40, 40, 0 }, (0, 0), (100, 0), (100, 60), (200, 60));
        var problems = pis.Check();
        Assert.Equal(new[] { 1, 2 }, problems.Select(p => p.Vertex));
        Near.Equal(20, problems[0].MaxRadius);

        var fixedPis = pis.WithRadius(2, 20);
        Assert.Empty(fixedPis.Check());
        var path = fixedPis.ToPath();
        Assert.Equal(4, path.Segments.Count); // прямая, дуга, дуга (без вставки), прямая
        Assert.True(path.IsSmoothAt(2));
    }

    [Fact]
    public void ReversalIsAProblem()
    {
        var problem = Assert.Single(Pis(new double[] { 0, 0, 0 }, (0, 0), (10, 0), (5, 0)).Check());
        Assert.Contains("разворот", problem.Message);
    }

    [Fact]
    public void FromPathRecoversPisAndRadii()
    {
        var pis = PiPolyline.FromPath(Path2Tests.LineArcLine());
        Assert.Equal(3, pis.Count);
        Near.Equal(new Vec2(90, 0), pis.Points[1]);
        Near.Equal(40, pis.Radii[1]);
    }

    [Fact]
    public void RoundTripWithKinksAndCompoundCurves()
    {
        var original = Pis(
            new double[] { 0, 25, 0, 30, 15, 0 },
            (0, 0), (80, 0), (120, 60), (200, 60), (260, 0), (300, 10));
        Assert.Empty(original.Check());

        var restored = PiPolyline.FromPath(original.ToPath());
        Assert.Equal(original.Count, restored.Count);
        for (var i = 0; i < original.Count; i++)
        {
            Near.Equal(original.Points[i], restored.Points[i], 1e-6);
            Near.Equal(original.Radii[i], restored.Radii[i], 1e-6);
        }
    }

    [Fact]
    public void ArcOfHalfTurnCannotBeAPi()
    {
        var path = new Path2(new Segment[] { ArcSeg.FromBulge(new Vec2(0, 0), new Vec2(0, 20), 1) });
        Assert.Throws<GeometryException>(() => PiPolyline.FromPath(path));
    }

    [Fact]
    public void WithAllRadiiAndNearestVertex()
    {
        var pis = Pis(new double[] { 0, 0, 0, 0 }, (0, 0), (100, 0), (100, 100), (200, 100)).WithAllRadii(20);
        Assert.Equal(new double[] { 0, 20, 20, 0 }, pis.Radii);
        Assert.Equal(2, pis.NearestVertex(new Vec2(90, 95)));
        Assert.Equal(1, pis.NearestVertex(new Vec2(-50, 0)));
        Assert.Equal("НТ", pis.Label(0));
        Assert.Equal("ВУ2", pis.Label(2));
        Assert.Equal("КТ", pis.Label(3));
    }

    [Fact]
    public void BulgeVerticesRoundTrip()
    {
        var path = Pis(new double[] { 0, 25, 0, 30, 0 }, (0, 0), (80, 0), (120, 60), (200, 60), (260, 0)).ToPath();
        var (vertices, bulges) = path.ToBulgeVertices();
        var again = Path2.FromBulgeVertices(vertices, bulges, closed: false);
        Assert.Equal(path.Segments.Count, again.Segments.Count);
        Near.Equal(path.Length, again.Length, 1e-9);
    }

    [Fact]
    public void JoinReplacesEverythingBetweenTwoLegsWithOneCurve()
    {
        // Как на скриншоте: ВУ1 R=0 и ВУ2 R=50 между двумя прямыми — оставить одну кривую.
        var pis = new PiPolyline(
            new[] { new Vec2(0, 0), new Vec2(100, 0), new Vec2(120, 30), new Vec2(120, 150), new Vec2(160, 200) },
            new double[] { 0, 0, 50, 50, 0 });
        var joined = pis.Joined(pis.NearestLeg(new Vec2(50, 1)), pis.NearestLeg(new Vec2(119, 100)), 40);
        Assert.Equal(4, joined.Count);
        Near.Equal(new Vec2(120, 0), joined.Points[1]);
        Assert.Equal(new double[] { 0, 40, 50, 0 }, joined.Radii);
        Assert.Empty(joined.Check());
        Near.Equal(new Vec2(160, 200), joined.ToPath().End);
    }

    [Fact]
    public void JoinRejectsParallelLegs()
    {
        var pis = new PiPolyline(
            new[] { new Vec2(0, 0), new Vec2(100, 0), new Vec2(100, 20), new Vec2(200, 20) },
            new double[] { 0, 0, 0, 0 });
        Assert.Throws<GeometryException>(() => pis.Joined(0, 2, 10));
    }
}
