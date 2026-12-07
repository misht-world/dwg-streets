using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>Правки элементов: добавление щелчками, положение оси, соседи, ширина.</summary>
public class ElementEditsTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    private static Street FourLane() => StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());

    [Fact]
    public void ClicksGiveSideAndStations()
    {
        // Щелчки у правой кромки (y = −9), второй — до первого: порядок не важен.
        var (street, lane) = ElementEdits.Add(Straight, FourLane(), AttachedTests.ExtraLane(), new Vec2(150, -9), new Vec2(50, -9.2));
        Assert.Equal(Side.Right, lane.Side);
        Assert.Equal(new[] { 50.0, 80, 120, 150 }, lane.Profile.Points.Select(p => System.Math.Round(p.S, 6)));
        Assert.Same(lane, street.Elements[^1]);

        // Слева карман идёт против хода оси.
        var (_, pocket) = ElementEdits.Add(Straight, FourLane(), AttachedTests.Pocket(), new Vec2(120, 9));
        Assert.Equal((Side.Left, 70.0, 120.0), (pocket.Side, pocket.Profile.Points[0].S, pocket.Profile.Points[3].S));
        Assert.Throws<GeometryException>(() => ElementEdits.Add(Straight, FourLane(), AttachedTests.Pocket(), new Vec2(100, 0)));
    }

    [Fact]
    public void JustificationMovesOnlyTheAxis()
    {
        var street = FourLane();
        var id = street.Elements.Single(e => e.Type == ElementType.Sidewalk && e.Side == Side.Right).Id;
        double Inner(Street s) => CrossSection.Build(s, 200).Right.Single(x => x.Attr.ElementId == id).InnerOffset.At(100);
        var before = Inner(street);
        var moved = ElementEdits.SetJustification(street, id, Justification.Left);
        Near.Equal(before, Inner(moved));

        // Слева по ходу оси = внутренняя кромка правого тротуара.
        Near.Equal(-14.5, ElementAxes.Build(Straight, moved, moved.Elements.Single(e => e.Id == id))!.PointAt(100).Y);
    }

    [Fact]
    public void WidthAndNeighborsOfAttached()
    {
        var (street, lane) = ElementEdits.Add(Straight, FourLane(), AttachedTests.ExtraLane(), new Vec2(50, -9), new Vec2(150, -9));
        street = ElementEdits.SetWidth(street, lane.Id, 3.0);
        var changed = street.Elements.Single(e => e.Id == lane.Id);
        Assert.Equal(new[] { 0.0, 3, 3, 0 }, changed.Profile.Points.Select(p => p.Offset));
        Assert.Equal(3.0, ElementEdits.WidthOf(changed));
        Assert.Equal(3.0, changed.Element.TotalWidth);

        // Соседи «газон» — тротуар возвращается на место.
        street = ElementEdits.SetNeighbors(street, lane.Id, NeighborMode.FillGreen);
        Near.Equal(-14.5, CrossSection.Build(street, 200).Right.Single(s => s.Type == ElementType.Sidewalk).InnerOffset.At(100));
    }

    [Fact]
    public void WidthOfOrdinaryKeepsCenter()
    {
        var street = FourLane();
        var id = street.Elements.Single(e => e.Type == ElementType.Sidewalk && e.Side == Side.Right).Id;
        street = ElementEdits.SetJustification(street, id, Justification.Right);
        Slot Of(Street s) => CrossSection.Build(s, 200).Right.Single(x => x.Attr.ElementId == id);
        var before = Of(street);
        var mid = (before.InnerOffset.At(100) + before.OuterOffset.At(100)) / 2;
        var slot = Of(ElementEdits.SetWidth(street, id, 4));
        Near.Equal(mid, (slot.InnerOffset.At(100) + slot.OuterOffset.At(100)) / 2);
        Near.Equal(4, slot.Width.At(100));
    }
}
