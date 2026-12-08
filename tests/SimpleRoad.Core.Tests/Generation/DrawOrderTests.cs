using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>Порядок вывода линий и категории элементов ленты.</summary>
public class DrawOrderTests
{
    [Fact]
    public void CurbIsDrawnOverCoincidentLawnLine()
    {
        // Газон между кромкой и велодорожкой почти нулевой: зелёная линия совпадает с кромкой и не должна её закрыть.
        var path = new Path2(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(10, 0)) });
        var curves = new[]
        {
            new OutputCurve(path, OutputLayer.Carriageway, "edge"),
            new OutputCurve(path, OutputLayer.Green, "edge"),
            new OutputCurve(path, OutputLayer.Check, "marker"),
            new OutputCurve(path, OutputLayer.Bike, "edge"),
            new OutputCurve(path, OutputLayer.Green, "second"),
        };
        var order = OutputLayers.InDrawOrder(curves).ToList();
        Assert.Equal(new[] { OutputLayer.Green, OutputLayer.Green, OutputLayer.Bike, OutputLayer.Carriageway, OutputLayer.Check }, order.Select(c => c.Layer));
        Assert.Equal("edge", order[0].Role); // внутри слоя — исходный порядок
    }

    [Fact]
    public void EveryKindHasCategory()
    {
        Assert.Equal(ElementCategory.Lanes, ElementCategories.Of(AttachKind.ExtraLane));
        Assert.Equal(ElementCategory.Lanes, ElementCategories.Of(AttachKind.SideRoad));
        Assert.Equal(ElementCategory.Lanes, ElementCategories.Of(AttachKind.Pocket));
        Assert.Equal(ElementCategory.Stops, ElementCategories.Of(AttachKind.Stop));
        Assert.Equal(ElementCategory.Stops, ElementCategories.Of(AttachKind.Platform));
        Assert.Equal(ElementCategory.Stops, ElementCategories.Of(AttachKind.TramPlatform));
        Assert.Equal(ElementCategory.Crossings, ElementCategories.Of(AttachKind.CrossSidewalk));
        Assert.Equal(ElementCategory.Crossings, ElementCategories.Of(AttachKind.BikeCrossing));
        Assert.Equal(ElementCategory.Arrows, ElementCategories.Of(AttachKind.Arrows));
        Assert.Equal(ElementCategory.Driveways, ElementCategories.Of(AttachKind.Driveway));
        Assert.Equal(new[] { "Полосы", "Остановки", "Переходы", "Стрелки", "Въезд" }, ElementCategories.Order.Select(ElementCategories.Title));
    }
}
