using System;
using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Tests.Debug;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

/// <summary>
/// Примыкания на прямой оси (0,0)→(200,0). Справа: проезжая часть 7 м (кромка y = −7), газон 4 м (−11), тротуар 3 м (−14).
/// </summary>
public class DrivewayTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    private static RoadGeometry Generate(params RoadEvent[] events) =>
        RoadGenerator.Generate(Straight, new Road("r", "", EventSnapshotTests.PocketTemplate()) { Events = events });

    private static OutputCurve[] At(RoadGeometry g, double y, string role = RoadGenerator.Roles.Edge) =>
        g.Curves.Where(c => c.Role == role && Tolerance.AreEqual(c.Path.Start.Y, y) && Tolerance.AreEqual(c.Path.End.Y, y)).ToArray();

    [Fact]
    public void PerpendicularWithFilletsThroughSidewalk()
    {
        var g = Generate(new Driveway(50, 6, 8) { Side = Side.Right });
        Assert.Empty(g.Warnings);

        // Кромка проезжей части разрезана между точками касания x = 39 и x = 61.
        var edge = At(g, -7).OrderBy(c => c.Path.Start.X).ToArray();
        Assert.Equal(2, edge.Length);
        Near.Equal(39, edge[0].Path.End.X);
        Near.Equal(61, edge[1].Path.Start.X);

        // Бортовой камень в створе — отдельная линия на своём слое, ровно между точками касания.
        var curb = Assert.Single(g.Curves, c => c.Role == RoadGenerator.Roles.DrivewayCurb);
        Assert.Equal(OutputLayer.DrivewayCurb, curb.Layer);
        Near.Equal(new Vec2(39, -7), curb.Path.Start);
        Near.Equal(new Vec2(61, -7), curb.Path.End);

        // Тротуар не прерывается.
        Assert.Single(At(g, -11));
        Assert.Single(At(g, -14));

        // Кромки проезда: по два куска с каждой стороны (до тротуара и после него).
        var curbs = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Driveway).ToArray();
        Assert.Equal(4, curbs.Length);
        Assert.All(curbs, c => Assert.Equal(OutputLayer.Driveway, c.Layer));
        var first = curbs.OrderBy(c => c.Path.Start.X).First();
        var fillet = Assert.IsType<ArcSeg>(first.Path.Segments[0]);
        Near.Equal(new Vec2(39, -15), fillet.Center);
        Near.Equal(8, fillet.Radius);
        Near.Equal(new Vec2(39, -7), first.Path.Start);
        Near.Equal(-11, first.Path.End.Y);
        Near.Equal(39 + Math.Sqrt(48), first.Path.End.X);

        // Наружу — на 5 м за внешнюю границу.
        Assert.Contains(curbs, c => Tolerance.AreEqual(c.Path.End.Y, -19) && Tolerance.AreEqual(c.Path.End.X, 47));
    }

    [Fact]
    public void OpenMouthHasNoCurb()
    {
        var g = Generate(new Driveway(50, 6, 8, Curb: false) { Side = Side.Right });
        Assert.DoesNotContain(g.Curves, c => c.Role == RoadGenerator.Roles.DrivewayCurb);
        Assert.Equal(2, At(g, -7).Length);
    }

    [Fact]
    public void WithoutThroughSidewalkLinesAreCut()
    {
        var g = Generate(new Driveway(50, 6, 0, ThroughSidewalk: false) { Side = Side.Right });
        Assert.Empty(g.Warnings);
        var inner = At(g, -11).OrderBy(c => c.Path.Start.X).ToArray();
        Assert.Equal(2, inner.Length);
        Near.Equal(47, inner[0].Path.End.X);
        Near.Equal(53, inner[1].Path.Start.X);
        Assert.Equal(2, At(g, -14).Length);
        var curbs = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Driveway).ToArray();
        Assert.Equal(2, curbs.Length);
        Assert.All(curbs, c => Assert.Single(c.Path.Segments));
        Assert.Contains(curbs, c => c.Path.Start.AlmostEquals(new Vec2(47, -7)) && c.Path.End.AlmostEquals(new Vec2(47, -19)));
    }

    [Fact]
    public void SkewedDrivewayLeansForward()
    {
        var g = Generate(new Driveway(100, 6, 5, 60) { Side = Side.Left });
        Assert.Empty(g.Warnings);
        var curbs = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Driveway).ToArray();
        Assert.NotEmpty(curbs);
        // Наружу проезд уходит вперёд по пикетажу: концы кромок правее точки примыкания.
        Assert.All(curbs.Where(c => c.Path.End.Y > 14), c => Assert.True(c.Path.End.X > 100));
        var t = new Vec2(Math.Cos(Math.PI / 3), Math.Sin(Math.PI / 3));
        var outerPiece = curbs.OrderByDescending(c => c.Path.End.Y).First();
        var dir = (outerPiece.Path.End - outerPiece.Path.Segments.Last().Start).Normalized();
        Near.Equal(t, dir, 1e-6);
    }

    [Fact]
    public void DrivewayConnectsToSideRoad()
    {
        var g = Generate(
            new SideRoad(20, 180, 2, new[] { new Lane(3.5) }, 10, 10) { Side = Side.Right },
            new Driveway(100, 5, 4) { Side = Side.Right });
        Assert.Empty(g.Warnings);
        // Разрезана кромка бокового проезда (−7 −2 −3.5 = −12.5), кромка основной (−7) цела.
        Assert.Null(Through(g, new Vec2(100, -12.5)));
        Assert.NotNull(Through(g, new Vec2(80, -12.5)));
        Assert.NotNull(Through(g, new Vec2(120, -12.5)));
        Assert.Same(Through(g, new Vec2(80, -7)), Through(g, new Vec2(120, -7)));
    }

    private static OutputCurve? Through(RoadGeometry g, Vec2 p) =>
        g.Curves.FirstOrDefault(c => c.Role == RoadGenerator.Roles.Edge && c.Path.PointAt(c.Path.ClosestParameter(p)).AlmostEquals(p));

    [Fact]
    public void NoCarriagewayWarns()
    {
        var road = new Road("r", "", new RoadTemplate("s", "s", new[] { TemplateElement.Of(ElementType.Sidewalk, 3) }))
        {
            Events = new RoadEvent[] { new Driveway(50, 5, 5) { Side = Side.Left } },
        };
        Assert.Contains(RoadGenerator.Generate(Straight, road).Warnings, w => w.Contains("нет проезжей части"));
    }
}
