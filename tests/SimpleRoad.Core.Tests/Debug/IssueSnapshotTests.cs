using SimpleRoad.Core.Debug;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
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

    [Fact]
    public void BuildFailures()
    {
        // Испорченная геометрия: слева кромка тротуара с 100 м на 1 см ближе, справа нет бортового камня 80…120 м;
        // ось на кривой R 300 при минимуме МУРЗ 310 м.
        var arc = new ArcSeg(new Vec2(60, 180), 300, -System.Math.PI / 2, System.Math.PI / 6);
        var axis = new Path2(new Segment[] { new LineSeg(new Vec2(0, -120), new Vec2(60, -120)), arc, new LineSeg(arc.End, arc.End + (arc.EndTangent * 30)) });
        var template = MainTemplatesSnapshotTests.Load("murz");
        var street = StreetTemplates.NewStreet("s", "", template);
        var g = RoadGenerator.Generate(axis, street);
        var straight = JunctionSnapshotTests.Line(0, 0, 200, 0);
        var (cs, curves) = BuildChecksTests.Default();
        curves = BuildChecksTests.Replace(curves, 13.25, (0, 100, 13.25), (100, 200, 13.24));
        curves = BuildChecksTests.Replace(curves, -7, (0, 80, -7), (120, 200, -7));
        var issues = BuildChecks.Widths(straight, cs, curves);

        var scene = new SvgScene("Сбои построения: «!» — тротуар 2,99 вместо 3 м, нет бортового камня 80…120 м; ниже — ось R 300 при минимуме 310 (МУРЗ)");
        foreach (var c in curves.Concat(IssueMarkers.Draw(issues, straight)))
        {
            RoadSnapshotTests.AddCurve(scene, c);
        }

        foreach (var c in g.Curves.Concat(IssueMarkers.Draw(g.Warnings, axis)))
        {
            RoadSnapshotTests.AddCurve(scene, c);
        }

        Snapshot.Match("build_checks", scene.ToSvg(pixelsPerMeter: 4, marginPx: 40));
    }
}
