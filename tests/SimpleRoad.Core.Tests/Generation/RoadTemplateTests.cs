using System.Linq;
using SimpleRoad.Core.Model;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

public class RoadTemplateTests
{
    [Fact]
    public void WidthsAndSymmetry()
    {
        var t = SampleTemplates.FourLane();
        Near.Equal(7, t.Left[1].TotalWidth);
        Near.Equal(17.5, t.WidthOf(Side.Left));
        Near.Equal(17.5, t.WidthOf(Side.Right));
        Near.Equal(35, t.TotalWidth);
        Assert.Same(t.Left, t.On(Side.Right));
        Assert.Empty(t.Validate());
    }

    [Fact]
    public void AsymmetricUsesRightSide()
    {
        var t = SampleTemplates.Asymmetric();
        Near.Equal(18, t.WidthOf(Side.Left));
        Near.Equal(11.5, t.WidthOf(Side.Right));
        Assert.Empty(t.Validate());
    }

    [Fact]
    public void ValidationFindsErrors()
    {
        var t = new RoadTemplate("", "bad", new[]
        {
            TemplateElement.Carriageway(),
            TemplateElement.Of(ElementType.Green, 0),
            new TemplateElement(ElementType.TramBed, 6, trackSpacing: 7),
        });
        var errors = t.Validate();
        Assert.Contains(errors, e => e.Contains("id"));
        Assert.Contains(errors, e => e.Contains("нет полос"));
        Assert.Contains(errors, e => e.Contains("Green") && e.Contains("ширина"));
        Assert.Contains(errors, e => e.Contains("междупутье"));
    }

    [Fact]
    public void DeepComparison()
    {
        Assert.True(SampleTemplates.FourLane().SameAs(SampleTemplates.FourLane()));
        var changed = SampleTemplates.FourLane() with { Left = SampleTemplates.FourLane().Left.Take(2).ToArray() };
        Assert.False(changed.SameAs(SampleTemplates.FourLane()));
    }
}
