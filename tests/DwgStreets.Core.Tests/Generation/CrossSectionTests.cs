using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Model;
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
    public void OutermostCarriagewayIsItsLanes()
    {
        var cs = CrossSection.Build(new Road("r", "", SampleTemplates.FourLane()), 100);
        var lanes = cs.OutermostCarriagewayAt(Side.Right, 50);
        Assert.Equal(2, lanes.Count);
        Assert.All(lanes, l => Assert.Equal(ElementType.Carriageway, l.Type));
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
}
