using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Tests.Debug;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

public class CrossSectionTests
{
    private static double TotalWidth(CrossSection cs, Side side, double d) => cs.On(side).Sum(s => s.Width.At(d));

    [Fact]
    public void BaseTemplateOnly()
    {
        var cs = CrossSection.Build(new Road("r", "", SampleTemplates.FourLane()), 200);
        Assert.Empty(cs.Warnings);
        Assert.Equal(6, cs.Left.Count); // разделительная, 2 полосы, газон, велодорожка, тротуар
        Near.Equal(17.5, TotalWidth(cs, Side.Left, 100));
        Near.Equal(-17.5, cs.Right[cs.Right.Count - 1].OuterOffset.At(10));
    }

    [Fact]
    public void RegionTransitionsAreLinear()
    {
        var road = new Road("r", "", SampleTemplates.TwoLane())
        {
            StationStart = 1000,
            Regions = new[] { new Region(1100, 1300, SampleTemplates.FourLane(), 40, 20) },
        };
        var cs = CrossSection.Build(road, 400);
        Assert.Empty(cs.Warnings);
        Near.Equal(7.75, TotalWidth(cs, Side.Left, 50));
        Near.Equal(17.5, TotalWidth(cs, Side.Left, 200));
        Near.Equal((7.75 + 17.5) / 2, TotalWidth(cs, Side.Left, 120));
        Near.Equal((7.75 + 17.5) / 2, TotalWidth(cs, Side.Left, 290));
        Near.Equal(7.75, TotalWidth(cs, Side.Left, 350));
        Assert.Equal(1, cs.TemplateIndexAt(150));
        Assert.Equal(0, cs.TemplateIndexAt(300));
    }

    [Fact]
    public void AdjacentRegionsUseOnlyIncomingTransition()
    {
        var road = new Road("r", "", SampleTemplates.TwoLane())
        {
            Regions = new[]
            {
                new Region(0, 100, SampleTemplates.FourLane(), 0, 50),
                new Region(100, 200, SampleTemplates.TwoLane(), 20, 0),
            },
        };
        var cs = CrossSection.Build(road, 200);
        Near.Equal(17.5, TotalWidth(cs, Side.Left, 99)); // нет отгона в конце первого участка
        Near.Equal((7.75 + 17.5) / 2, TotalWidth(cs, Side.Left, 110));
    }

    [Fact]
    public void OverlappingRegionIsSkippedWithWarning()
    {
        var road = new Road("r", "", SampleTemplates.TwoLane())
        {
            Regions = new[] { new Region(0, 100, SampleTemplates.FourLane()), new Region(50, 150, SampleTemplates.FourLane()) },
        };
        var cs = CrossSection.Build(road, 200);
        Assert.Contains(cs.Warnings, w => w.Contains("перекрывает"));
    }

    [Fact]
    public void PocketAndPlatformTakeGreenAndSidewalkBypassesPlatform()
    {
        var road = new Road("r", "", EventSnapshotTests.PocketTemplate())
        {
            Events = new RoadEvent[] { new BusPocket(50, 20, 30, 20, 3, 2) { Side = Side.Right } },
        };
        var cs = CrossSection.Build(road, 200);
        Assert.Empty(cs.Warnings);
        // Газон 4 м: карман 3 + зона площадки 2 — газон занят весь, тротуар обходит площадку на 1 м наружу.
        Near.Equal(15, TotalWidth(cs, Side.Right, 85));
        Near.Equal(14, TotalWidth(cs, Side.Right, 130)); // за остановкой внешний край на месте
        var green = cs.Right.Single(s => s.Type == ElementType.Green);
        Near.Equal(0, green.Width.At(85));
        Near.Equal(4 - 1.5 - 1, green.Width.At(60)); // середина отгона въезда
        Near.Equal(4, green.Width.At(130));
        var zone = cs.Right.Single(s => s.Type == ElementType.Gap);
        Near.Equal(2, zone.Width.At(85));
        var platform = Assert.Single(cs.Platforms);
        Near.Equal(-10, platform.Anchor.OuterOffset.At(85));
    }

    [Fact]
    public void LeftPocketRunsAgainstStationing()
    {
        // Слева движение против пикетажа: въезд у ПК 150, площадка 130 … 100, выезд к ПК 90.
        var pocket = new BusPocket(150, 20, 30, 10, 3, 2) { Side = Side.Left };
        Assert.Equal((90.0, 150.0), (pocket.StartStation, pocket.EndStation));
        var cs = CrossSection.Build(new Road("r", "", EventSnapshotTests.PocketTemplate()) { Events = new RoadEvent[] { pocket } }, 200);
        var slot = cs.Left.Single(s => s.Default.Lane?.Usage == LaneUsage.BusShared);
        Near.Equal(1.5, slot.Width.At(95));
        Near.Equal(3, slot.Width.At(115));
        Near.Equal(1.5, slot.Width.At(140));
        var platform = Assert.Single(cs.Platforms);
        Near.Equal(100, platform.From);
        Near.Equal(130, platform.To);
    }

    [Fact]
    public void PocketNextToBusLaneWarns()
    {
        var road = new Road("r", "", SampleTemplates.FourLane())
        {
            Events = new RoadEvent[] { new BusPocket(50, 20, 30, 20, 3, 2) { Side = Side.Left } },
        };
        var cs = CrossSection.Build(road, 200);
        Assert.Contains(cs.Warnings, w => w.Contains("карман не нужен"));
    }

