using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>Концы доп. полосы: без отгона по галочке или у бокового проезда (полоса переходит в съезд / из въезда).</summary>
public class LaneEndsTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    [Fact]
    public void TaperFlagsFollowTheClicksInAnyOrder()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        var lane = AttachedTests.ExtraLane();
        var noEnd = lane.Create(street, Side.Right, 200, 50, 150, taperFirst: true, taperSecond: false);
        Assert.Equal(new[] { (50.0, 0.0), (50 + lane.TaperIn, 3.5), (150.0, 3.5) }, noEnd.Profile.Points.Select(p => (p.S, p.Offset)));

        // Щелчки в обратном порядке: «вторая» точка — 50.
        var reversed = lane.Create(street, Side.Right, 200, 150, 50, taperFirst: true, taperSecond: false);
        Assert.Equal(new[] { (50.0, 3.5), (150 - lane.TaperOut, 3.5), (150.0, 0.0) }, reversed.Profile.Points.Select(p => (p.S, p.Offset)));
    }

    [Fact]
    public void LaneRunsIntoTheSideRoadAndOutOfItWithoutTapersOrCaps()
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        var road = SideRoadTests.SideRoad().Create(street, Side.Right, 200, 60, 140);
        street = AttachedTests.With(street, road);
        var lane = AttachedTests.ExtraLane();

        // Торможения: конец — на оси проезда (внутри его участка); разгона: начало — на въезде.
        street = ElementEdits.Add(Straight, street, lane, new Vec2(10, -edge - 1), new Vec2(70, -edge - 5)).Street;
        street = ElementEdits.Add(Straight, street, lane, new Vec2(135, -edge - 5), new Vec2(195, -edge - 1)).Street;
        var ramp = SideRoadTests.SideRoad().RampLength;
        var meet = 60 + (ramp * 3.5 / 10); // наружная кромка съезда отошла на 3,5 м
        var profile = street.Elements.Single(e => e.Id == road.Id).Profile.Points;
        Near.Equal(meet, profile[0].S, 1e-9);
        Near.Equal(3.5, profile[0].Offset);
        Near.Equal(140 - (ramp * 3.5 / 10), profile[profile.Count - 1].S, 1e-9);

        var lanes = street.Elements.Where(e => e.Attach == AttachKind.ExtraLane).ToList();
        Near.Equal(meet, lanes[0].Profile.Points.Last().S, 1e-9);
        Near.Equal(3.5, lanes[0].Profile.Points.Last().Offset); // без отгона
        Near.Equal(3.5, lanes[1].Profile.Points.First().Offset);

        var g = RoadGenerator.Generate(Straight, street);
        Assert.Empty(g.Warnings);
        Assert.DoesNotContain(g.Curves, c => c.Role == RoadGenerator.Roles.Cap && c.Path.Segments.Count == 1 && c.Path.Segments[0] is LineSeg);

        // Наружная кромка — без ступеньки: у стыка на расстоянии кромки полосы.
        var at = new Vec2(meet - 10, -(edge + 3.5));
        var curb = g.Curves.Where(c => c.Layer == OutputLayer.Carriageway && c.Role == RoadGenerator.Roles.Edge)
            .Single(c => c.Path.PointAt(c.Path.ClosestParameter(at)).DistanceTo(at) < 1e-6);
        Assert.True(curb.Path.Segments.Zip(curb.Path.Segments.Skip(1)).All(p => p.First.End.AlmostEquals(p.Second.Start, 1e-6)));
        Assert.True(curb.Path.End.X > 150); // одна линия от полосы торможения через проезд до полосы разгона
    }
}
