using System;
using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Tests.Debug;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

/// <summary>Велодорожка у остановки уходит за тротуар и возвращается.</summary>
public class BikeCrossingTests
{
    private static readonly Path2 Axis = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(300, 0)) });

    // Карман справа: въезд 60 … 80, площадка 80 … 100, выезд 100 … 110.
    private static Road PocketRoad(RoadTemplate template) => new("r", "", template)
    {
        Events = new RoadEvent[] { new BusPocket(60, 20, 20, 10, 2.75, 3.5) { Side = Side.Right } },
    };

    private static ElementType[] Order(CrossSection cs, double x) =>
        cs.Right.Where(s => s.Width.At(x) > Tolerance.Eps).Select(s => s.Type).ToArray();

    [Fact]
    public void BikeAndItsGreenGoBehindSidewalkAtPlatform()
    {
        var cs = CrossSection.Build(PocketRoad(EventSnapshotTests.BikeTemplate()), Axis.Length);
        var c = ElementType.Carriageway;
        Assert.Equal(new[] { c, c, ElementType.Green, ElementType.Bike, ElementType.Green, ElementType.Sidewalk }, Order(cs, 40));
        Assert.Equal(new[] { c, c, c, ElementType.Gap, ElementType.Sidewalk, ElementType.Green, ElementType.Bike }, Order(cs, 90));
        Assert.Equal(new[] { c, c, ElementType.Green, ElementType.Bike, ElementType.Green, ElementType.Sidewalk }, Order(cs, 120));

        Assert.Equal(new[] { (60.0, 80.0, true), (100.0, 110.0, false) }, cs.BikeCrossings.Select(x => (x.A, x.B, x.Outward)));

        // Ширины не меняются: велодорожка 2.5, газон между ней и тротуаром 1, тротуар 3.
        var bike = cs.BikeCrossings[0].Behind;
        Near.Equal(2.5, bike.Width.At(90));
        Near.Equal(3, cs.BikeCrossings[0].Sidewalk.Width.At(90));
    }

    [Fact]
    public void NoCrossingWhenSidewalkIsCloserToRoad()
    {
        var template = new RoadTemplate("t", "t", new[]
        {
            TemplateElement.Carriageway(new Lane(3.5)),
            TemplateElement.Of(ElementType.Green, 3),
            TemplateElement.Of(ElementType.Sidewalk, 3),
            TemplateElement.Of(ElementType.Bike, 2.5),
        });
        Assert.Empty(CrossSection.Build(PocketRoad(template), Axis.Length).BikeCrossings);
    }

    [Fact]
    public void SidewalkEdgesAreCutWhereBikeCrossesAndBikeEdgesRunDiagonally()
    {
        var road = PocketRoad(EventSnapshotTests.BikeTemplate());
        var cs = CrossSection.Build(road, Axis.Length);
        var crossing = cs.BikeCrossings[0];
        var geometry = RoadGenerator.Generate(Axis, road);

        // Полоса велодорожки на переходе: от прежнего места (60) до места за тротуаром (80), по модулю смещения.
        double Lerp(double x, double a, double b) => a + ((b - a) * (x - 60) / 20);
        double Inner(double x) => Lerp(x, -crossing.Before.InnerOffset.At(60), -crossing.Behind.InnerOffset.At(80));
        double Outer(double x) => Lerp(x, -crossing.Before.OuterOffset.At(60), -crossing.Behind.OuterOffset.At(80));

        var sidewalk = geometry.Curves.Where(k => k.Layer == OutputLayer.Sidewalk).ToList();
        Assert.NotEmpty(sidewalk);
        foreach (var curve in sidewalk)
        {
            foreach (var t in Enumerable.Range(0, 201).Select(i => curve.Path.Length * i / 200))
            {
                var p = curve.Path.PointAt(t);
                if (p.X > 60.5 && p.X < 79.5)
                {
                    var d = -p.Y;
                    Assert.False(d > Inner(p.X) + 0.05 && d < Outer(p.X) - 0.05, $"кромка тротуара под велодорожкой: {p}");
                }
            }
        }

        // Кромки велодорожки — прямые наискось.
        var bikeEdges = geometry.Curves.Where(k => k.Layer == OutputLayer.Bike && k.Path.Start.X > 59.9 && k.Path.End.X < 80.1 && k.Path.Start.X < 60.1).ToList();
        Assert.Equal(2, bikeEdges.Count);
        Assert.All(bikeEdges, e => Near.Equal(80, e.Path.End.X));
        Assert.Contains(bikeEdges, e => Math.Abs(-e.Path.Start.Y - Inner(60)) < 1e-6 && Math.Abs(-e.Path.End.Y - Inner(80)) < 1e-6);
    }
}
