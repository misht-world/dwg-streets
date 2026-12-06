using DwgStreets.Core.Geometry;
using Xunit;

namespace DwgStreets.Core.Tests.Geometry;

public class TaperInfoTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    [Fact]
    public void TaperLengthSlopeAngle()
    {
        // Доп. полоса: от (50; −9) до (80; −12.5) — отгон 30 м на 3,5 м.
        var lines = TaperInfo.Text(Straight, new Vec2(50, -9), new Vec2(80, -12.5), new Vec2(120, -12.5));
        Assert.Equal(new[] { "← отгон 30.0 м на 3.50 м · 1:8.6 · 6.7°", "→ 40.0 м, параллельно оси" }, lines);
    }

    [Fact]
    public void OnACurveLengthIsAlongTheMainAxis()
    {
        // Четверть окружности R 100: соседние вершины на смещении 10 и 12 м — длина по основной оси, не хорда.
        var main = new Path2(new Segment[] { ArcSeg.Through(new Vec2(100, 0), new Vec2(100 * System.Math.Cos(System.Math.PI / 4), 100 * System.Math.Sin(System.Math.PI / 4)), new Vec2(0, 100))! });
        var (length, rise, _) = TaperInfo.Between(main, new Vec2(90, 0), new Vec2(0, 88));
        Near.Equal(100 * System.Math.PI / 2, length, 1e-6);
        Near.Equal(2, rise, 1e-6);
    }

    [Fact]
    public void StepAndEnds()
    {
        Assert.Equal(new[] { "→ уступ 2.00 м" }, TaperInfo.Text(Straight, null, new Vec2(60, -16), new Vec2(60, -18)));
        Assert.Empty(TaperInfo.Text(Straight, null, new Vec2(60, -16), null));
    }

    [Fact]
    public void DrivewayEndShowsLengthAndAngle()
    {
        Assert.Equal("въезд 20.0 м · 90.0° к оси улицы", TaperInfo.CrossText(Straight, new Vec2(60, -7), new Vec2(60, -27)));
        Assert.Equal("въезд 14.1 м · 45.0° к оси улицы", TaperInfo.CrossText(Straight, new Vec2(60, -7), new Vec2(70, -17)));
    }
}
