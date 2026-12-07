using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>Остановка: карман и площадка на его стоянке одной плиткой — связанная пара.</summary>
public class StopTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    internal static ElementTemplate Stop()
    {
        var errors = new List<string>();
        var all = ElementTemplate.Load(errors, Path.Combine(Snapshot.RepoRoot(), "data", "elements"));
        Assert.Empty(errors);
        return all.Single(t => t.Kind == AttachKind.Stop);
    }

    private static (Street Street, StreetElement Pocket, StreetElement Platform) Placed()
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        var (result, pocket) = ElementEdits.Add(Straight, street, Stop(), new Vec2(60, -edge - 1));
        return (result, pocket, result.Elements.Single(e => e.HostId == pocket.Id));
    }

    [Fact]
    public void TemplateRefersToPocketAndPlatform()
    {
        var t = Stop();
        Assert.Equal(("bus_stop", "Остановка"), (t.Id, t.Name));
        Assert.Equal((AttachKind.Pocket, AttachKind.Platform), (t.Pocket!.Kind, t.Platform!.Kind));

        var errors = new List<string>();
        var dir = Path.Combine(Path.GetTempPath(), "simpleroad-stop-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "stop.json"), "{\"id\":\"s\",\"kind\":\"Stop\",\"pocket\":\"nope\",\"platform\":\"nope\"}");
            Assert.Empty(ElementTemplate.Load(errors, dir));
            Assert.Single(errors);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void OneClickPlacesPocketAndPlatformOnItsStop()
    {
        var (street, pocket, platform) = Placed();
        Assert.Equal(AttachKind.Pocket, pocket.Attach);
        Assert.Equal((AttachKind.Platform, Side.Right), (platform.Attach!.Value, platform.Side));

        // Заезд 20 м от щелчка, стоянка 20 м — площадка на ней.
        Assert.Equal((80.0, 100.0), (platform.Profile.Points[0].S, platform.Profile.Points[1].S));
        Near.Equal(4, platform.Profile.Points.Max(p => p.Offset));
        Assert.Empty(CrossSection.Build(street, 200).Warnings);
    }

    [Fact]
    public void PlatformFollowsThePocketAxisAndKeepsItsWidth()
    {
        var (street, pocket, platform) = Placed();
        street = ElementEdits.SetWidth(street, platform.Id, 3);

        // Ось кармана сдвинули на 15 м по улице — площадка за ним.
        var moved = street with
        {
            Elements = street.Elements.Select(e => e.Id == pocket.Id
                ? e with { Profile = new OffsetProfile(e.Profile.Points.Select(p => p with { S = p.S + 15 }), false, false) }
                : e).ToList(),
        };
        var drawn = ElementAxes.BuildAll(Straight, moved).Where(kv => kv.Key == pocket.Id).ToDictionary(kv => kv.Key, kv => kv.Value);
        var warnings = new List<string>();
        var again = ElementAxes.ApplyEdits(Straight, street, drawn, warnings);
        Assert.Empty(warnings);
        var follow = again.Elements.Single(e => e.Id == platform.Id);
        Near.Equal(95, follow.Profile.Points[0].S, 1e-6);
        Near.Equal(115, follow.Profile.Points[1].S, 1e-6);
        Near.Equal(3, follow.Profile.Points.Max(p => p.Offset));
    }

    [Fact]
    public void ErasingThePocketErasesThePlatformButNotTheOtherWay()
    {
        var (street, pocket, platform) = Placed();
        Assert.DoesNotContain(ElementAxes.Without(street, new[] { pocket.Id }).Elements, e => e.Id == platform.Id || e.Id == pocket.Id);
        Assert.Contains(ElementAxes.Without(street, new[] { platform.Id }).Elements, e => e.Id == pocket.Id);
    }

    [Fact]
    public void LinkSurvivesSerialization()
    {
        var (street, pocket, platform) = Placed();
        var again = StreetSerializer.Deserialize(StreetSerializer.Serialize(street));
        Assert.Equal(pocket.Id, again.Elements.Single(e => e.Id == platform.Id).HostId);
        Assert.Null(again.Elements.Single(e => e.Id == pocket.Id).HostId);
    }
}
