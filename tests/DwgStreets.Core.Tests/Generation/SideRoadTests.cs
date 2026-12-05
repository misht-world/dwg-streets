using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Tests.Debug;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

public class SideRoadTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(400, 0)) });

    private static Road With(SideRoad r) => new("r", "", SampleTemplates.FourLane()) { Events = new RoadEvent[] { r } };

    [Fact]
    public void ManeuveringLaneThenAngledEntryThenIsland()
    {
        // Островок 130 … 300; въезд: сужение 30 (30…60), полоса 70 (60…130 − 20), заезд 20 (110…130).
        var r = EventSnapshotTests.TypicalSideRoad(130, 300, SideRoadEnd.Lane, SideRoadEnd.Lane) with { Side = Side.Right };
        Assert.Equal((10.0, 420.0), (r.StartStation, r.EndStation));
        var cs = CrossSection.Build(With(r), 400);
        var right = cs.Right;
        var aux = right.Single(s => s.Type == ElementType.Carriageway && s.Group == right[1].Group && cs.ElementIndexAt(s, 50) is null);
        Near.Equal(0, aux.Width.At(10));
        Near.Equal(1.75, aux.Width.At(25)); // середина сужения
        Near.Equal(3.5, aux.Width.At(80));
        Near.Equal(3.5 + ((9 - 3.5) / 2), aux.Width.At(120)); // середина заезда: до островка 2 + проезда 7
        Near.Equal(9, aux.Width.Left(130));
        Near.Equal(0, aux.Width.Right(130));

        var island = right.Single(s => s.Type == ElementType.Median && cs.ElementIndexAt(s, 200) is null);
        Near.Equal(2, island.Width.At(200));
        var side = right.Single(s => s.IsSideRoad);
        Near.Equal(7, side.Width.At(200));
        var gap = right.Single(s => s.Type == ElementType.Gap);
        Near.Equal(0.75, gap.Width.At(200)); // за проездом газон и велодорожка — отступ 0,75

        // Внешняя кромка непрерывна в торце островка.
        Near.Equal(side.OuterOffset.Right(130), aux.OuterOffset.Left(130));
        Assert.Equal(2, cs.Roundings.Count);
        Assert.Equal(2, cs.Noses.Count);
    }

    [Fact]
    public void EntryCornerAndIslandNoseAreRounded()
    {
        var r = EventSnapshotTests.TypicalSideRoad(130, 300, SideRoadEnd.Lane, SideRoadEnd.Lane) with { Side = Side.Right };
        var geometry = RoadGenerator.Generate(Straight, With(r));
        Assert.DoesNotContain(geometry.Warnings, w => w.Contains("не вписалось"));
        var arcs = geometry.Curves.SelectMany(c => c.Path.Segments).OfType<ArcSeg>().ToList();
        Assert.Equal(2, arcs.Count(a => System.Math.Abs(a.Radius - 15) < 1e-6)); // начало заезда и конец выезда
        Assert.Equal(4, arcs.Count(a => System.Math.Abs(a.Radius - 1) < 1e-6)); // по два угла у двух торцов
        var caps = geometry.Curves.Where(c => c.Role == RoadGenerator.Roles.Cap).ToList();
        Assert.Equal(2, caps.Count);
    }

    [Fact]
    public void PlainEndStartsAtFullWidthWithSquareNose()
    {
        var r = EventSnapshotTests.TypicalSideRoad(100, 300, SideRoadEnd.Plain, SideRoadEnd.Taper) with { Side = Side.Left, TransitionOut = 20 };
        var cs = CrossSection.Build(With(r), 400);
        var side = cs.Left.Single(s => s.IsSideRoad);
        Near.Equal(0, side.Width.Left(100));
        Near.Equal(7, side.Width.Right(100));
        Near.Equal(3.5, side.Width.At(290));
        var nose = Assert.Single(cs.Noses);
        Assert.Equal(0, nose.Radius);
        Assert.Empty(cs.Roundings);
    }

    [Fact]
    public void LegacyTaperedSideRoadUnchanged()
    {
        var r = new SideRoad(40, 220, 2, new[] { new Lane(3.5) }, 25, 25) { Side = Side.Right };
        var cs = CrossSection.Build(With(r), 400);
        Assert.Empty(cs.Noses);
        Near.Equal(1.75, cs.Right.Single(s => s.IsSideRoad).Width.At(52.5));
    }

    [Fact]
    public void HandlesMoveIslandEnds()
    {
        var road = With(EventSnapshotTests.TypicalSideRoad(130, 300, SideRoadEnd.Lane, SideRoadEnd.Lane) with { Side = Side.Right });
        var handles = EditHandles.For(road, Straight);
        Assert.Equal(new[] { 130.0, 215, 300 }, handles.Select(h => h.Station));
        var start = handles[0];
        Near.Equal(-(2 + 7 + 2 + 7), start.Offset); // внешняя кромка проезда
        var moved = (SideRoad)EditHandles.Move(road, Straight, start, new Vec2(150, -30)).Events[0];
        Assert.Equal((150.0, 300.0), (moved.From, moved.To));
        Assert.Equal(SideRoadEnd.Lane, moved.StartEnd);
        Assert.Equal(70, moved.LaneLength);
    }
}
