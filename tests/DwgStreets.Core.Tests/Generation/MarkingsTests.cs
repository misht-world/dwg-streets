using System;
using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;
using DwgStreets.Core.Tests.Debug;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

/// <summary>
/// Разметка переходов: зебра (полосы 0,4 с шагом 1,0 вдоль улицы, целое число, посередине) через проезжую часть и
/// через велодорожку; у велопереезда — чёрточки 0,5 × 0,5 с шагом 1,0 у обеих кромок, середина свободна.
/// </summary>
public class MarkingsTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    private static readonly MarkingStyle Style = MarkingStyle.Default;

    [Fact]
    public void ZebraIsCentredWholeStripesAlongTheStreet()
    {
        // Проезжая часть 14 м поперёк: 14 полос (13 шагов + 0,4 = 13,4), по 0,3 м от кромок.
        var stripes = Markings.Zebra(new Vec2(0, -7), new Vec2(0, 7), new Vec2(1, 0), 4, Style);
        Assert.Equal(14, stripes.Count);
        Assert.All(stripes, s => { Near.Equal(4, s.Length, 1e-9); Near.Equal(0, s.Start.Y - s.End.Y, 1e-9); });
        Near.Equal(-7 + 0.3 + 0.2, stripes.Min(s => s.Start.Y), 1e-9);
        Near.Equal(7 - 0.3 - 0.2, stripes.Max(s => s.Start.Y), 1e-9);

        // Велодорожка 2,5 м — три полосы; уже полосы — ни одной.
        Assert.Equal(3, Markings.Zebra(new Vec2(0, 0), new Vec2(0, 2.5), new Vec2(1, 0), 4, Style).Count);
        Assert.Empty(Markings.Zebra(new Vec2(0, 0), new Vec2(0, 0.3), new Vec2(1, 0), 4, Style));
    }

    [Fact]
    public void BikeDashesRunAlongBothEdgesLeavingTheMiddleFree()
    {
        var dashes = Markings.BikeDashes(new Vec2(0, -7), new Vec2(0, 7), 2.5, Style);
        Assert.Equal(28, dashes.Count);
        Assert.Equal(new[] { -1.0, 1.0 }, dashes.Select(d => Math.Round(d.Start.X, 6)).Distinct().OrderBy(x => x).ToArray());
        Assert.All(dashes, d => Near.Equal(0.5, d.Length, 1e-9));
    }

    private static Street WithCrossing(ElementTemplate template, out string id)
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var (with, e) = ElementEdits.Add(Straight, street, template, new Vec2(100, -20), new Vec2(100, 20));
        id = e.Id;
        return with;
    }

    [Fact]
    public void CrossingGetsZebraOnTheRoadAndOnBothBikeLanes()
    {
        // Улица по умолчанию: проезжая часть 14 м, велодорожки 2,5 м с обеих сторон, переход (3 м) перпендикулярно.
        var street = WithCrossing(CrossSidewalkTests.CrossSidewalk(), out var id);
        var g = RoadGenerator.Generate(Straight, street);
        Assert.Empty(g.Warnings);
        var zebra = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Zebra).ToList();
        Assert.All(zebra, c => Assert.Equal((OutputLayer.Marking, 0.4), (c.Layer, c.Width)));
        Assert.Equal(14, zebra.Count(c => Math.Abs(c.Path.Start.Y) < 7));
        Assert.Equal(6, zebra.Count(c => Math.Abs(c.Path.Start.Y) > 7.75 && Math.Abs(c.Path.Start.Y) < 10.25));
        Assert.All(zebra, c => Near.Equal(CrossSidewalkTests.CrossSidewalk().Width, c.Path.Length, 1e-9));

        // Выключили зебру через проезжую часть — остаётся только на велодорожках; и её — нет совсем.
        var noRoad = ElementEdits.SetZebra(street, id, zebra: false);
        Assert.Equal(6, RoadGenerator.Generate(Straight, noRoad).Curves.Count(c => c.Role == RoadGenerator.Roles.Zebra));
        var none = ElementEdits.SetZebra(noRoad, id, onBike: false);
        Assert.DoesNotContain(RoadGenerator.Generate(Straight, none).Curves, c => c.Role == RoadGenerator.Roles.Zebra);

        // Флаги сохраняются в чертеже; в старых записях их нет — разметка есть.
        var saved = StreetSerializer.Deserialize(StreetSerializer.Serialize(none)).Elements.Single(e => e.Id == id).Cross!;
        Assert.False(saved.Zebra);
        Assert.False(saved.ZebraOnBike);
    }

    [Fact]
    public void SkewedCrossingStripesStayInsideItsEdges()
    {
        // Переход 3 м под 60°: полосы вдоль улицы, концы не выходят за кромки перехода.
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var dir = Vec2.FromAngle(60 * Math.PI / 180);
        var (with, _) = ElementEdits.Add(Straight, street, CrossSidewalkTests.CrossSidewalk(), new Vec2(100, 0) - (dir * 20), new Vec2(100, 0) + (dir * 20));
        var g = RoadGenerator.Generate(Straight, with);
        var stripes = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Zebra && Math.Abs(c.Path.Start.Y) < 7).ToList();
        Assert.NotEmpty(stripes);
        var n = dir.PerpLeft;
        foreach (var s in stripes)
        {
            var half = new Vec2(0, 0.2);
            foreach (var corner in new[] { s.Path.Start + half, s.Path.Start - half, s.Path.End + half, s.Path.End - half })
            {
                Assert.True(Math.Abs((corner - new Vec2(100, 0)).Dot(n)) <= 1.5 + 1e-6);
            }
        }
    }

    [Fact]
    public void BikeCrossingGetsDashesOnlyOverTheRoad()
    {
        var street = WithCrossing(CrossSidewalkTests.BikeCrossing(), out var id);
        var g = RoadGenerator.Generate(Straight, street);
        var dashes = g.Curves.Where(c => c.Role == RoadGenerator.Roles.BikeCrossingMark).ToList();
        Assert.Equal(28, dashes.Count);
        Assert.All(dashes, c => Assert.True(Math.Abs(c.Path.Start.Y) < 7 && Math.Abs(c.Path.End.Y) < 7));
        Assert.DoesNotContain(g.Curves, c => c.Role == RoadGenerator.Roles.Zebra);
        Assert.DoesNotContain(RoadGenerator.Generate(Straight, ElementEdits.SetZebra(street, id, zebra: false)).Curves, c => c.Role == RoadGenerator.Roles.BikeCrossingMark);
    }
}
