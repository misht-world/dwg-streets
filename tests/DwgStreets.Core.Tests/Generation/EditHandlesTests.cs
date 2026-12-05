using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Tests.Debug;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

public class EditHandlesTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    private static Road With(RoadTemplate template, params RoadEvent[] events) =>
        new("r", "", template) { Events = events };

    private static EditHandle Handle(Road road, HandleKind kind, int index = 0) =>
        EditHandles.For(road, Straight).Single(h => h.EventIndex == index && h.Kind == kind);

    [Fact]
    public void OuterLaneWideningHasFiveHandlesOnNewLaneEdge()
    {
        var road = With(SampleTemplates.FourLane(), new Widening(40, 140, 1, 3.5, 20, 10, WideningMode.LaneOuter) { Side = Side.Right });
        var handles = EditHandles.For(road, Straight);
        Assert.Equal(
            new[] { HandleKind.Start, HandleKind.FullStart, HandleKind.Move, HandleKind.FullEnd, HandleKind.End },
            handles.Select(h => h.Kind));
        Assert.Equal(new[] { 40.0, 60, 95, 130, 140 }, handles.Select(h => h.Station));

        // Справа: разделительная 2 + полосы 7 + новая полоса 3,5.
        var full = handles[1];
        Near.Equal(-12.5, full.Offset);
        Near.Equal(new Vec2(60, -12.5), full.Point);
        Assert.Equal(1, full.WidthSign);
        Assert.Equal(0, handles[0].WidthSign);
        Near.Equal(-9, handles[0].Offset); // в начале отгона ширина нулевая — ручка на кромке
    }

    [Fact]
    public void FullWidthHandleChangesTransitionAndWidth()
    {
        var road = With(SampleTemplates.FourLane(), new Widening(40, 140, 1, 3.5, 20, 10, WideningMode.LaneOuter) { Side = Side.Right });
        var moved = EditHandles.Move(road, Straight, Handle(road, HandleKind.FullStart), new Vec2(70.004, -13.5));
        var w = Assert.IsType<Widening>(Assert.Single(moved.Events));
        Assert.Equal(Side.Right, w.Side);
        Assert.Equal((40.0, 140.0), (w.From, w.To));
        Near.Equal(30, w.TransitionIn);
        Near.Equal(10, w.TransitionOut);
        Near.Equal(4.5, w.Width);

        // Ручка встаёт туда, куда её перенесли.
        Near.Equal(new Vec2(70, -13.5), Handle(moved, HandleKind.FullStart).Point);
    }

    [Fact]
    public void EndHandlesKeepFullWidthInPlace()
    {
        var road = With(SampleTemplates.FourLane(), new Widening(40, 140, 1, 3.5, 20, 10, WideningMode.LaneOuter) { Side = Side.Right });
        var w = (Widening)EditHandles.Move(road, Straight, Handle(road, HandleKind.End), new Vec2(150, -30)).Events[0];
        Assert.Equal((40.0, 150.0, 20.0, 20.0, 3.5), (w.From, w.To, w.TransitionIn, w.TransitionOut, w.Width));

        w = (Widening)EditHandles.Move(road, Straight, Handle(road, HandleKind.Start), new Vec2(25, 0)).Events[0];
        Assert.Equal((25.0, 140.0, 35.0, 10.0), (w.From, w.To, w.TransitionIn, w.TransitionOut));

        // Начало отгона не заходит за начало полной ширины.
        w = (Widening)EditHandles.Move(road, Straight, Handle(road, HandleKind.Start), new Vec2(80, 0)).Events[0];
        Assert.Equal((60.0, 0.0), (w.From, w.TransitionIn));
    }

    [Fact]
    public void MoveHandleShiftsWholeEvent()
    {
        var road = With(SampleTemplates.FourLane(), new Widening(40, 140, 1, 3.5, 20, 10, WideningMode.LaneOuter) { Side = Side.Right });
        var w = (Widening)EditHandles.Move(road, Straight, Handle(road, HandleKind.Move), new Vec2(80, -50)).Events[0];
        Assert.Equal((25.0, 125.0, 20.0, 10.0, 3.5), (w.From, w.To, w.TransitionIn, w.TransitionOut, w.Width));
    }

    [Fact]
    public void InnerLaneHandleSitsOnAxisSideAndWidensTowardAxis()
    {
        var road = With(SampleTemplates.FourLane(), new Widening(40, 140, 1, 1, 20, 0, WideningMode.LaneInner) { Side = Side.Right });
        var full = Handle(road, HandleKind.FullStart);
        Near.Equal(-1, full.Offset); // от разделительной 2 м осталось 1 м
        Assert.Equal(-1, full.WidthSign);

        var w = (Widening)EditHandles.Move(road, Straight, full, new Vec2(60, -0.5)).Events[0];
        Near.Equal(1.5, w.Width);
    }

    [Fact]
    public void ElementWideningHandleOnOuterEdgeAndWidthNeverBelowMinimum()
    {
        var road = With(SampleTemplates.FourLane(), new Widening(40, 140, 2, 1, 0, 0, WideningMode.Element) { Side = Side.Left });
        var full = Handle(road, HandleKind.FullStart);
        Near.Equal(2 + 7 + 3 + 1, full.Offset);
        var w = (Widening)EditHandles.Move(road, Straight, full, new Vec2(40, 0)).Events[0];
        Near.Equal(EditHandles.MinWidth, w.Width);
    }

    [Fact]
    public void RightPocketHandles()
    {
        var road = With(SampleTemplates.FourLane(), new BusPocket(50, 20, 30, 20, 3, 2) { Side = Side.Right });
        Assert.Equal(new[] { 50.0, 70, 85, 100, 120 }, EditHandles.For(road, Straight).Select(h => h.Station));
        var p = (BusPocket)EditHandles.Move(road, Straight, Handle(road, HandleKind.FullEnd), new Vec2(110, -13)).Events[0];
        Assert.Equal((50.0, 20.0, 40.0, 10.0), (p.Station, p.Approach, p.Platform, p.Exit));
        Near.Equal(4, p.Width); // ручка ушла от оси на 1 м
    }

    [Fact]
    public void LeftPocketTransitionsFollowTrafficDirection()
    {
        // Слева движение против пикетажа: Station — начало въезда на большем пикете.
        var road = With(SampleTemplates.FourLane(), new BusPocket(150, 20, 30, 10, 3, 2) { Side = Side.Left });
        Assert.Equal(new[] { 90.0, 100, 115, 130, 150 }, EditHandles.For(road, Straight).Select(h => h.Station));

        var p = (BusPocket)EditHandles.Move(road, Straight, Handle(road, HandleKind.Start), new Vec2(85, 20)).Events[0];
        Assert.Equal((150.0, 20.0, 30.0, 15.0), (p.Station, p.Approach, p.Platform, p.Exit));

        p = (BusPocket)EditHandles.Move(road, Straight, Handle(road, HandleKind.End), new Vec2(160, 20)).Events[0];
        Assert.Equal((160.0, 30.0, 30.0, 10.0), (p.Station, p.Approach, p.Platform, p.Exit));

        var full = Handle(road, HandleKind.FullStart);
        Near.Equal(12, full.Offset); // 2 + 7 + 3
        p = (BusPocket)EditHandles.Move(road, Straight, full, new Vec2(100, 12.5)).Events[0];
        Near.Equal(3.5, p.Width);
    }

    [Fact]
    public void StopOnLaneHandlesOnPlatformEdge()
    {
        var road = With(SampleTemplates.FourLane(), new BusStopOnLane(100, 20, 2) { Side = Side.Left });
        var handles = EditHandles.For(road, Straight);
        Assert.Equal(new[] { 80.0, 90, 100 }, handles.Select(h => h.Station));
        Assert.All(handles, h => Near.Equal(11, h.Offset));

        var s = (BusStopOnLane)EditHandles.Move(road, Straight, Handle(road, HandleKind.End), new Vec2(110, 11)).Events[0];
        Assert.Equal((110.0, 30.0), (s.Station, s.Length));

        s = (BusStopOnLane)EditHandles.Move(road, Straight, Handle(road, HandleKind.Move), new Vec2(95, 0)).Events[0];
        Assert.Equal((105.0, 20.0), (s.Station, s.Length));
    }

    [Fact]
    public void DrivewayHasOneHandleOnCurb()
    {
        var road = With(SampleTemplates.FourLane(), new Driveway(80, 6, 8) { Side = Side.Right });
        var h = Assert.Single(EditHandles.For(road, Straight));
        Near.Equal(new Vec2(80, -9), h.Point);
        Assert.False(h.Across);
        var d = (Driveway)EditHandles.Move(road, Straight, h, new Vec2(90.3, -20)).Events[0];
        Near.Equal(90.3, d.Station);
    }

    [Fact]
    public void SideRoadHandlesMoveOnlyAlong()
    {
        var road = With(SampleTemplates.TwoLane(), new SideRoad(50, 150, 1.5, new[] { new Lane(3.5) }, 20, 20) { Side = Side.Right });
        var handles = EditHandles.For(road, Straight);
        Assert.All(handles, h => Assert.False(h.Across));
        Near.Equal(-(3.5 + 1.5 + 3.5), handles.Single(h => h.Kind == HandleKind.FullStart).Offset);
        var r = (SideRoad)EditHandles.Move(road, Straight, handles.Single(h => h.Kind == HandleKind.FullEnd), new Vec2(120, -40)).Events[0];
        Assert.Equal((50.0, 150.0, 20.0, 30.0), (r.From, r.To, r.TransitionIn, r.TransitionOut));
    }

    [Fact]
    public void HandlesOffAxisAreSkippedAndOtherEventsUntouched()
    {
        var road = With(
            SampleTemplates.TwoLane(),
            new Driveway(250, 6, 8) { Side = Side.Left },
            new Widening(-20, 30, 0, 3.5, 30, 10, WideningMode.LaneOuter) { Side = Side.Left });
        var handles = EditHandles.For(road, Straight);
        Assert.DoesNotContain(handles, h => h.EventIndex == 0);
        Assert.Equal(new[] { 10.0, 15, 20, 30 }, handles.Select(h => h.Station));

        var moved = EditHandles.Move(road, Straight, handles.Single(h => h.Kind == HandleKind.End), new Vec2(40, 0));
        Assert.Same(road.Events[0], moved.Events[0]);
        Assert.Equal(40.0, ((Widening)moved.Events[1]).To);
    }

    [Fact]
    public void HandlesFollowCurvedAxisAndStationStart()
    {
        var arc = new Path2(new Segment[] { new ArcSeg(new Vec2(0, 0), 100, 0, System.Math.PI / 2) });
        var road = new Road("r", "", SampleTemplates.TwoLane())
        {
            StationStart = 1000,
            Events = new RoadEvent[] { new Driveway(1000 + (System.Math.PI * 25), 6, 8) { Side = Side.Left } },
        };
        var h = Assert.Single(EditHandles.For(road, arc));

        // Слева от оси при движении против часовой — к центру: радиус 100 − 3,5.
        Near.Equal(96.5, h.Point.Length);
        var target = new Vec2(System.Math.Cos(0.3), System.Math.Sin(0.3)) * 120;
        var d = (Driveway)EditHandles.Move(road, arc, h, target).Events[0];
        Near.Equal(1030, d.Station, 0.01);
    }
}
