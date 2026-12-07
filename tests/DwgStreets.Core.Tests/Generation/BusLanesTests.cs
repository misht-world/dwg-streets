using System.Collections.Generic;
using System.IO;
using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;
using DwgStreets.Core.Tests.Debug;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

/// <summary>
/// Выделенная полоса ОТ (пользователь, 2026-12-07): в улице (назначение полосы) или участком, как доп. полоса;
/// ширина 3,75 м; разметка — буква «А» высотой 5 м в начале участка и после каждого перекрёстка.
/// </summary>
public class BusLanesTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    private static readonly MarkingStyle Style = MarkingStyle.Default;

    internal static ElementTemplate BusLane() =>
        ElementTemplate.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "elements", "bus_lane.json")));

    /// <summary>Улица по умолчанию, справа полоса ОТ от 40 до 190 м (полная ширина — 70…160 м).</summary>
    private static Street WithBusLane()
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        return ElementEdits.Add(Straight, street, BusLane(), new Vec2(40, -edge - 1), new Vec2(190, -edge - 1)).Street;
    }

    private static List<double> LetterStations(Street street, params JunctionArms[] junctions) =>
        BusLanes.Places(Straight, CrossSection.Build(street, Straight.Length), junctions, Style).Select(p => p.Base.X).OrderBy(x => x).ToList();

    [Fact]
    public void BusLaneTileIsAWideExtraLane()
    {
        var t = BusLane();
        Assert.Equal((AttachKind.ExtraLane, LaneUsage.BusDedicated, 3.75), (t.Kind, t.Usage, t.Width));
        var street = WithBusLane();
        var lane = street.Elements.Single(e => e.Attach == AttachKind.ExtraLane);
        Assert.Equal(new Lane(3.75, LaneUsage.BusDedicated), lane.Element.Lanes.Single());

        // Линия между полосой ОТ и соседней — на слое полосы ОТ; назначение сохраняется в чертеже.
        var g = RoadGenerator.Generate(Straight, street);
        Assert.Contains(g.Curves, c => c.Layer == OutputLayer.LaneBus && c.Role == RoadGenerator.Roles.LaneDivider);
        var saved = StreetSerializer.Deserialize(StreetSerializer.Serialize(street));
        Assert.Equal(LaneUsage.BusDedicated, saved.Elements.Single(e => e.Id == lane.Id).Element.Lanes.Single().Usage);
    }

    [Fact]
    public void LetterAtTheStartOfFullWidthAndAfterEachJunction()
    {
        var street = WithBusLane();

        // Узла нет — одна буква: 5 м после конца отгона (70 м), по середине полосы ОТ.
        var places = BusLanes.Places(Straight, CrossSection.Build(street, 200), null, Style);
        var (at, dir) = Assert.Single(places);
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        Near.Equal(new Vec2(75, -edge - 1.875), at, 1e-6);
        Near.Equal(new Vec2(1, 0), dir, 1e-9);

        // Перекрёсток в 120 м, зона узла ±15 м: вторая буква — 5 м за зоной.
        var j = new JunctionArms(new Vec2(120, 0), new[] { new Vec2(1, 0), new Vec2(0, 1), new Vec2(-1, 0), new Vec2(0, -1) })
        {
            Reach = new Dictionary<int, double> { [1] = 15, [-1] = 15 },
        };
        Assert.Equal(new[] { 75.0, 140.0 }, LetterStations(street, j).Select(x => System.Math.Round(x, 6)).ToArray());

        // Узел у начала участка: буква не в зоне узла, а сразу за ней.
        var early = j with { Point = new Vec2(72, 0) };
        Assert.Equal(new[] { 92.0 }, LetterStations(street, early).Select(x => System.Math.Round(x, 6)).ToArray());

        // На плане — три линии с шириной на букву.
        var g = RoadGenerator.Generate(Straight, street, junctions: new[] { j });
        var letters = g.Curves.Where(c => c.Role == RoadGenerator.Roles.BusLetter).ToList();
        Assert.Equal(6, letters.Count);
        Assert.All(letters, c => Assert.Equal((OutputLayer.Marking, 0.3), (c.Layer, c.Width)));
    }

    [Fact]
    public void BusLaneInTheStreetCrossSectionRunsTheOtherWayOnTheLeft()
    {
        // Полоса ОТ в поперечнике улицы (крайняя полоса обеих сторон): буквы в начале улицы по ходу каждой стороны.
        var template = StreetSnapshotTests.DefaultTemplate();
        var elements = template.Left.Select(e => e.Type == ElementType.Carriageway
            ? e with { Lanes = e.Lanes.Select((l, i) => i == e.Lanes.Count - 1 ? new Lane(Lane.BusWidth, LaneUsage.BusDedicated) : l).ToList() }
            : e).ToList();
        var street = StreetTemplates.NewStreet("s", "", template with { Left = elements, Right = elements });
        var places = BusLanes.Places(Straight, CrossSection.Build(street, 200), null, Style);
        Assert.Equal(2, places.Count);
        Assert.Contains(places, p => System.Math.Abs(p.Base.X - 5) < 1e-6 && p.Direction.X > 0 && p.Base.Y < 0);
        Assert.Contains(places, p => System.Math.Abs(p.Base.X - 195) < 1e-6 && p.Direction.X < 0 && p.Base.Y > 0);
    }
}
