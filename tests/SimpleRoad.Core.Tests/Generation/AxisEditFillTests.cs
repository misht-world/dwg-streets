using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>
/// Правка оси тротуара на чертеже (замечания из AutoCAD): точка на прямой, излом. Улица по умолчанию: проезжая часть
/// ±7, газон до ±7,75, велодорожка до ±10,25, тротуар до ±13,25 (ось тротуара ±11,75).
/// </summary>
public class AxisEditFillTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    private static double Sum(IEnumerable<Fill> fills, ElementType type) => fills.Where(f => f.Type == type).Sum(f => f.Area);

    private static (Street Street, StreetElement Sidewalk) Default()
    {
        var street = StreetTemplates.NewStreet("s", "s", StreetSnapshotTests.DefaultTemplate());
        return (street, street.Elements.Single(e => e.Side == Side.Left && e.Type == ElementType.Sidewalk));
    }

    /// <summary>Ломаная через точки (по порядку).</summary>
    internal static Path2 Polyline(params Vec2[] points) =>
        new(points.Zip(points.Skip(1), (a, b) => (Segment)new LineSeg(a, b)).ToList());

    internal static Street Edited(Path2 main, Street street, string id, Path2 drawn)
    {
        var warnings = new List<string>();
        var edited = ElementAxes.ApplyEdits(main, street, new Dictionary<string, Path2> { [id] = drawn }, warnings);
        Assert.Empty(warnings);
        return edited;
    }

    [Fact]
    public void KinkedSidewalkKeepsItsFillAndTheLawnWedgeIsClosed()
    {
        // Точка посередине оси тротуара отодвинута на 1,5 м: клин газона 200 × 1,5 / 2 = 150 м², тротуар тот же.
        var (street, sidewalk) = Default();
        var edited = Edited(Straight, street, sidewalk.Id, Polyline(new Vec2(0, 11.75), new Vec2(90, 13.25), new Vec2(200, 11.75)));
        var (fills, _, warnings) = FillSnapshotTests.Build(new Dictionary<string, JunctionRoad> { ["s"] = new(Straight, edited) }, null);
        Assert.Empty(warnings);
        Near.Equal(1200, Sum(fills, ElementType.Sidewalk), 0.2);
        Near.Equal(300 + 150, Sum(fills, ElementType.Green), 0.2);
        Near.Equal(1000, Sum(fills, ElementType.Bike), 1e-6);
        Near.Equal(2800, Sum(fills, ElementType.Carriageway), 1e-6);
    }

    [Fact]
    public void SteepKinkKeepsTheWidthAcrossTheSidewalk()
    {
        // Уступ 8,66 м на 15 м (30°): ширина поперёк тротуара на наклоне — 3 м, а не 3·cos 30° = 2,6.
        var (street, sidewalk) = Default();
        var edited = Edited(Straight, street, sidewalk.Id, Polyline(new Vec2(0, 11.75), new Vec2(80, 11.75), new Vec2(95, 11.75 + 8.66), new Vec2(200, 11.75 + 8.66)));
        var edges = RoadGenerator.Generate(Straight, edited).Curves
            .Where(c => c.Layer == OutputLayer.Sidewalk && c.Role == RoadGenerator.Roles.Edge && c.Path.Start.Y > 0)
            .Select(c => c.Path.Segments.OfType<LineSeg>().Single(s => Math.Abs(s.Direction.Y) > 0.3))
            .ToList();
        Assert.Equal(2, edges.Count);
        var n = edges[0].Direction.PerpLeft;
        Near.Equal(3, Math.Abs((edges[1].Start - edges[0].Start).Dot(n)), 1e-3);
    }

    [Fact]
    public void PointOnStraightKeepsProfileAndDrawnAxis()
    {
        // Точка на прямой (начать излом с этого места): профиль прежний, ось на чертеже совпадает с осью по профилю.
        var (street, sidewalk) = Default();
        var drawn = Polyline(new Vec2(0, 11.75), new Vec2(60, 11.75), new Vec2(200, 11.75));
        var edited = Edited(Straight, street, sidewalk.Id, drawn);
        Assert.Same(sidewalk.Profile, edited.Elements.Single(e => e.Id == sidewalk.Id).Profile);
        var built = ElementAxes.Build(Straight, edited, sidewalk)!;
        Assert.True(ElementAxes.Matches(drawn, built));

        // Сдвиг на 5 см и обратное направление — уже другая ось.
        Assert.False(ElementAxes.Matches(Polyline(new Vec2(0, 11.75), new Vec2(60, 11.8), new Vec2(200, 11.75)), built));
        Assert.False(ElementAxes.Matches(Polyline(new Vec2(200, 11.75), new Vec2(0, 11.75)), built));
    }

    [Fact]
    public void InnerCornerOfKinkedMainAxisHasNoLoop()
    {
        // Основная ось с изломом 90° влево; ось тротуара отодвинута посередине и кончается в углу: по профилю —
        // те же точки, без петли за углом.
        var main = new PiPolyline(new[] { new Vec2(0, 0), new Vec2(180, 0), new Vec2(180, 120) }, new double[] { 0, 0, 0 }).ToPath();
        var (street, sidewalk) = Default();
        var drawn = Polyline(new Vec2(0, 11.75), new Vec2(90, 13.25), new Vec2(168.25, 11.75), new Vec2(168.25, 120));
        var edited = Edited(main, street, sidewalk.Id, drawn);
        var rebuilt = ElementAxes.Build(main, edited, edited.Elements.Single(e => e.Id == sidewalk.Id))!;
        Assert.Equal(3, rebuilt.Segments.Count);
        Assert.True(ElementAxes.Matches(drawn, rebuilt));
    }

    [Fact]
    public void Snapshot_SidewalkKinks()
    {
        var (street, sidewalk) = Default();
        var edited = Edited(Straight, street, sidewalk.Id, Polyline(new Vec2(0, 11.75), new Vec2(50, 13.25), new Vec2(100, 11.75), new Vec2(140, 11.75), new Vec2(155, 11.75 + 8.66), new Vec2(200, 11.75 + 8.66)));
        Snapshot.Match("fills_sidewalk_kinks", FillSnapshotTests.Render(
            "Ось тротуара слева правлена: точка в 50 м отодвинута на 1,5 м (клин газона от велодорожки), уступ 30° с 140 м — ширина 3 м поперёк",
            new Dictionary<string, JunctionRoad> { ["s"] = new(Straight, edited) },
            null));
    }
}
