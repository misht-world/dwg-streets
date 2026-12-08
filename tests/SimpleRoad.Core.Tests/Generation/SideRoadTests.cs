using System;
using System.IO;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>Боковой проезд (этап 3): съезд 145°, островок 3 м, слияние на съезде, R 12, прижатие тротуара.</summary>
public class SideRoadTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    internal static ElementTemplate SideRoad() =>
        ElementTemplate.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "elements", "side_road.json")));

    private static Slot Of(CrossSection cs, Side side, ElementType type, string? id = null) =>
        cs.On(side).Single(s => s.Type == type && (id is null ? s.Attr.ElementId is not null : s.Attr.ElementId == id) && s.Width.At(100) > 0);

    [Fact]
    public void DefaultsFromSpec()
    {
        var t = SideRoad();
        Assert.Equal((AttachKind.SideRoad, 7.0, 3.0, 145.0, NeighborMode.Wrap), (t.Kind, t.Width, t.Island, t.TurnoutAngle, t.Neighbors));
        Near.Equal(10 / Math.Tan(35 * Math.PI / 180), t.RampLength, 1e-9);
    }

    [Fact]
    public void IslandRoadAndPressedSidewalk()
    {
        // Без велодорожки: газон 2 м, тротуар; проезд 50…150 справа.
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.TwoLane());
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        var road = SideRoad().Create(street, Side.Right, 200, 50, 150);
        street = AttachedTests.With(street, road);
        var cs = CrossSection.Build(street, 200);
        Assert.Empty(cs.Warnings);

        var island = cs.Right.Single(s => s.Type == ElementType.Median && s.Attr.ElementId == road.Id);
        var carriage = cs.Right.Single(s => s.Type == ElementType.Carriageway && s.Attr.ElementId == road.Id);
        Near.Equal(3, island.Width.At(100));
        Near.Equal(7, carriage.Width.At(100));
        Near.Equal(-(edge + 3), carriage.InnerOffset.At(100));

        // На съезде островка ещё нет, проезд вплотную к основной проезжей части.
        var ramp = SideRoad().RampLength;
        var s5 = 50 + (ramp * 0.5); // внешняя кромка проезда — 5 м
        Near.Equal(0, island.Width.At(s5));
        Near.Equal(5, carriage.Width.At(s5));

        // Тротуар прижат к проезду (газон 2 м поглощён), до съезда — на месте.
        var sidewalk = cs.Right.Single(s => s.Type == ElementType.Sidewalk);
        Near.Equal(-(edge + 10), sidewalk.InnerOffset.At(100));
        Near.Equal(-(edge + 5), sidewalk.InnerOffset.At(s5));
        Near.Equal(-(edge + 2), sidewalk.InnerOffset.At(40));

        // На наклонном съезде ширины — поперёк кромок, как на прямом участке: проезд 7 м, тротуар — свои 3 м.
        var cos = 1 / Math.Sqrt(1 + Math.Pow(10 / ramp, 2));
        double Across(Slot slot, double s) => Math.Abs(slot.OuterOffset.At(s) - slot.InnerOffset.At(s)) * cos;
        var s93 = 50 + (ramp * 0.93); // островок уже начался
        Assert.True(island.Width.At(s93) > 0);
        Near.Equal(7, Across(carriage, s93));
        Near.Equal(sidewalk.Width.At(100), Across(sidewalk, s5));
        Near.Equal(sidewalk.Width.At(100), Across(sidewalk, s93));
    }

    [Fact]
    public void BikeKeepsItsOffsetAndPlanHasRadiiAndNoMergeLine()
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        street = AttachedTests.With(street, SideRoad().Create(street, Side.Right, 200, 50, 170));
        var cs = CrossSection.Build(street, 200);
        Assert.Empty(cs.Warnings);
        Near.Equal(-(edge + 10 + GapFill.MinBikeOffset), cs.Right.Single(s => s.Type == ElementType.Bike).InnerOffset.At(100));

        var g = RoadGenerator.Generate(Straight, street);
        Assert.Empty(g.Warnings);

        // Тупые углы кромки на съезде и въезде — R 12.
        Assert.Equal(2, g.Curves.Where(c => c.Layer == OutputLayer.Carriageway && c.Role == RoadGenerator.Roles.Edge).SelectMany(c => c.Path.Segments).OfType<ArcSeg>().Count(a => Math.Abs(a.Radius - 12) < 1e-6));

        // На съезде (островка ещё нет) нет линии между основной проезжей частью и проездом: на 55 м кромки
        // проезжей части — только внешняя кромка проезда.
        var x = 55.0;
        var edgesAtX = g.Curves.Where(c => c.Layer == OutputLayer.Carriageway && c.Role == RoadGenerator.Roles.Edge)
            .SelectMany(c => c.Path.IntersectionParameters(new LineSeg(new Vec2(x, -edge + 0.5), new Vec2(x, -edge - 20))))
            .Count();
        Assert.Equal(1, edgesAtX);
    }

    [Fact]
    public void AxisIsTheRoadCentreAndRoundTrips()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        var road = SideRoad().Create(street, Side.Right, 200, 50, 150);
        street = AttachedTests.With(street, road);
        var axis = ElementAxes.Build(Straight, street, road)!;
        Near.Equal(-(9 + 3 + 3.5), axis.PointAt(axis.Length / 2).Y, 1e-6);
        Near.Equal(-(9 - 3.5), axis.Start.Y, 1e-6); // начало съезда: ось внутри основной проезжей части

        var again = ElementAxes.ProfileFrom(Straight, street, road, axis);
        Assert.True(StreetTemplates.SameProfile(road.Profile, again), string.Join(" ", again.Points));

        // Ось параллельного участка отодвинули на 1 м наружу — островок 4 м.
        var moved = ElementAxes.ProfileFrom(Straight, street, road, axis.Offset(-1)!);
        Near.Equal(11, moved.Points.Max(p => p.Offset), 0.01);
    }

    [Fact]
    public void WidthIsTheRoadsAndTheIslandStays()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        var road = SideRoad().Create(street, Side.Right, 200, 50, 150);
        Assert.Equal(7, ElementEdits.WidthOf(road));
        var wider = ElementEdits.Resized(road, 8);
        Assert.Equal(8, ElementEdits.WidthOf(wider));
        Near.Equal(11, wider.Profile.Points.Max(p => p.Offset));
        var cs = CrossSection.Build(AttachedTests.With(street, wider), 200);
        Near.Equal(3, cs.Right.Single(s => s.Type == ElementType.Median && s.Attr.ElementId == road.Id).Width.At(100));
    }

    [Fact]
    public void ExitFromADecelerationLane()
    {
        // Полоса торможения 20…190, проезд 80…170 отходит от её кромки.
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        street = AttachedTests.With(street, AttachedTests.ExtraLane().Create(street, Side.Right, 200, 20, 190));
        var road = SideRoad().Create(street, Side.Right, 200, 80, 170);
        street = AttachedTests.With(street, road);
        var cs = CrossSection.Build(street, 200);
        Assert.Empty(cs.Warnings);
        Near.Equal(-(edge + 3.5), cs.Right.Single(s => s.Type == ElementType.Median && s.Attr.ElementId == road.Id).InnerOffset.At(120));
        Assert.Empty(RoadGenerator.Generate(Straight, street).Warnings);
    }

    [Fact]
    public void IslandNoseIsR1TangentToTheEdgeAndInsideTheR12Bend()
    {
        // Островок 3 м, съезд 35°: диагональ 3 / sin 35° ≈ 5,2 м короче касательных R 1 и R 12 (≈ 3,2 + 3,8) —
        // R 1 касается кромки основной проезжей части и изнутри — дуги R 12, которая касается кромки проезда.
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.TwoLane());
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        street = AttachedTests.With(street, SideRoad().Create(street, Side.Right, 200, 50, 150));
        var g = RoadGenerator.Generate(Straight, street);
        Assert.Empty(g.Warnings);

        var noses = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Cap && c.Path.Segments.Count == 2).ToList();
        Assert.Equal(2, noses.Count);
        foreach (var nose in noses)
        {
            var (r1, r12) = ((ArcSeg)nose.Path.Segments[0], (ArcSeg)nose.Path.Segments[1]);
            Near.Equal(1, r1.Radius);
            Near.Equal(12, r12.Radius);
            Near.Equal(11, r1.Center.DistanceTo(r12.Center), 1e-6);
            Assert.True(r1.End.AlmostEquals(r12.Start, 1e-6));

            // Касания: R 1 — кромки основной проезжей части (касательная вдоль оси), R 12 — кромки проезда за островком.
            Near.Equal(-edge, r1.Start.Y, 1e-6);
            Near.Equal(0, r1.TangentAt(0).Y, 1e-6);
            Near.Equal(-(edge + 3), r12.End.Y, 1e-6);
            Near.Equal(0, r12.TangentAt(r12.Length).Y, 1e-6);
        }
    }

    [Fact]
    public void WideIslandNoseKeepsTheDiagonalBetweenR1AndR12()
    {
        // Островок 8 м: диагональ ≈ 13,9 м — обе дуги помещаются, между ними — прямая.
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.TwoLane());
        var wide = SideRoad() with { Island = 8 };
        street = AttachedTests.With(street, wide.Create(street, Side.Right, 200, 40, 160));
        var g = RoadGenerator.Generate(Straight, street);
        var noses = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Cap && c.Path.Segments.Count == 3).ToList();
        Assert.Equal(2, noses.Count);
        foreach (var nose in noses)
        {
            Near.Equal(1, ((ArcSeg)nose.Path.Segments[0]).Radius);
            Assert.IsType<LineSeg>(nose.Path.Segments[1]);
            Near.Equal(12, ((ArcSeg)nose.Path.Segments[2]).Radius);
        }
    }

    [Fact]
    public void BikeBendsAreConcentricAndTheCurbKeepsTheOffset()
    {
        // Велодорожка 0,75 м от кромки: у вогнутого угла кромки за съездом велодорожка — R 10 у кромки, остальные
        // линии ленты — тем же центром; кромка — тем же центром R 10 − 0,75 (иначе острый угол подходит ближе 0,75).
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        street = AttachedTests.With(street, SideRoad().Create(street, Side.Right, 200, 50, 170));
        var g = RoadGenerator.Generate(Straight, street);
        Assert.Empty(g.Warnings);

        var curbArcs = g.Curves.Where(c => c.Layer == OutputLayer.Carriageway && c.Role == RoadGenerator.Roles.Edge)
            .SelectMany(c => c.Path.Segments).OfType<ArcSeg>().Where(a => Math.Abs(a.Radius - (DesignRadii.Bike - GapFill.MinBikeOffset)) < 1e-6).ToList();
        Assert.Equal(2, curbArcs.Count);
        var bikeArcs = g.Curves.Where(c => c.Layer == OutputLayer.Bike || c.Role == RoadGenerator.Roles.BikeCenter).SelectMany(c => c.Path.Segments).OfType<ArcSeg>().ToList();
        foreach (var curb in curbArcs)
        {
            // Кромки и осевая велодорожки: R 10, 11,25, 12,5 — с центром дуги кромки.
            var same = bikeArcs.Where(a => a.Center.AlmostEquals(curb.Center, 1e-6)).Select(a => Math.Round(a.Radius, 6)).OrderBy(r => r);
            Assert.Equal(new[] { 10, 11.25, 12.5 }, same);
        }
    }
}
