using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

public class CrossSectionTests
{
    private static double TotalWidth(CrossSection cs, Side side, double d) => cs.On(side).Sum(s => s.Width.At(d));

    /// <summary>Типы слотов стороны, присутствующих на <paramref name="d"/>, от оси наружу.</summary>
    private static ElementType[] Present(CrossSection cs, Side side, double d) =>
        cs.On(side).Where(s => s.Width.At(d) > Tolerance.Eps).Select(s => s.Type).ToArray();

    private static Street WithElement(Street street, string id, System.Func<StreetElement, StreetElement> change) =>
        street with { Elements = street.Elements.Select(e => e.Id == id ? change(e) : e).ToList() };

    [Fact]
    public void TemplateGivesCoreElementsAndGreen()
    {
        var street = StreetTemplates.NewStreet("r", "", SampleTemplates.FourLane());
        Assert.Equal(new[] { "L1", "L2", "R1", "R2" }, street.Elements.Select(e => e.Id));
        Near.Equal(4.25, street.Elements[0].Profile.Points[0].Offset); // ось велодорожки: газон 3 + половина 2,5
        Near.Equal(7, street.Elements[1].Profile.Points[0].Offset);

        var cs = CrossSection.Build(street, 200);
        Assert.Empty(cs.Warnings);
        Assert.Equal(
            new[] { ElementType.Median, ElementType.Carriageway, ElementType.Carriageway, ElementType.Green, ElementType.Bike, ElementType.Sidewalk },
            Present(cs, Side.Left, 100));
        Near.Equal(17.5, TotalWidth(cs, Side.Left, 100));
        Near.Equal(-17.5, cs.Right.Last(s => s.Width.At(10) > 0).OuterOffset.At(10));
    }

    [Fact]
    public void MovedSidewalkLeavesGreenBehind()
    {
        // Тротуар слева отходит на 2 м: отгон 40…60, дальше параллельно.
        var street = WithElement(StreetTemplates.NewStreet("r", "", SampleTemplates.FourLane()), "L2", e => e with
        {
            Profile = new OffsetProfile(new[] { new ProfilePoint(0, 7), new ProfilePoint(40, 7), new ProfilePoint(60, 9), new ProfilePoint(200, 9) }, true, true),
        });
        var cs = CrossSection.Build(street, 200);
        Assert.Empty(cs.Warnings);
        Assert.Equal(new[] { ElementType.Median, ElementType.Carriageway, ElementType.Carriageway, ElementType.Green, ElementType.Bike, ElementType.Sidewalk }, Present(cs, Side.Left, 20));
        Assert.Equal(new[] { ElementType.Median, ElementType.Carriageway, ElementType.Carriageway, ElementType.Green, ElementType.Bike, ElementType.Green, ElementType.Sidewalk }, Present(cs, Side.Left, 100));
        var sidewalk = cs.Left.Single(s => s.Type == ElementType.Sidewalk);
        Near.Equal(9 + 9 - 1.5, sidewalk.InnerOffset.At(100));
        var green = cs.Left.Where(s => s.Type == ElementType.Green).Single(s => s.Width.At(100) > 0 && s.InnerOffset.At(100) > 14);
        Near.Equal(2, green.Width.At(100));
        Near.Equal(0, green.Width.At(30));
    }

    [Fact]
    public void GapBelowThresholdIsNotFilled()
    {
        var street = WithElement(StreetTemplates.NewStreet("r", "", SampleTemplates.FourLane()), "L2", e => e with { Profile = OffsetProfile.Constant(7.05) });
        var cs = CrossSection.Build(street, 100);
        Assert.Equal(new[] { ElementType.Median, ElementType.Carriageway, ElementType.Carriageway, ElementType.Green, ElementType.Bike, ElementType.Sidewalk }, Present(cs, Side.Left, 50));
        Assert.Empty(cs.Warnings);
    }

    [Fact]
    public void OverlapIsReported()
    {
        var street = WithElement(StreetTemplates.NewStreet("r", "", SampleTemplates.FourLane()), "L2", e => e with { Profile = OffsetProfile.Constant(5) });
        var cs = CrossSection.Build(street, 100);
        Assert.Contains(cs.Warnings, w => w.Contains("L2") && w.Contains("заходит"));
    }