    [Fact]
    public void InnerWideningTakesMedian()
    {
        var road = new Road("r", "", SampleTemplates.FourLane())
        {
            Events = new RoadEvent[] { new Widening(40, 140, 1, 2, 20, 0, WideningMode.LaneInner) { Side = Side.Right } },
        };
        var cs = CrossSection.Build(road, 200);
        Assert.Empty(cs.Warnings);
        Near.Equal(17.5, TotalWidth(cs, Side.Right, 100));
        Assert.Equal(0, cs.Right[0].Width.At(100)); // разделительная занята полосностью
        Assert.Equal(ElementType.Carriageway, cs.Right[1].Type);
        Near.Equal(2, cs.Right[1].Width.At(100));
        Assert.Equal(cs.Right[2].Group, cs.Right[1].Group);
    }

    [Fact]
    public void ElementWideningShiftsOuterElements()
    {
        var road = new Road("r", "", SampleTemplates.TwoLane())
        {
            Events = new RoadEvent[] { new Widening(40, 140, 1, 1.5, 0, 0, WideningMode.Element) { Side = Side.Left } },
        };
        var cs = CrossSection.Build(road, 200);
        Near.Equal(7.75 + 1.5, TotalWidth(cs, Side.Left, 100));
        Near.Equal(3.5, cs.Left[1].Width.At(100));
    }

    [Fact]
    public void SideRoadInsertsSeparatorAndLanes()
    {
        var road = new Road("r", "", EventSnapshotTests.PocketTemplate())
        {
            Events = new RoadEvent[] { new SideRoad(40, 200, 2, new[] { new Lane(3.5) }, 20, 20) { Side = Side.Right } },
        };
        var cs = CrossSection.Build(road, 300);
        Assert.Equal(
            new[] { ElementType.Carriageway, ElementType.Carriageway, ElementType.Median, ElementType.Carriageway, ElementType.Green, ElementType.Sidewalk },
            cs.Right.Select(s => s.Type));
        Assert.True(cs.Right[3].IsSideRoad);
        Near.Equal(14 + 5.5, TotalWidth(cs, Side.Right, 100));
        var outermost = cs.OutermostCarriagewayAt(Side.Right, 100);
        Assert.Same(cs.Right[3], Assert.Single(outermost));
        Assert.Equal(2, cs.OutermostCarriagewayAt(Side.Right, 250).Count);
    }

    [Fact]
    public void ElementAtFindsSlotAndIndex()
    {
        var cs = CrossSection.Build(new Road("r", "", SampleTemplates.FourLane()), 100);
        var hit = cs.ElementAt(50, -10)!.Value; // правый газон: 9 … 12
        Assert.Equal(ElementType.Green, hit.Slot.Type);
        Assert.Equal(2, hit.Attr.ElementIndex);
        var lane = cs.ElementAt(50, 6)!.Value;
        Assert.Equal(1, lane.Attr.ElementIndex);
        Assert.Equal(LaneUsage.BusDedicated, lane.Attr.Lane!.Usage);
        Assert.Null(cs.ElementAt(50, 30));
    }

    [Fact]
    public void EventOutsideAxisIsReported()
    {
        var road = new Road("r", "", SampleTemplates.TwoLane())
        {
            Events = new RoadEvent[] { new Driveway(500, 5, 5) { Side = Side.Left } },
        };
        Assert.Contains(CrossSection.Build(road, 100).Warnings, w => w.Contains("вне оси"));
    }

    [Fact]
    public void BikePathEndsWithDeadEndAndSidewalkTakesItsPlace()
    {
        // 2 полосы (газон 2, тротуар 2,25) → 4 полосы (газон 3, велодорожка 2,5, тротуар 3), отгон 60…100.
        var road = new Road("r", "", SampleTemplates.TwoLane())
        {
            Regions = new[] { new Region(60, 230, SampleTemplates.FourLane(), 40, 30) },
        };
        var cs = CrossSection.Build(road, 300);
        var bike = cs.Left.Single(s => s.Type == ElementType.Bike);
        var sidewalk = cs.Left.Single(s => s.Type == ElementType.Sidewalk);

        // Зона «велодорожка + тротуар» 2,25 → 5,5; велодорожка 2,5 помещается при зоне ≥ 4,75: на 60 + 40·2,5/3,25.
        var deadEnd = 60 + (40 * 2.5 / 3.25);
        Near.Equal(0, bike.Width.Left(deadEnd));
        Near.Equal(2.5, bike.Width.Right(deadEnd));
        Near.Equal(0, bike.Width.At(85));
        Near.Equal(2.5, bike.Width.At(95));
        Near.Equal(2.25 + (3.25 * 25 / 40), sidewalk.Width.At(85)); // тротуар занимает всю зону
        Near.Equal(2.25 + (3.25 * 35 / 40) - 2.5, sidewalk.Width.At(95));
        Near.Equal(3, sidewalk.Width.At(150));

        // Отгон в конце участка (200…230): велодорожка кончается тупиком.
        Near.Equal(2.5, bike.Width.At(205));
        Near.Equal(0, bike.Width.At(229));
    }
}
