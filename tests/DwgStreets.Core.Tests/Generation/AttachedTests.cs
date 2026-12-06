using System.IO;
using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;
using DwgStreets.Core.Tests.Debug;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

/// <summary>Доп. полосы и карманы (этап 2): ширина по профилю, сдвиг соседей, газон, оси.</summary>
public class AttachedTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    internal static ElementTemplate ExtraLane() => Shipped("extra_lane.json");

    internal static ElementTemplate Pocket() => Shipped("pocket.json");

    private static ElementTemplate Shipped(string file) =>
        ElementTemplate.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "elements", file)));

    internal static Street With(Street street, StreetElement e) => street with { Elements = street.Elements.Append(e).ToList() };

    /// <summary>Y оси в точке с абсциссой <paramref name="x"/> (основная ось — по X).</summary>
    private static double YAt(Path2 axis, double x) => axis.PointAt(axis.ClosestParameter(new Vec2(x, axis.PointAt(0).Y))).Y;

    private static Slot Of(CrossSection cs, Side side, string id) => cs.On(side).Single(s => s.Attr.ElementId == id);

    [Fact]
    public void ShippedDefaultsAreFromSpec()
    {
        var lane = ExtraLane();
        Assert.Equal((AttachKind.ExtraLane, 3.5, 30.0, NeighborMode.Displace), (lane.Kind, lane.Width, lane.TaperIn, lane.Neighbors));
        var pocket = Pocket();
        Assert.Equal((2.75, 20.0, 20.0, 10.0, NeighborMode.FillGreen), (pocket.Width, pocket.TaperIn, pocket.Length!.Value, pocket.TaperOut, pocket.Neighbors));
        var errors = new System.Collections.Generic.List<string>();
        Assert.Equal(2, ElementTemplate.Load(errors, Path.Combine(Snapshot.RepoRoot(), "data", "elements")).Count);
        Assert.Empty(errors);
    }

    [Fact]
    public void ExtraLaneDisplacesOuterElements()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        var lane = ExtraLane().Create(street, Side.Right, 200, 50, 150);
        Assert.Equal("R3", lane.Id);
        street = With(street, lane);
        var cs = CrossSection.Build(street, 200);
        Assert.Empty(cs.Warnings);

        var slot = Of(cs, Side.Right, "R3");
        Assert.Equal(ElementType.Carriageway, slot.Type);
        Assert.Equal(cs.Right.First(s => s.Type == ElementType.Carriageway).Group, slot.Group); // та же проезжая часть
        Near.Equal(3.5, slot.Width.At(100));
        Near.Equal(1.75, slot.Width.At(65));
        Near.Equal(0, slot.Width.At(20));

        // Тротуар R2 сдвинут на ширину полосы, газон и велодорожка — тоже.
        var sidewalk = Of(cs, Side.Right, "R2");
        Near.Equal(-(14.5 + 3.5), sidewalk.InnerOffset.At(100));
        Near.Equal(-(14.5 + 1.75), sidewalk.InnerOffset.At(65));
        Near.Equal(-14.5, sidewalk.InnerOffset.At(20));
        Near.Equal(-(9 + 3.5), cs.Right.Single(s => s.Type == ElementType.Green && s.Width.At(100) > 0).InnerOffset.At(100));

        // Ось тротуара на чертеже — тоже сдвинута.
        Near.Equal(-(16 + 3.5), ElementAxes.Build(Straight, street, street.Elements.Single(e => e.Id == "R2"))!.PointAt(100).Y);
    }

    [Fact]
    public void PocketEatsGreenAndSidewalkStays()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane()); // газон 3 м
        var pocket = Pocket().Create(street, Side.Right, 200, 50);
        Assert.Equal((50.0, 100.0), (pocket.Profile.Points[0].S, pocket.Profile.Points[3].S));
        street = With(street, pocket);
        var cs = CrossSection.Build(street, 200);
        Assert.Contains("Велодорожка R1 ближе 0.75", Assert.Single(cs.Warnings)); // газона осталось 0,25 м
        Near.Equal(-14.5, Of(cs, Side.Right, "R2").InnerOffset.At(80));
        var green = cs.Right.Single(s => s.Type == ElementType.Green && s.Width.At(80) > 0);
        Near.Equal(3 - 2.75, green.Width.At(80));
        Near.Equal(3, cs.Right.Single(s => s.Type == ElementType.Green && s.Width.At(150) > 0).Width.At(150));
    }

    [Fact]
    public void PocketWiderThanGreenWarns()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.TwoLane()); // газон 2 м
        street = With(street, Pocket().Create(street, Side.Right, 200, 50));
        Assert.Contains(CrossSection.Build(street, 200).Warnings, w => w.Contains("заходит на проезжую часть"));
    }

    [Fact]
    public void LeftPocketRunsAgainstAxisAndLaneToTheEndHasNoReturn()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.TwoLane());
        var pocket = Pocket().Create(street, Side.Left, 200, 150);
        Assert.Equal(new[] { 100.0, 110, 130, 150 }, pocket.Profile.Points.Select(p => p.S));
        Assert.Equal(0, pocket.Profile.Points[3].Offset);

        var lane = ExtraLane().Create(street, Side.Right, 200, 120, 199.5);
        Assert.True(lane.Profile.ToEnd);
        Assert.Equal(3.5, lane.Profile.On(260)!.Offset.At(255)); // ось удлинилась — полоса до конца
        Assert.Throws<GeometryException>(() => ExtraLane().Create(street, Side.Right, 200, 100, 140));
        Assert.Throws<GeometryException>(() => Pocket().Create(street, Side.Right, 200, 170));
    }

    [Theory]
    [InlineData(Justification.Center)]
    [InlineData(Justification.Right)] // справа по ходу — внешняя кромка
    public void AxisRoundTripsWithJustification(Justification justification)
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        var lane = ExtraLane().Create(street, Side.Right, 200, 50, 150) with { Justification = justification };
        street = With(street, lane);
        var axis = ElementAxes.Build(Straight, street, lane)!;
        Near.Equal(-(9 + (3.5 * lane.OutwardFraction)), YAt(axis, 100));
        var again = ElementAxes.ProfileFrom(Straight, street, lane, axis);
        Assert.Equal(lane.Profile.Points.Count, again.Points.Count);
        for (var i = 0; i < 4; i++)
        {
            Near.Equal(lane.Profile.Points[i].S, again.Points[i].S, 1e-6);
            Near.Equal(lane.Profile.Points[i].Offset, again.Points[i].Offset, 1e-6);
        }
    }

    [Fact]
    public void InnerAxisMovesEndsKeepingTapers()
    {
        // Ось по внутренней кромке лежит на кромке проезжей части; конец передвинули привязкой на 10 м раньше.
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        var lane = ExtraLane().Create(street, Side.Right, 200, 50, 150) with { Justification = Justification.Left };
        Assert.Equal(0, lane.OutwardFraction);
        street = With(street, lane);
        var axis = ElementAxes.Build(Straight, street, lane)!;
        Near.Equal(-9, YAt(axis, 100));
        var moved = new Path2(new Segment[] { new LineSeg(new Vec2(40, -9), new Vec2(150, -9)) });
        var again = ElementAxes.ProfileFrom(Straight, street, lane, moved);
        Assert.Equal(new[] { 40.0, 70, 120, 150 }, again.Points.Select(p => System.Math.Round(p.S, 6)));
        Assert.Equal(new[] { 0.0, 3.5, 3.5, 0 }, again.Points.Select(p => p.Offset));
    }

    [Fact]
    public void ReapplyAndSerializationKeepAttached()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        street = With(street, Pocket().Create(street, Side.Right, 200, 50));
        var two = StreetTemplates.Reapply(street, SampleTemplates.TwoLane());
        Assert.Contains(two.Elements, e => e.Attach == AttachKind.Pocket && e.Id == "R3");

        var again = StreetSerializer.Deserialize(StreetSerializer.Serialize(two));
        var pocket = again.Elements.Single(e => e.IsAttached);
        Assert.Equal((AttachKind.Pocket, NeighborMode.FillGreen), (pocket.Attach!.Value, pocket.Neighbors));
        Assert.Null(again.Elements.First().Attach);
    }

    [Fact]
    public void BikeBufferTowardsSidewalkAndTooCloseWarning()
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var cs = CrossSection.Build(street, 200);
        var bike = cs.Right.Single(s => s.Type == ElementType.Bike);
        Assert.Equal(-GapFill.BikeBuffer / 2, bike.Attr.CenterShift); // тротуар снаружи — осевая к проезжей части
        Assert.Empty(cs.Warnings);

        // Ось велодорожки подвинули к проезжей части: отступ 0,3 м.
        var moved = street with { Elements = street.Elements.Select(e => e.Type == ElementType.Bike ? e with { Profile = OffsetProfile.Constant(0.3 + 1.25) } : e).ToList() };
        Assert.Contains(CrossSection.Build(moved, 200).Warnings, w => w.Contains("Велодорожка") && w.Contains("0.75"));
    }
}
