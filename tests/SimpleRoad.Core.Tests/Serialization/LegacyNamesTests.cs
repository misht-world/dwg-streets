using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Serialization;
using Xunit;

namespace SimpleRoad.Core.Tests.Serialization;

/// <summary>Переименование DwgStreets → Simple Road (пользователь, 2026-12-07): прежние слои и настройки переводятся.</summary>
public class LegacyNamesTests
{
    [Theory]
    [InlineData("DS_LANE", "SR_LANE")]
    [InlineData("ds_lane_bus", "SR_LANE_BUS")]
    [InlineData("DS_FILL_GREEN", "SR_FILL_GREEN")]
    [InlineData("DS_STREET", "SR_STREET")]
    [InlineData("DS_SOMETHING", null)]
    [InlineData("АД_Разметка", null)]
    [InlineData("SR_LANE", null)]
    public void OldDefaultLayersAreRenamed(string name, string? expected) =>
        Assert.Equal(expected, LegacyNames.Layer(name));

    [Fact]
    public void OldLayersJsonGetsNewDefaultNames()
    {
        var json = "{ \"Lane\": { \"name\": \"DS_LANE\" }, \"Green\": { \"name\": \"Мой газон\" }, \"Bike\": { \"name\": \"DS_BIKE\", \"color\": 1 } }";
        var config = LayerConfig.Parse(LegacyNames.LayersJson(json));
        Assert.Equal("SR_LANE", config[OutputLayer.Lane].Name);
        Assert.Equal("Мой газон", config[OutputLayer.Green].Name);
        Assert.Equal("SR_BIKE", config[OutputLayer.Bike].Name);
    }
}
