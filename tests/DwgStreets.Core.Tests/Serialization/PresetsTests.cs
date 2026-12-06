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
        Assert.Equal(new AxisPreset(40), presets.Axis);
    }

    [Fact]
    public void MissingSectionsAreNullAndWrongTypesRejected()
    {
        var presets = Presets.Parse("{ \"schemaVersion\": 1 }");
        Assert.Equal(Presets.Empty, presets);
        Assert.Throws<JsonException>(() => Presets.Parse("{ \"axis\": { \"defaultRadius\": \"40\" } }"));
        Assert.Throws<JsonException>(() => Presets.Parse("{ \"schemaVersion\": 2 }"));
    }
}
