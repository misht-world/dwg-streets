using System;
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
        // Островок 130 … 300; заезд под 146°: сдвиг 2 + 7 − 3.5 = 5.5 м на длине L = 5.5 / tan 34°;
        // въезд: сужение 30, полоса 70, заезд L до торца островка.
        var entry = 5.5 / Math.Tan(34 * Math.PI / 180);
        var r = EventSnapshotTests.TypicalSideRoad(130, 300, SideRoadEnd.Lane, SideRoadEnd.Lane) with { Side = Side.Right };
        Near.Equal(130 - 100 - (9 / Math.Tan(34 * Math.PI / 180)), r.StartStation); // с запасом: заезд от кромки дороги
        var cs = CrossSection.Build(With(r), 400);
        var right = cs.Right;
        var aux = right.Single(s => s.Type == ElementType.Carriageway && s.Group == right[1].Group && cs.ElementIndexAt(s, 50) is null);
        var start = 130 - entry - 100;
        Near.Equal(0, aux.Width.At(start));
        Near.Equal(1.75, aux.Width.At(start + 15)); // середина сужения
        Near.Equal(3.5, aux.Width.At(80));
        Near.Equal(3.5 + ((9 - 3.5) / 2), aux.Width.At(130 - (entry / 2))); // середина заезда: до островка 2 + проезда 7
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
        Assert.Equal(2, arcs.Count(a => System.Math.Abs(a.Radius - 12) < 1e-6)); // начало заезда и конец выезда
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
        var handles = EditHandles.For(road, Straight).Where(h => h.Kind is HandleKind.Start or HandleKind.Move or HandleKind.End).ToList();
        Assert.Equal(new[] { 130.0, 215, 300 }, handles.Select(h => h.Station));
        var start = handles[0];
        Near.Equal(-(2 + 7 + 2 + 7), start.Offset); // внешняя кромка проезда
        var moved = (SideRoad)EditHandles.Move(road, Straight, start, new Vec2(150, -30)).Events[0];
        Assert.Equal((150.0, 300.0), (moved.From, moved.To));
        Assert.Equal(SideRoadEnd.Lane, moved.StartEnd);
        Assert.Equal(70, moved.LaneLength);
    }

    [Fact]
    public void EntryLengthComesFromAngleAndGripChangesAngle()
    {
        var axis = new Path2(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(480, 0)) });
        var side = DwgStreets.Core.Tests.Debug.EventSnapshotTests.TypicalSideRoad(150, 330, SideRoadEnd.Lane, SideRoadEnd.Lane) with { Side = Side.Right };
        var road = new Road("r", "", SampleTemplates.FourLane()) { Events = new RoadEvent[] { side } };
        var cs = CrossSection.Build(road, axis.Length);

        // Островок 2 + проезд 7 − полоса маневрирования 3.5 = сдвиг 5.5 м; угол 146° → длина 5.5 / tan 34°.
        var entries = cs.EntriesOf(side)!;
        Near.Equal(5.5, entries.StartRise);
        Near.Equal(5.5 / Math.Tan(34 * Math.PI / 180), entries.StartLength);
        Near.Equal(entries.StartLength, entries.EndLength);

        var grip = Assert.Single(EditHandles.For(road, axis), h => h.Kind == HandleKind.FullStart);
        Near.Equal(150 - entries.StartLength, grip.Station);

        // Ручку — на 11 м от торца: угол 180° − atan(5.5 / 11) ≈ 153.4°.
        var moved = (SideRoad)EditHandles.Move(road, axis, grip, new Vec2(150 - 11, grip.Point.Y)).Events[0];
        Near.Equal(Math.Round(180 - (Math.Atan2(5.5, 11) * 180 / Math.PI), 1), moved.EntryAngle);
    }

    [Fact]
    public void WideningRadiusRoundsEdgeKinks()
    {
        var axis = new Path2(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(300, 0)) });
        var lane = new Widening(100, 200, 1, 3.5, 30, 30, WideningMode.LaneOuter) { Side = Side.Right, Radius = 12 };
        var road = new Road("r", "", SampleTemplates.FourLane()) { Events = new RoadEvent[] { lane } };
        var arcs = RoadGenerator.Generate(axis, road).Curves
            .Where(c => c.Role == RoadGenerator.Roles.Edge && c.Layer == OutputLayer.Carriageway)
            .SelectMany(c => c.Path.Segments).OfType<ArcSeg>().ToList();
        Assert.Equal(4, arcs.Count(a => Tolerance.AreEqual(a.Radius, 12)));
    }
}
