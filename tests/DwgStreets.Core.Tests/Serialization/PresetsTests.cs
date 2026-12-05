using System.IO;
using DwgStreets.Core.Serialization;
using Xunit;

namespace DwgStreets.Core.Tests.Serialization;

public class PresetsTests
{
    [Fact]
    public void ShippedPresetsParse()
    {
        var file = Path.Combine(Snapshot.RepoRoot(), "data", "presets.json");
        var presets = Presets.Parse(File.ReadAllText(file));
        Assert.Equal(new BusStopPreset(2.75, 20, 20, 10, 3.5), presets.BusStop);
        Assert.Equal(new TurnLanePreset(70, 30, 12), presets.TurnLane);
        Assert.Equal(new SideRoadPreset(7, 0.75, 70, 30, 146, 12, 1), presets.SideRoad);
        Assert.Equal(new AxisPreset(40), presets.Axis);
    }

    [Fact]
    public void MissingSectionsAreNullAndWrongTypesRejected()
    {
        var presets = Presets.Parse("{ \"schemaVersion\": 1 }");
        Assert.Equal(Presets.Empty, presets);
        Assert.Throws<JsonException>(() => Presets.Parse("{ \"turnLane\": { \"length\": \"70\" } }"));
        Assert.Throws<JsonException>(() => Presets.Parse("{ \"schemaVersion\": 2 }"));
    }
}