    [Fact]
    public void LaneCountChangeKeepsOffsetsFromEdge()
    {
        var street = StreetTemplates.NewStreet("r", "", SampleTemplates.TwoLane());
        var wider = street with
        {
            Template = street.Template with
            {
                Left = new[] { TemplateElement.Carriageway(new Lane(3.5), new Lane(3.5)) }.Concat(street.Template.Left.Skip(1)).ToList(),
            },
        };
        var a = CrossSection.Build(street, 100).Left.Single(s => s.Type == ElementType.Sidewalk);
        var b = CrossSection.Build(wider, 100).Left.Single(s => s.Type == ElementType.Sidewalk);
        Near.Equal(3.5 + 2, a.InnerOffset.At(50));
        Near.Equal(7 + 2, b.InnerOffset.At(50));
    }

    [Fact]
    public void ShortElementLetsGreenReachTheNextOne()
    {
        // Велодорожка только на 30…70: вне её газон от проезжей части до тротуара.
        var street = WithElement(StreetTemplates.NewStreet("r", "", SampleTemplates.FourLane()), "L1", e => e with
        {
            Profile = new OffsetProfile(new[] { new ProfilePoint(30, 4.25), new ProfilePoint(70, 4.25) }, false, false),
        });
        var cs = CrossSection.Build(street, 100);
        Assert.Equal(new[] { ElementType.Median, ElementType.Carriageway, ElementType.Carriageway, ElementType.Green, ElementType.Sidewalk }, Present(cs, Side.Left, 10));
        Assert.Equal(new[] { ElementType.Median, ElementType.Carriageway, ElementType.Carriageway, ElementType.Green, ElementType.Bike, ElementType.Sidewalk }, Present(cs, Side.Left, 50));
        var green = cs.Left.Single(s => s.Type == ElementType.Green && s.Width.At(10) > 0);
        Near.Equal(5.5, green.Width.At(10));
    }

    [Fact]
    public void JustificationKeepsElementOnItsAxisEdge()
    {
        var e = new StreetElement("R1", Side.Right, TemplateElement.Of(ElementType.Sidewalk, 3), OffsetProfile.Constant(5)) { Justification = Justification.Left };
        Assert.Equal((5.0, 8.0), e.Extent(5));
        Assert.Equal((2.0, 5.0), (e with { Side = Side.Left }).Extent(5));
        Assert.Equal((3.5, 6.5), (e with { Justification = Justification.Center }).Extent(5));
    }

    [Theory]
    [InlineData(ElementType.Carriageway, ElementType.Bike, 0.05, null)]
    [InlineData(ElementType.Carriageway, ElementType.Bike, 0.75, ElementType.Green)]
    [InlineData(ElementType.Bike, ElementType.Sidewalk, 0.2, ElementType.Green)]
    [InlineData(ElementType.Carriageway, ElementType.Carriageway, 0.5, null)]
    [InlineData(ElementType.Carriageway, ElementType.Carriageway, 1.0, ElementType.Median)]
    public void GapFillByNeighbours(ElementType inner, ElementType outer, double width, ElementType? expected)
    {
        Assert.Equal(expected, GapFill.Fill(inner, outer, width));
        Assert.Equal(width >= GapFill.MinGap && inner == ElementType.Carriageway && outer == ElementType.Carriageway && width < GapFill.MinIsland, GapFill.IsNarrowIsland(inner, outer, width));
    }

    [Fact]
    public void OutermostCarriagewayIsItsLanes()
    {
        var cs = CrossSection.Build(StreetTemplates.NewStreet("r", "", SampleTemplates.FourLane()), 100);
        var lanes = cs.OutermostCarriagewayAt(Side.Right, 50);
        Assert.Equal(2, lanes.Count);
        Assert.All(lanes, l => Assert.Equal(ElementType.Carriageway, l.Type));
    }

    [Fact]
    public void ElementAtFindsSlotAndIndex()
    {
        var cs = CrossSection.Build(StreetTemplates.NewStreet("r", "", SampleTemplates.FourLane()), 100);
        var hit = cs.ElementAt(50, -10)!.Value; // правый газон: 9 … 12
        Assert.Equal(ElementType.Green, hit.Slot.Type);
        Assert.Equal(-1, hit.Attr.ElementIndex);
        var lane = cs.ElementAt(50, 6)!.Value;
        Assert.Equal(1, lane.Attr.ElementIndex);
        Assert.Equal(LaneUsage.BusDedicated, lane.Attr.Lane!.Usage);
        Assert.Equal("R2", cs.ElementAt(50, -16)!.Value.Attr.ElementId);
        Assert.Null(cs.ElementAt(50, 30));
    }
}
