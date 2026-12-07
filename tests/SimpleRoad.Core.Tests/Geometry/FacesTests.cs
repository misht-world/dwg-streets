using System;
using System.Linq;
using SimpleRoad.Core.Geometry;
using Xunit;

namespace SimpleRoad.Core.Tests.Geometry;

/// <summary>Плоское разбиение линий на области (основа заливок).</summary>
public class FacesTests
{
    private static Path2 L(double x1, double y1, double x2, double y2) => new(new Segment[] { new LineSeg(new Vec2(x1, y1), new Vec2(x2, y2)) });

    private static Path2 Box(double x1, double y1, double x2, double y2) => new(new Segment[]
    {
        new LineSeg(new Vec2(x1, y1), new Vec2(x2, y1)), new LineSeg(new Vec2(x2, y1), new Vec2(x2, y2)),
        new LineSeg(new Vec2(x2, y2), new Vec2(x1, y2)), new LineSeg(new Vec2(x1, y2), new Vec2(x1, y1)),
    });

    [Fact]
    public void SquareWithDiagonalGivesTwoTriangles()
    {
        var faces = Faces.Find(new[] { Box(0, 0, 10, 10), L(0, 0, 10, 10) });
        Assert.Equal(2, faces.Count);
        Assert.All(faces, f => Near.Equal(50, f.Area, 1e-9));
    }

    [Fact]
    public void LinesCrossingInTheMiddleCloseTheCentreAndSpursAreDropped()
    {
        // «#»: две горизонтали и две вертикали с выступами — одна область 10×10.
        var faces = Faces.Find(new[] { L(-5, 0, 15, 0), L(-5, 10, 15, 10), L(0, -5, 0, 15), L(10, -5, 10, 15) });
        var face = Assert.Single(faces);
        Near.Equal(100, face.Area, 1e-9);
        Assert.Equal(4, face.Sides.Select(s => s.Source).Distinct().Count());
    }

    [Fact]
    public void LineEndingOnAnotherSplitsIt()
    {
        // Т-образное примыкание: перегородка от середины нижней стороны до верхней.
        var faces = Faces.Find(new[] { Box(0, 0, 10, 4), L(6, 0, 6, 4), L(3, 2, 3, 3) });
        Assert.Equal(new[] { 16.0, 24.0 }, faces.Select(f => Math.Round(f.Area, 9)).OrderBy(a => a));
    }

    [Fact]
    public void SeparateContourInsideIsAHole()
    {
        var faces = Faces.Find(new[] { Box(0, 0, 10, 10), Box(4, 4, 6, 6) });
        Assert.Equal(2, faces.Count);
        var outer = faces.Single(f => f.Holes.Count == 1);
        Near.Equal(96, outer.Area, 1e-9);
        Near.Equal(4, faces.Single(f => f.Holes.Count == 0).Area, 1e-9);
    }

    [Fact]
    public void ArcAndChordMakeAHalfDisc()
    {
        var arc = ArcSeg.Through(new Vec2(-5, 0), new Vec2(0, 5), new Vec2(5, 0))!;
        var face = Assert.Single(Faces.Find(new[] { new Path2(new Segment[] { arc }), L(-5, 0, 5, 0) }));
        Near.Equal(Math.PI * 25 / 2, face.Area, 1e-6);
    }

    [Fact]
    public void FaceIsOnTheLeftOfForwardSides()
    {
        // Квадрат против часовой: грань слева от каждой стороны.
        var face = Assert.Single(Faces.Find(new[] { Box(0, 0, 2, 2) }));
        Assert.All(face.Sides, s => Assert.True(s.Left));
        var reversed = Assert.Single(Faces.Find(new[] { Box(0, 0, 2, 2).Reversed() }));
        Assert.All(reversed.Sides, s => Assert.False(s.Left));
    }

    [Fact]
    public void EndsWithinSnapAreJoined()
    {
        var faces = Faces.Find(new[] { L(0, 0, 10, 0), L(10.0005, 0, 10, 10), L(10, 10, 0, 10.0004), L(0, 10, 0, 0) });
        Near.Equal(100, Assert.Single(faces).Area, 1e-2);
    }
}
