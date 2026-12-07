using System;
using System.Collections.Generic;
using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Tests.Debug;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

/// <summary>
/// Заливки — области между линиями. Улица по умолчанию: проезжая часть ±7, газон до ±7,75, велодорожка до ±10,25,
/// тротуар до ±13,25. Площади сходятся с аналитическими: каждая точка залита ровно один раз.
/// </summary>
public class FillsTests
{
    private static double Sum(IEnumerable<Fill> fills, ElementType? type = null) => fills.Where(f => type is null || f.Type == type).Sum(f => f.Area);

    [Fact]
    public void StraightStreetIsFilledElementByElement()
    {
        var roads = new Dictionary<string, JunctionRoad> { ["s"] = new(JunctionSnapshotTests.Line(0, 0, 200, 0), StreetTemplates.NewStreet("s", "s", StreetSnapshotTests.DefaultTemplate())) };
        var (fills, _, _) = FillSnapshotTests.Build(roads, null);
        Assert.Equal(7, fills.Count);
        Near.Equal(2800, Sum(fills, ElementType.Carriageway), 1e-6);
        Near.Equal(300, Sum(fills, ElementType.Green), 1e-6);
        Near.Equal(1000, Sum(fills, ElementType.Bike), 1e-6);
        Near.Equal(1200, Sum(fills, ElementType.Sidewalk), 1e-6);
    }

    [Fact]
    public void CrossFillsAddUpWithoutGapsOrOverlaps()
    {
        var t = StreetSnapshotTests.DefaultTemplate();
        var roads = JunctionSnapshotTests.Roads(("a", JunctionSnapshotTests.Line(-100, 0, 100, 0), t), ("b", JunctionSnapshotTests.Line(0, -90, 0, 90), t));
        var (fills, _, warnings) = FillSnapshotTests.Build(roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12));
        Assert.Empty(warnings);
        var fillet = 1 - (Math.PI / 4);

        // Проезжая часть: две полосы по 14 м минус общий квадрат плюс четыре угла R 12.
        Near.Equal((200 * 14) + (180 * 14) - (14 * 14) + (4 * fillet * 144), Sum(fills, ElementType.Carriageway), 1e-3);

        // Всё вместе: полосы по 26,5 м, углы — по наружной линии тротуара (R 12 − 6,25 = 5,75).
        Near.Equal((200 * 26.5) + (180 * 26.5) - (26.5 * 26.5) + (4 * fillet * 5.75 * 5.75), Sum(fills), 1e-3);
    }

    [Fact]
    public void TurnFillsTheOuterCornerByExtendedLines()
    {
        // «2 полосы»: кромка ±3,5, газон до ±5,5, тротуар до ±7,75. Внешний угол — квадрат 7,75 × 7,75 продлением линий.
        var t = SampleTemplates.TwoLane();
        var roads = JunctionSnapshotTests.Roads(("a", JunctionSnapshotTests.Line(-90, 0, 0, 0), t), ("b", JunctionSnapshotTests.Line(0, 0, 0, 80), t));
        var (fills, _, _) = FillSnapshotTests.Build(roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 10));
        var fillet = 1 - (Math.PI / 4);
        Near.Equal((90 * 15.5) + (80 * 15.5) + (fillet * 5.75 * 5.75), Sum(fills), 1e-3);
        Near.Equal((90 * 7) + (80 * 7) + (fillet * 100), Sum(fills, ElementType.Carriageway), 1e-3);
    }
}
