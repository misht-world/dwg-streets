using SimpleRoad.Core.Debug;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Tests.Generation;
using Xunit;

namespace SimpleRoad.Core.Tests.Debug;

/// <summary>Каталог стрелок манёвров: все сочетания в полосах 2,75 м и стрелка велодорожки в половину.</summary>
public class LaneArrowSnapshotTests
{
    [Fact]
    public void Shapes()
    {
        var style = MarkingStyle.Default;
        var scene = new SvgScene($"Стрелки манёвров: длина {style.ArrowLength.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',')} м, полосы 2,75 м; справа — велодорожка (в половину)");
        var lane = new SvgStyle("#999999", 1);
        var x = 0.0;
        foreach (var kinds in LaneArrowsTests.Sets)
        {
            scene.AddLine(new Vec2(x - 1.375, -1), new Vec2(x - 1.375, 6), lane);
            scene.AddLine(new Vec2(x + 1.375, -1), new Vec2(x + 1.375, 6), lane);
            foreach (var c in LaneArrows.Shape(kinds, new Vec2(x, 0), new Vec2(0, 1), style))
            {
                RoadSnapshotTests.AddCurve(scene, c);
            }

            x += 2.75;
        }

        foreach (var c in LaneArrows.Shape(Maneuver.Straight, new Vec2(x + 1, 0), new Vec2(0, 1), style, style.BikeArrowScale))
        {
            RoadSnapshotTests.AddCurve(scene, c);
        }

        Snapshot.Match("lane_arrow_shapes", scene.ToSvg(pixelsPerMeter: 30, marginPx: 30));
    }
}
