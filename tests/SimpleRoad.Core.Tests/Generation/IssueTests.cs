using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Debug;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>Проблемы с местом и маркеры на слое проверок (этап 6а).</summary>
public class IssueTests
{
    private static readonly Path2 Straight = JunctionSnapshotTests.Line(0, 0, 200, 0);

    /// <summary>Слева велодорожка только на 50…150 м, справа велодорожка прижата к проезжей части с 90 м.</summary>
    internal static Street GapStreet()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        street = ElementAxes.WithProfile(street, "L1", new OffsetProfile(new[] { new ProfilePoint(50, 4.25), new ProfilePoint(150, 4.25) }, false, false));
        return ElementAxes.WithProfile(street, "R1", new OffsetProfile(new[] { new ProfilePoint(0, 4.25), new ProfilePoint(90, 4.25), new ProfilePoint(110, 1.25), new ProfilePoint(200, 1.25) }, true, true));
    }

    [Fact]
    public void PlaceOnAxisFollowsTheAxisAndOffset()
    {
        var bend = FillSnapshotTests.Bend(60, 90);
        Near.Equal(new Vec2(30, 5), Issue.OnAxis("x", 30, 5).Place(bend)!.Value, 1e-9);
        Near.Equal(new Vec2(30, -5), Issue.OnAxis("x", 30, -5).Place(bend)!.Value, 1e-9);

        // На дуге R 60 (центр 60; 60) смещение 5 влево — к центру: радиус 55.
        var mid = 60 + (60 * System.Math.PI / 4);
        Near.Equal(55, Issue.OnAxis("x", mid, 5).Place(bend)!.Value.DistanceTo(new Vec2(60, 60)), 1e-9);
        Assert.Equal(new Vec2(1, 2), Issue.Near("x", new Vec2(1, 2)).Place(null));
        Assert.Null(((Issue)"x").Place(bend));
    }

    [Fact]
    public void BreaksAndBikeWarningKnowTheirPlace()
    {
        var g = RoadGenerator.Generate(Straight, GapStreet());
        var breaks = g.Warnings.Where(w => w.Level == IssueLevel.Info).ToList();
        Assert.Equal(new[] { 48.0, 152.0 }, breaks.Select(b => b.S!.Value).OrderBy(x => x));
        Assert.All(breaks, b => Assert.True(b.Place(Straight)!.Value.Y > 7, b.Message));

        var bike = Assert.Single(g.Warnings, w => w.Contains("ближе"));
        Assert.Equal(IssueLevel.Warning, bike.Level);
        var at = bike.Place(Straight)!.Value;
        Assert.InRange(at.X, 85, 115);
        Assert.True(at.Y < -7, $"{at}");
    }

    [Fact]
    public void TemplateSidewalksAndStopPlatformsAreNotBreaks()
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        street = AttachedTests.With(street, PlatformTests.Platform().Create(street, Side.Left, 200, 110));
        Assert.DoesNotContain(RoadGenerator.Generate(Straight, street).Warnings, w => w.Level == IssueLevel.Info);
    }

    [Fact]
    public void DrivewayRadiusWarningSitsAtItsCorner()
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var driveway = DrivewayTests.Driveway();
        street = AttachedTests.With(street, driveway.CreateCross(street, Side.Left, 60, 15));
        var e = street.Elements.Last();
        street = street with { Elements = street.Elements.Select(x => x.Id == e.Id ? x with { Cross = x.Cross! with { Radius = 300 } } : x).ToArray() };
        // По одному на каждый угол въезда — у бортового камня, рядом с въездом.
        var ws = RoadGenerator.Generate(Straight, street).Warnings.Where(x => x.Contains("не вписывается")).ToList();
        Assert.Equal(2, ws.Count);
        Assert.All(ws, w =>
        {
            var at = w.Place(Straight)!.Value;
            Near.Equal(7, at.Y, 1e-6);
            Assert.InRange(at.X, 40, 80);
        });
    }

    [Fact]
    public void MarkersOnTheCheckLayerOnePerPlace()
    {
        var issues = new List<Issue>
        {
            Issue.OnAxis("обрыв", 50, 10, IssueLevel.Info),
            Issue.OnAxis("предупреждение рядом", 50.5, 10),
            Issue.OnAxis("другое место", 120, -10),
            "без места",
        };
        var markers = IssueMarkers.Draw(issues, Straight);
        Assert.All(markers, m => Assert.Equal(OutputLayer.Check, m.Layer));
        Assert.Equal(2, markers.Count(m => m.Path.Segments[0] is ArcSeg));

        // Без места — у точки узла, если она дана.
        Assert.Equal(3, IssueMarkers.Draw(new Issue[] { "узел" }, null, new Vec2(5, 5)).Count);
        Assert.Empty(IssueMarkers.Draw(new Issue[] { "узел" }, null));
    }

    [Theory]
    [InlineData("Элемент e1 за пределами основной оси — не построен.", true)]
    [InlineData("Узел, угол 90°: слишком острый, сопряжение не построено.", true)]
    [InlineData("Узел: ось дороги 2 не проходит через точку узла, дорога пропущена.", true)]
    [InlineData("Радиус 300 не вписывается — без закругления.", false)]
    public void FailureIsWhatWasNotBuilt(string message, bool failure)
    {
        Assert.Equal(failure, ((Issue)message).IsFailure);
        Assert.False(Issue.OnAxis(message, 0, 0, IssueLevel.Info).IsFailure);
    }

    [Fact]
    public void ChecksOffSkipsTemplateChecks()
    {
        var axis = FillSnapshotTests.Bend(300, 30);
        var street = StreetTemplates.NewStreet("s", "", MainTemplatesSnapshotTests.Load("murz"));
        Assert.Contains(RoadGenerator.Generate(axis, street).Warnings, w => w.Contains("Радиус оси"));
        Assert.DoesNotContain(RoadGenerator.Generate(axis, street, checks: false).Warnings, w => w.Contains("Радиус оси"));
    }
}
