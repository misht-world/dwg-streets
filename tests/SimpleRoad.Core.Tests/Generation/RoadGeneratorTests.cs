using System;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Tests.Geometry;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

public class RoadGeneratorTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(100, 0)) });

    /// <summary>Смещение линии от прямой оси = её Y.</summary>
    private static double OffsetOf(OutputCurve c) => c.Path.Start.Y;

    [Fact]
    public void StripsCoverEveryElement()
    {
        var g = RoadGenerator.Generate(Straight, SampleTemplates.FourLane());
        Assert.Empty(g.Warnings);
        Assert.Equal(10, g.Strips.Count);
        var sidewalkRight = g.Strips.Single(s => s.Type == ElementType.Sidewalk && s.Side == Side.Right);
        Near.Equal(-14.5, sidewalkRight.InnerOffset);
        Near.Equal(-17.5, sidewalkRight.OuterOffset);
        Assert.True(sidewalkRight.Contour.IsClosed);
    }

    [Fact]
    public void StripAreaOnStraightAxis()
    {
        var g = RoadGenerator.Generate(Straight, SampleTemplates.FourLane());
        foreach (var s in g.Strips)
        {
            Near.Equal(Math.Abs(s.OuterOffset - s.InnerOffset) * 100, s.Area, 1e-6);
        }

        Near.Equal(35 * 100, g.Strips.Sum(s => s.Area), 1e-6);
    }

    [Fact]
    public void StripAreaOnArcKeepsArcs()
    {
        // Дуга R=100 на 90° влево: площадь кольцевого сектора между смещениями a и b — |θ|·(Ra² − Rb²)/2.
        var arc = new Path2(new Segment[] { new ArcSeg(new Vec2(0, 100), 100, -Math.PI / 2, Math.PI / 2) });
        var g = RoadGenerator.Generate(arc, SampleTemplates.FourLane());
        Assert.Empty(g.Warnings);
        foreach (var s in g.Strips)
        {
            var ra = 100 - s.InnerOffset;
            var rb = 100 - s.OuterOffset;
            Near.Equal(Math.PI / 2 * Math.Abs((ra * ra) - (rb * rb)) / 2, s.Area, 1e-6);
            Assert.All(s.Inner.Segments, seg => Assert.IsType<ArcSeg>(seg));
        }
    }

    [Fact]
    public void SharedBoundariesAreDeduplicated()
    {
        var g = RoadGenerator.Generate(Straight, SampleTemplates.FourLane());
        var edges = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Edge).ToList();
        var offsets = edges.Select(OffsetOf).Select(o => Math.Round(o, 6)).ToList();
        Assert.Equal(offsets.Distinct().Count(), offsets.Count);
        Assert.Equal(new[] { -17.5, -14.5, -12, -9, -2, 2, 9, 12, 14.5, 17.5 }, offsets.OrderBy(o => o));

        // Ось внутри разделительной — линии нет.
        Assert.DoesNotContain(g.Curves, c => Tolerance.IsZero(OffsetOf(c)));
    }

    [Fact]
    public void BoundaryGoesToHigherPriorityLayer()
    {
        var g = RoadGenerator.Generate(Straight, SampleTemplates.FourLane());
        OutputLayer At(double o) => g.Curves.Single(c => c.Role == RoadGenerator.Roles.Edge && Tolerance.AreEqual(OffsetOf(c), o)).Layer;
        Assert.Equal(OutputLayer.Carriageway, At(2));   // разделительная | проезжая
        Assert.Equal(OutputLayer.Carriageway, At(9));   // проезжая | газон
        Assert.Equal(OutputLayer.Bike, At(12));         // газон | велодорожка
        Assert.Equal(OutputLayer.Bike, At(14.5));       // велодорожка | тротуар
        Assert.Equal(OutputLayer.Sidewalk, At(17.5));   // внешний край
    }

    [Fact]
    public void LaneDividersAndBusLanes()
    {
        var g = RoadGenerator.Generate(Straight, SampleTemplates.FourLane());
        var lanes = g.Curves.Where(c => c.Role == RoadGenerator.Roles.LaneDivider).ToList();
        Assert.Equal(2, lanes.Count);
        Assert.All(lanes, c => Assert.Equal(OutputLayer.LaneBus, c.Layer));
        Assert.Equal(new[] { -5.5, 5.5 }, lanes.Select(OffsetOf).OrderBy(o => o).Select(o => Math.Round(o, 6)));

        var bike = g.Curves.Where(c => c.Role == RoadGenerator.Roles.BikeCenter).Select(OffsetOf).OrderBy(o => o);
        Assert.Equal(new[] { -13.25, 13.25 }, bike.Select(o => Math.Round(o, 6))); // осевая посередине 2,5 м
    }

    [Fact]
    public void TwoLaneRoadHasCenterLine()
    {
        var g = RoadGenerator.Generate(Straight, SampleTemplates.TwoLane());
        var center = Assert.Single(g.Curves, c => c.Role == RoadGenerator.Roles.CenterLine);
        Assert.Equal(OutputLayer.Lane, center.Layer);
        Near.Equal(0, OffsetOf(center));
    }

    [Fact]
    public void AsymmetricWithTramAndGap()
    {
        var g = RoadGenerator.Generate(Straight, SampleTemplates.Asymmetric());
        Assert.Empty(g.Warnings);

        // Gap не даёт контура, но края соседних элементов остаются.
        Assert.DoesNotContain(g.Strips, s => s.Type == ElementType.Gap);
        var edges = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Edge).Select(OffsetOf).Select(o => Math.Round(o, 6)).OrderBy(o => o);
        Assert.Equal(new[] { -11.5, -8.5, -7, 0, 7, 14, 18 }, edges);

        // Ось: трамвайное полотно | проезжая часть → слой проезжей части.
        Assert.Equal(OutputLayer.Carriageway, g.Curves.Single(c => c.Role == RoadGenerator.Roles.Edge && Tolerance.IsZero(OffsetOf(c))).Layer);

        // Пути: два на полотне (3.5 ± 1.5), один по центру совмещённой полосы справа.
        var tracks = g.Curves.Where(c => c.Role == RoadGenerator.Roles.TrackAxis).Select(OffsetOf).Select(o => Math.Round(o, 6)).OrderBy(o => o);
        Assert.Equal(new[] { -1.75, 2, 5 }, tracks);
    }

    [Fact]
    public void KinkedAxisIsSupported()
    {
        var kinked = Path2.FromBulgeVertices(
            new[] { new Vec2(0, 0), new Vec2(60, 0), new Vec2(110, 40) },
            new double[] { 0, 0, 0 },
            closed: false);
        var g = RoadGenerator.Generate(kinked, SampleTemplates.TwoLane());
        Assert.Empty(g.Warnings);
        Assert.All(g.Strips, s => Assert.True(s.Contour.IsClosed));
    }

    [Fact]
    public void TooWideForCurveGivesWarningNotException()
    {
        var tight = new Path2(new Segment[] { new ArcSeg(new Vec2(0, 10), 10, -Math.PI / 2, Math.PI / 2) });
        var g = RoadGenerator.Generate(tight, SampleTemplates.FourLane());
        Assert.NotEmpty(g.Warnings);
        Assert.Contains(g.Warnings, w => w.Contains("не помещается"));
        Assert.Contains(g.Strips, s => s.Side == Side.Right);
    }

    [Fact]
    public void FilletedAxisFromPis()
    {
        var axis = Path2Tests.LineArcLine();
        var g = RoadGenerator.Generate(axis, SampleTemplates.FourLane());
        Assert.Empty(g.Warnings);
        Assert.Equal(10, g.Strips.Count);
    }

    [Fact]
    public void EmptyTemplateGivesWarningsOnly()
    {
        var empty = new RoadTemplate("e", "пусто", new[] { TemplateElement.Of(ElementType.Green, 0) });
        var g = RoadGenerator.Generate(Straight, empty);
        Assert.Empty(g.Strips);
        Assert.Empty(g.Curves);
        Assert.NotEmpty(g.Warnings);
    }
}
