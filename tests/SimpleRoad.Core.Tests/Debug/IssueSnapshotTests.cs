using SimpleRoad.Core.Debug;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Tests.Generation;
using Xunit;

namespace SimpleRoad.Core.Tests.Debug;

/// <summary>Маркеры проблем на слое проверок: «!» — предупреждение, «i» — обрыв.</summary>
public class IssueSnapshotTests
{
    [Fact]
    public void Markers()
    {
        var axis = JunctionSnapshotTests.Line(0, 0, 200, 0);
        var g = RoadGenerator.Generate(axis, IssueTests.GapStreet());
        var scene = new SvgScene("Маркеры: «i» — обрыв велодорожки (50 и 150 м), «!» — велодорожка ближе 0,75 м к проезжей части");
        foreach (var c in g.Curves)
        {
            RoadSnapshotTests.AddCurve(scene, c);
        }

        foreach (var c in IssueMarkers.Draw(g.Warnings, axis))
        {
            RoadSnapshotTests.AddCurve(scene, c);
        }

        Snapshot.Match("issue_markers", scene.ToSvg(pixelsPerMeter: 4, marginPx: 40));
    }
}
