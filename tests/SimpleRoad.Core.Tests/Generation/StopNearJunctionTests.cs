using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>
/// Остановка у перекрёстка (пользователь, 2026-12-08): изгиб обхода не строится, если до зоны узла остаётся прямой
/// участок короче изгиба, — тротуар и велодорожка идут сдвинутыми до узла, радиусы угла смыкаются с ними.
/// </summary>
public class StopNearJunctionTests
{
    private static (System.Collections.Generic.Dictionary<string, JunctionRoad> Roads, Junction Junction) Cross(double click)
    {
        var roads = JunctionSnapshotTests.Roads(
            ("a", JunctionSnapshotTests.Line(-100, 0, 200, 0), StreetSnapshotTests.DefaultTemplate()),
            ("b", JunctionSnapshotTests.Line(0, -90, 0, 90), StreetSnapshotTests.DefaultTemplate()));
        var a = roads["a"];
        var edge = StreetTemplates.EdgeOf(a.Street.Template, Side.Right);
        roads["a"] = a with { Street = ElementEdits.Add(a.Axis, a.Street, StopTests.Stop(), new Vec2(click, -edge - 1)).Street };
        return (roads, new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12));
    }

    /// <summary>Зоны узла записаны в улицу, как это делает перестроение.</summary>
    private static System.Collections.Generic.Dictionary<string, JunctionRoad> Zoned(System.Collections.Generic.Dictionary<string, JunctionRoad> roads, Junction junction)
    {
        var g = JunctionGenerator.Generate(junction, roads);
        return roads.ToDictionary(p => p.Key, p => p.Value with { Street = p.Value.Street with { JunctionZones = JunctionZone.Of(p.Key, p.Value.Axis.Length, new[] { g }) } });
    }

    [Fact]
    public void BendIsDroppedNearJunction()
    {
        var (roads, junction) = Cross(40);
        var zoned = Zoned(roads, junction);
        var zone = Assert.Single(zoned["a"].Street.JunctionZones);
        Assert.Equal(100.0, zone.At, 6);
        Assert.True(zone.From < 100 && zone.To > 100);

        // Без зон — изгиб перед остановкой, у узла тротуар на месте; с зонами — сдвинут от узла до остановки.
        var plain = Attached.Displacement(roads["a"].Street, Side.Right, 300);
        var near = Attached.Displacement(zoned["a"].Street, Side.Right, 300);
        Assert.Equal(0.0, plain.At(zone.To + 0.5), 6);
        Assert.True(near.At(zone.To + 0.5) > 1);
        Assert.Equal(near.At(150), near.At(zone.To + 0.5), 6);

        // За узлом (другая ветвь) и после остановки — как было.
        Assert.Equal(0.0, near.At(zone.From - 0.5), 6);
        Assert.Equal(plain.At(250), near.At(250), 6);

        Snapshot.Match("stop_near_junction", JunctionSnapshotTests.Render(
            "Остановка у перекрёстка: обход без изгиба до узла, углы R 12 смыкаются со сдвинутым тротуаром", zoned, junction));
    }

    [Fact]
    public void FarStopKeepsItsBend()
    {
        var (roads, junction) = Cross(110);
        var zoned = Zoned(roads, junction);
        Assert.Equal(
            Attached.Displacement(roads["a"].Street, Side.Right, 300).Points,
            Attached.Displacement(zoned["a"].Street, Side.Right, 300).Points);
    }

    [Fact]
    public void ZonesAreStoredWithTheStreet()
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate()) with
        {
            JunctionZones = new[] { new JunctionZone(80, 100, 120.5) },
        };
        var back = StreetSerializer.Deserialize(StreetSerializer.Serialize(street));
        Assert.True(JunctionZone.Same(street.JunctionZones, back.JunctionZones));
        Assert.Empty(StreetSerializer.Deserialize(StreetSerializer.Serialize(street with { JunctionZones = new JunctionZone[0] })).JunctionZones);
    }
}
