using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>Автоматические перекрёстки: пересечения осей → узлы, следование за осями, подавление удалённых.</summary>
public class AutoJunctionsTests
{
    private static Path2 Line(double x1, double y1, double x2, double y2) => JunctionSnapshotTests.Line(x1, y1, x2, y2);

    private static AutoJunctionChanges Sync(Dictionary<string, Path2> axes, IReadOnlyList<Junction>? junctions = null, IReadOnlyList<SuppressedJunction>? suppressed = null)
    {
        var n = 0;
        return AutoJunctions.Sync(axes, junctions ?? new List<Junction>(), suppressed ?? new List<SuppressedJunction>(), 12, () => "j" + (++n));
    }

    private static Dictionary<string, Path2> Cross(double x = 100) => new()
    {
        ["a"] = Line(0, 0, 200, 0),
        ["b"] = Line(x, -100, x, 100),
    };

    [Fact]
    public void CrossingAxesGetAnAutoJunction()
    {
        var j = Assert.Single(Sync(Cross()).Added);
        Assert.True(j.IsAuto);
        Near.Equal(new Vec2(100, 0), j.Point, 1e-9);
        Assert.Equal(new[] { "a", "b" }, j.RoadIds);
        Assert.Equal(12, j.CornerRadius);
    }

    [Theory]
    [InlineData(0.0, true)]
    [InlineData(0.9, true)]
    [InlineData(3.0, false)]
    public void EndOnTheOtherAxisMakesATee(double gap, bool tee)
    {
        var axes = new Dictionary<string, Path2> { ["a"] = Line(0, 0, 200, 0), ["b"] = Line(100, gap, 100, 100) };
        Assert.Equal(tee ? 1 : 0, Sync(axes).Added.Count);
    }

    [Fact]
    public void StraightContinuationIsNotAJunctionButACornerIs()
    {
        Assert.Empty(Sync(new Dictionary<string, Path2> { ["a"] = Line(0, 0, 100, 0), ["b"] = Line(100, 0, 200, 0) }).Added);
        Assert.Single(Sync(new Dictionary<string, Path2> { ["a"] = Line(0, 0, 100, 0), ["b"] = Line(100, 0, 100, 100) }).Added);
    }

    [Fact]
    public void ThreeStreetsThroughOnePointMakeOneJunction()
    {
        var axes = Cross();
        axes["c"] = Line(0, -100, 200, 100);
        var j = Assert.Single(Sync(axes).Added);
        Assert.Equal(new[] { "a", "b", "c" }, j.RoadIds.OrderBy(x => x));
    }

    [Fact]
    public void TwoCrossingsOfOnePairAreTwoJunctions()
    {
        var arc = new Path2(new Segment[] { new ArcSeg(new Vec2(100, -30), 60, 0, System.Math.PI) });
        var axes = new Dictionary<string, Path2> { ["a"] = Line(0, 0, 200, 0), ["b"] = arc };
        Assert.Equal(2, Sync(axes).Added.Count);
    }

    [Fact]
    public void AutoJunctionFollowsTheAxisAndKeepsItsRadii()
    {
        var old = new Junction("j", new Vec2(100, 0), new[] { "a", "b" }, 12) { IsAuto = true }.WithCornerRadius("0+", 20);
        var changes = Sync(Cross(130), new[] { old });
        Assert.Empty(changes.Added);
        var moved = Assert.Single(changes.Updated);
        Assert.Equal("j", moved.Id);
        Near.Equal(new Vec2(130, 0), moved.Point, 1e-9);
        Assert.Equal(20, moved.RadiusAt("0+"));
    }

    [Fact]
    public void UnchangedJunctionIsNotTouched() =>
        Assert.False(Sync(Cross(), new[] { new Junction("j", new Vec2(100, 0), new[] { "a", "b" }, 12) { IsAuto = true } }).Any);

    [Fact]
    public void AxesApartRemoveTheAutoJunctionButNotAManualOne()
    {
        var axes = new Dictionary<string, Path2> { ["a"] = Line(0, 0, 200, 0), ["b"] = Line(100, 20, 100, 100) };
        var auto = new Junction("auto", new Vec2(100, 0), new[] { "a", "b" }, 12) { IsAuto = true };
        var manual = new Junction("manual", new Vec2(100, 0), new[] { "a", "b" }, 12);
        Assert.Equal("auto", Assert.Single(Sync(axes, new[] { auto }).Removed).Id);
        Assert.False(Sync(axes, new[] { manual }).Any);
    }

    [Fact]
    public void ManualJunctionAtTheCrossingIsEnough() =>
        Assert.False(Sync(Cross(), new[] { new Junction("m", new Vec2(100, 0), new[] { "a", "b" }, 15) }).Any);

    [Fact]
    public void ThirdStreetJoinsTheAutoJunction()
    {
        var axes = Cross();
        axes["c"] = Line(100, 0, 200, 100);
        var j = new Junction("j", new Vec2(100, 0), new[] { "a", "b" }, 12) { IsAuto = true }.WithCornerRadius("1+", 20);
        var updated = Assert.Single(Sync(axes, new[] { j }).Updated);
        Assert.Equal(new[] { "a", "b", "c" }, updated.RoadIds);
        Assert.Equal(20, updated.RadiusAt("1+"));
    }

    [Fact]
    public void SuppressedCrossingStaysEmptyFollowsAndIsForgottenWhenAxesPart()
    {
        var ghost = new SuppressedJunction(new[] { "a", "b" }, new Vec2(100, 0));
        var here = Sync(Cross(), suppressed: new[] { ghost });
        Assert.Empty(here.Added);
        Assert.Single(here.Suppressed);

        var moved = Sync(Cross(140), suppressed: new[] { ghost });
        Assert.Empty(moved.Added);
        Near.Equal(new Vec2(140, 0), Assert.Single(moved.Suppressed).Point, 1e-9);

        var apart = Sync(new Dictionary<string, Path2> { ["a"] = Line(0, 0, 200, 0), ["b"] = Line(100, 20, 100, 100) }, suppressed: new[] { ghost });
        Assert.Empty(apart.Suppressed);
    }

    [Fact]
    public void AutoFlagIsSavedAndOldJunctionsAreManual()
    {
        var j = new Junction("j", new Vec2(1, 2), new[] { "a", "b" }, 12) { IsAuto = true };
        Assert.True(JunctionSerializer.Deserialize(JunctionSerializer.Serialize(j)).IsAuto);
        var old = JunctionSerializer.Serialize(j with { IsAuto = false }).Replace(",\"auto\":false", string.Empty);
        Assert.DoesNotContain("auto", old);
        Assert.False(JunctionSerializer.Deserialize(old).IsAuto);
    }

    [Fact]
    public void SettingsRoundTrip()
    {
        var settings = new AutoJunctionSettings(false, new[] { new SuppressedJunction(new[] { "a", "b" }, new Vec2(1.5, -2)) });
        var back = AutoJunctionSerializer.Deserialize(AutoJunctionSerializer.Serialize(settings));
        Assert.False(back.Enabled);
        var g = Assert.Single(back.Suppressed);
        Assert.Equal(new[] { "a", "b" }, g.RoadIds);
        Assert.Equal(new Vec2(1.5, -2), g.Point);
        Assert.True(AutoJunctionSettings.Default.Enabled);
    }
}
