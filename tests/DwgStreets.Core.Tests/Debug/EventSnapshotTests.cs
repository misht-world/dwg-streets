using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Tests.Generation;
using Xunit;

namespace DwgStreets.Core.Tests.Debug;

/// <summary>SVG-снапшоты этапа 2: участки с отгонами и события. Ширины условные, это не нормы.</summary>
public class EventSnapshotTests
{
    /// <summary>Прямая 150 м, кривая R=150 влево, прямая.</summary>
    internal static Path2 Axis() => new PiPolyline(
        new[] { new Vec2(0, 0), new Vec2(200, 0), new Vec2(320, 60) },
        new double[] { 0, 150, 0 }).ToPath();

    [Fact]
    public void RegionWithTransitions()
    {
        var road = new Road("r", "", SampleTemplates.TwoLane())
        {
            Regions = new[] { new Region(60, 230, SampleTemplates.FourLane(), 40, 30) },
        };
        Snapshot.Match("event_region_transition", RoadSnapshotTests.Render("Участок ПК 0+60…2+30: 2 → 4 полосы, отгоны 40 и 30 м", Axis(), road));
    }

    [Fact]
    public void Widenings()
    {
        var road = new Road("r", "", SampleTemplates.FourLane())
        {
            Events = new RoadEvent[]
            {
                new Widening(40, 140, 1, 3.5, 30, 0, WideningMode.LaneInner) { Side = Side.Right },
                new Widening(60, 150, 1, 3.5, 25, 0, WideningMode.LaneOuter) { Side = Side.Left },
                new Widening(170, 260, 4, 2, 15, 15, WideningMode.Element) { Side = Side.Right },
            },
        };
        Snapshot.Match("event_widening", RoadSnapshotTests.Render("Уширения: полоса у оси справа, полоса снаружи слева, тротуар справа", Axis(), road));
    }

    [Fact]
    public void BusStops()
    {
        var road = new Road("r", "", PocketTemplate())
        {
            Events = new RoadEvent[]
            {
                new BusPocket(50, 25, 30, 20, 3, 2) { Side = Side.Right },
                new BusStopOnLane(170, 30, 2.5) { Side = Side.Left },
            },
        };
        Snapshot.Match("event_bus_stops", RoadSnapshotTests.Render("Карман справа (занимает газон), остановка на полосе слева", Axis(), road));
    }

    [Fact]
    public void SideRoad()
    {
        var road = new Road("r", "", PocketTemplate())
        {
            Events = new RoadEvent[]
            {
                new SideRoad(40, 220, 2, new[] { new Lane(3.5) }, 25, 25) { Side = Side.Right },
            },
        };
        Snapshot.Match("event_side_road", RoadSnapshotTests.Render("Боковой проезд справа ПК 0+40…2+20, разделительная 2 м", Axis(), road));
    }

    [Fact]
    public void Driveways()
    {
        var road = new Road("r", "", PocketTemplate())
        {
            Events = new RoadEvent[]
            {
                new Driveway(50, 6, 8) { Side = Side.Right },
                new Driveway(90, 5, 6, 60, ThroughSidewalk: false, Curb: false) { Side = Side.Right },
                new Driveway(70, 6, 10) { Side = Side.Left },
                new Driveway(220, 6, 8) { Side = Side.Left },
                new Driveway(240, 7, 8, 75, ThroughSidewalk: false) { Side = Side.Right },
            },
        };
        Snapshot.Match("event_driveways", RoadSnapshotTests.Render("Примыкания: борт в створе (серый), сквозной тротуар и с разрывом, косое 60° без борта, 75°, на кривой", Axis(), road));
    }

    /// <summary>2+2 полосы общего пользования, газон 4 м, тротуар 3 м.</summary>
    internal static RoadTemplate PocketTemplate() => new(
        "pocket",
        "Для карманов",
        new[]
        {
            TemplateElement.Carriageway(new Lane(3.5), new Lane(3.5)),
            TemplateElement.Of(ElementType.Green, 4),
            TemplateElement.Of(ElementType.Sidewalk, 3),
        });
}
