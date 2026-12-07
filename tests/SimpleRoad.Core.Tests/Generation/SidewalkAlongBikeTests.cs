using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>
/// На поворотах велодорожки (концентричные дуги, ближняя к центру линия — R 10) тротуар не сужается: его кромка на
/// внутренней стороне поворота скругляется тем же центром, радиус меньше на ширину (острый угол срезал бы тротуар).
/// </summary>
public class SidewalkAlongBikeTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    /// <summary>Тротуар 4 м сразу у кромки, за ним велодорожка, газон.</summary>
    private const string SidewalkAtCurb = """
        { "id": "t", "name": "t", "symmetric": true, "left": [
            { "type": "Carriageway", "lanes": [ { "width": 3.5, "usage": "General" }, { "width": 3.5, "usage": "General" } ] },
            { "type": "Sidewalk", "width": 4 }, { "type": "Bike", "width": 2.5, "bidirectional": true }, { "type": "Green", "width": 3 } ] }
        """;

    /// <summary>Велодорожка, газон 2 м, тротуар 5 м.</summary>
    private const string GreenBeforeSidewalk = """
        { "id": "t", "name": "t", "symmetric": true, "left": [
            { "type": "Carriageway", "lanes": [ { "width": 3.5, "usage": "General" }, { "width": 3.5, "usage": "General" } ] },
            { "type": "Green", "width": 0.75 }, { "type": "Bike", "width": 2.5, "bidirectional": true },
            { "type": "Green", "width": 2 }, { "type": "Sidewalk", "width": 5 } ] }
        """;

    /// <summary>Наименьшее расстояние от линии, начинающейся на смещении <paramref name="outer"/>, до линии на <paramref name="inner"/> (справа).</summary>
    private static double Width(IReadOnlyList<OutputCurve> curves, double inner, double outer)
    {
        OutputCurve At(double y) => curves.Single(c => c.Role == RoadGenerator.Roles.Edge && c.Path.Start.DistanceTo(new Vec2(0, -y)) < 1e-6);
        var (a, b) = (At(inner).Path, At(outer).Path);
        var min = double.MaxValue;
        for (var s = 0.0; s <= b.Length; s += 0.05)
        {
            var p = b.PointAt(s);
            min = Math.Min(min, a.PointAt(a.ClosestParameter(p)).DistanceTo(p));
        }

        return min;
    }

    private static RoadGeometry Generate(RoadTemplate template, Func<Street, StreetElement> element)
    {
        var street = StreetTemplates.NewStreet("s", "", template);
        street = AttachedTests.With(street, element(street));
        return RoadGenerator.Generate(Straight, street);
    }

    [Fact]
    public void SidewalkBehindTheBikeLaneIsRoundedConcentrically()
    {
        // Улица по умолчанию: тротуар 3 м за велодорожкой. У боковых проездов велодорожка — R 10 у тротуара, кромка
        // тротуара — тем же центром R 7; с внешней стороны поворота (велодорожка R 10 у проезжей части) — R 15,5.
        var g = Generate(StreetSnapshotTests.DefaultTemplate(), s => SideRoadTests.SideRoad().Create(s, Side.Right, 200, 50, 170));
        Assert.Empty(g.Warnings);
        Near.Equal(3, Width(g.Curves, 10.25, 13.25), 1e-6);

        var sidewalkArcs = g.Curves.Where(c => c.Layer == OutputLayer.Sidewalk).SelectMany(c => c.Path.Segments).OfType<ArcSeg>().ToList();
        Assert.Equal(4, sidewalkArcs.Count);
        Assert.Equal(2, sidewalkArcs.Count(a => Math.Abs(a.Radius - (DesignRadii.Bike - 3)) < 1e-6));
        Assert.Equal(2, sidewalkArcs.Count(a => Math.Abs(a.Radius - (DesignRadii.Bike + 2.5 + 3)) < 1e-6));
        var bikeArcs = g.Curves.Where(c => c.Layer == OutputLayer.Bike).SelectMany(c => c.Path.Segments).OfType<ArcSeg>().ToList();
        foreach (var arc in sidewalkArcs)
        {
            Assert.Contains(bikeArcs, b => b.Center.AlmostEquals(arc.Center, 1e-6) && Math.Abs(b.Radius - DesignRadii.Bike) < 1e-6);
        }
    }

    [Fact]
    public void ExtraLaneAndStopPlatformKeepTheSidewalkWidth()
    {
        var lane = Generate(StreetSnapshotTests.DefaultTemplate(), s => AttachedTests.ExtraLane().Create(s, Side.Right, 200, 40, 150));
        Near.Equal(3, Width(lane.Curves, 10.25, 13.25), 1e-6);

        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        street = AttachedTests.With(street, AttachedTests.Pocket().Create(street, Side.Right, 200, 40));
        street = AttachedTests.With(street, PlatformTests.Platform().Create(street, Side.Right, 200, 70));
        var stop = RoadGenerator.Generate(Straight, street);
        Near.Equal(3, Width(stop.Curves, 10.25, 13.25), 1e-6);
    }

    [Fact]
    public void SidewalkBetweenCurbAndBikeLaneKeepsItsWidth()
    {
        // Тротуар 4 м у кромки: кромка проезжей части в 4 м от велодорожки — дальше обычного отступа, но тротуар
        // всё равно не сужается.
        var g = Generate(TemplateLibrary.Parse(SidewalkAtCurb), s => SideRoadTests.SideRoad().Create(s, Side.Right, 200, 50, 170));
        Assert.Empty(g.Warnings);
        Near.Equal(4, Width(g.Curves, 7, 11), 1e-6);
    }

    [Fact]
    public void GreenAndSidewalkBehindTheBikeLaneKeepTheirWidths()
    {
        var g = Generate(TemplateLibrary.Parse(GreenBeforeSidewalk), s => SideRoadTests.SideRoad().Create(s, Side.Right, 200, 50, 170));
        Assert.Empty(g.Warnings);
        Near.Equal(2, Width(g.Curves, 10.25, 12.25), 1e-6);
        Near.Equal(5, Width(g.Curves, 12.25, 17.25), 1e-6);
    }
}
