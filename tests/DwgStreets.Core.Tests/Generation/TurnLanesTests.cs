using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

public class TurnLanesTests
{
    private static readonly Road Road = new("r", "", SampleTemplates.FourLane()) { StationStart = 1000 };

    [Fact]
    public void RightTurnBeforeJunctionOnArmTowardSmallerStations()
    {
        // Узел на ПК 12+00, ветвь к меньшим пикетам: к узлу едут по пикетажу — правая сторона.
        var w = TurnLanes.Make(Road, 400, 1200, -1, TurnDirection.Right, after: false, 70, 30);
        Assert.Equal(Side.Right, w.Side);
        Assert.Equal(WideningMode.LaneOuter, w.Mode);
        Assert.Equal((1100.0, 1200.0, 30.0, 0.0), (w.From, w.To, w.TransitionIn, w.TransitionOut));
        Assert.Equal(1, w.ElementIndex); // проезжая часть — второй элемент шаблона
        Near.Equal(3.5, w.Width); // как у крайней полосы
    }

    [Fact]
    public void LeftTurnBeforeJunctionOnArmTowardLargerStations()
    {
        var w = TurnLanes.Make(Road, 400, 1200, 1, TurnDirection.Left, after: false, 70, 30);
        Assert.Equal(Side.Left, w.Side);
        Assert.Equal(WideningMode.LaneInner, w.Mode);
        Assert.Equal((1200.0, 1300.0, 0.0, 30.0), (w.From, w.To, w.TransitionIn, w.TransitionOut));
    }

    [Fact]
    public void LaneAfterJunctionIsOnDepartureSide()
    {
        var w = TurnLanes.Make(Road, 400, 1200, 1, TurnDirection.Right, after: true, 70, 30);
        Assert.Equal(Side.Right, w.Side);
        Assert.Equal((1200.0, 1300.0, 0.0, 30.0), (w.From, w.To, w.TransitionIn, w.TransitionOut));
    }

    [Fact]
    public void WidthFollowsNeighborLaneAndBuildsWithoutWarnings()
    {
        var road = new Road("r", "", SampleTemplates.Asymmetric());
        var w = TurnLanes.Make(road, 400, 200, -1, TurnDirection.Right, after: false, 70, 30);
        Near.Equal(3.5, w.Width);
        var cs = CrossSection.Build(road with { Events = new RoadEvent[] { w } }, 400);
        Assert.NotNull(cs.SlotOf(w));
        Assert.DoesNotContain(cs.Warnings, m => m.Contains("не найден"));
    }

    [Fact]
    public void RejectsBadInput()
    {
        Assert.Throws<System.ArgumentOutOfRangeException>(() => TurnLanes.Make(Road, 400, 1200, 0, TurnDirection.Right, false, 70, 30));
        Assert.Throws<GeometryException>(() => TurnLanes.Make(Road, 400, 1200, 1, TurnDirection.Right, false, 0, 30));
    }
}
