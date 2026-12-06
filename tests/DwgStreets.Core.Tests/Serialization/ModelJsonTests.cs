using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;
using DwgStreets.Core.Tests.Generation;
using Xunit;

namespace DwgStreets.Core.Tests.Serialization;

public class ModelJsonTests
{
    [Fact]
    public void TemplateRoundTrip()
    {
        foreach (var t in new[] { SampleTemplates.FourLane(), SampleTemplates.TwoLane(), SampleTemplates.Asymmetric() })
        {
            var again = TemplateLibrary.Parse(TemplateLibrary.ToJson(t));
            Assert.True(t.SameAs(again), t.Id);
        }
    }

    [Fact]
    public void UnknownEnumIsReported()
    {
        var ex = Assert.Throws<JsonException>(() => TemplateLibrary.Parse(
            "{\"id\":\"x\",\"left\":[{\"type\":\"Road\",\"width\":3}]}"));
        Assert.Contains("Carriageway", ex.Message);
    }

    [Fact]
    public void RoadRoundTrip()
    {
        var road = new Road("8f1c", "ул. Новая", SampleTemplates.Asymmetric())
        {
            AxisHandle = "2A3F",
            OutputBlockHandle = "2B10",
        };
        var json = RoadSerializer.Serialize(road);
        Assert.Contains($"\"schemaVersion\":{RoadSerializer.CurrentVersion}", json);

        var again = RoadSerializer.Deserialize(json);
        Assert.Equal(road.Id, again.Id);
        Assert.Equal(road.Name, again.Name);
        Assert.Null(again.CategoryId);
        Assert.Equal("2A3F", again.AxisHandle);
        Assert.Equal("2B10", again.OutputBlockHandle);
        Assert.True(road.Template.SameAs(again.Template));
    }

    [Fact]
    public void NewerSchemaIsRejected()
    {
        var json = RoadSerializer.Serialize(new Road("x", "", SampleTemplates.TwoLane())).Replace($"\"schemaVersion\":{RoadSerializer.CurrentVersion}", "\"schemaVersion\":99");
        var ex = Assert.Throws<JsonException>(() => RoadSerializer.Deserialize(json));
        Assert.Contains("новой версией", ex.Message);
    }

    [Fact]
    public void OldPrototypeSchemaIsRejected()
    {
        // Схемы прототипа v1 до 5-й не мигрируются: дорога пропускается с сообщением.
        var v4 = "{\"schemaVersion\":4,\"id\":\"r1\",\"name\":\"ул. Старая\","
                 + "\"template\":{\"id\":\"t\",\"name\":\"t\",\"symmetric\":true,\"left\":[{\"type\":\"Sidewalk\",\"width\":3}],\"right\":[]}}";
        var ex = Assert.Throws<JsonException>(() => RoadSerializer.Deserialize(v4));
        Assert.Contains("прототипа", ex.Message);
    }

    [Fact]
    public void Version5RegionsAndEventsAreIgnored()
    {
        var v5 = "{\"schemaVersion\":5,\"id\":\"r1\",\"name\":\"ул. Старая\",\"stationStart\":100,"
                 + "\"template\":{\"id\":\"t\",\"name\":\"t\",\"symmetric\":true,\"left\":[{\"type\":\"Sidewalk\",\"width\":3}],\"right\":[]},"
                 + "\"regions\":[{\"from\":1}],\"events\":[{\"kind\":\"widening\"}]}";
        var road = RoadSerializer.Deserialize(v5);
        Assert.Equal("ул. Старая", road.Name);
        var json = RoadSerializer.Serialize(road);
        Assert.DoesNotContain("events", json);
        Assert.DoesNotContain("stationStart", json);
    }

    [Fact]
    public void MinAxisRadiusRoundTripsAndIsValidated()
    {
        var template = SampleTemplates.TwoLane() with { MinAxisRadius = 250 };
        var road = RoadSerializer.Deserialize(RoadSerializer.Serialize(new Road("r", "", template)));
        Assert.Equal(250, road.Template.MinAxisRadius);
        Assert.True(road.Template.SameAs(template));
        Assert.False(road.Template.SameAs(SampleTemplates.TwoLane()));
        Assert.Contains((template with { MinAxisRadius = 0 }).Validate(), e => e.Contains("радиус"));
    }

    [Fact]
    public void MissingSchemaIsRejected() =>
        Assert.Throws<JsonException>(() => RoadSerializer.Deserialize("{\"id\":\"x\"}"));

    [Fact]
    public void MigrationChainRunsInOrder()
    {
        var steps = new Dictionary<int, Func<JsonObject, JsonObject>>
        {
            [1] = o => { o["a"] = new JsonNumber(1); return o; },
            [2] = o => { o["b"] = new JsonNumber(o.Number("a") + 1); return o; },
        };
        var result = RoadSerializer.Migrate(new JsonObject(), 1, 3, steps);
        Assert.Equal(2, result.Number("b"));
        Assert.Equal(3, result.Number("schemaVersion"));
        Assert.Throws<JsonException>(() => RoadSerializer.Migrate(new JsonObject(), 1, 4, steps));
    }

    [Fact]
    public void ShippedTemplatesAreValidAndGenerate()
    {
        var dir = Path.Combine(Snapshot.RepoRoot(), "data", "templates");
        var library = TemplateLibrary.Load(dir);
        Assert.Empty(library.Errors);
        Assert.True(library.Templates.Count >= 4);
        var axis = new Path2(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(50, 0)) });
        foreach (var t in library.Templates)
        {
            Assert.Empty(RoadGenerator.Generate(axis, t).Warnings);
        }
    }

    [Fact]
    public void UserDirectoryOverridesById()
    {
        var root = Path.Combine(Path.GetTempPath(), "dwgstreets-test-" + Guid.NewGuid().ToString("N"));
        var shipped = Directory.CreateDirectory(Path.Combine(root, "a")).FullName;
        var user = Directory.CreateDirectory(Path.Combine(root, "b")).FullName;
        try
        {
            File.WriteAllText(Path.Combine(shipped, "t.json"), TemplateLibrary.ToJson(SampleTemplates.TwoLane()));
            File.WriteAllText(Path.Combine(user, "t2.json"), TemplateLibrary.ToJson(SampleTemplates.TwoLane() with { Name = "Мой" }));
            File.WriteAllText(Path.Combine(user, "broken.json"), "{ oops");
            var library = TemplateLibrary.Load(shipped, user, Path.Combine(root, "missing"));
            Assert.Equal("Мой", library.Find("2lane")!.Name);
            Assert.Single(library.Errors);
            Assert.Contains("broken.json", library.Errors[0]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LayerConfigDefaultsAndOverrides()
    {
        Assert.Equal("DS_CARRIAGEWAY", LayerConfig.Default[OutputLayer.Carriageway].Name);
        var config = LayerConfig.Parse("{\"Lane\":{\"name\":\"РАЗМЕТКА\",\"color\":2}}");
        Assert.Equal("РАЗМЕТКА", config[OutputLayer.Lane].Name);
        Assert.Equal(2, config[OutputLayer.Lane].Color);
        Assert.Equal("DASHED", config[OutputLayer.Lane].Linetype);
        Assert.Equal("DS_STREET", config.Road.Name);
        Assert.Throws<JsonException>(() => LayerConfig.Parse("{\"Lanes\":{}}"));

        var shipped = LayerConfig.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "layers.json")));
        Assert.Equal("DS_TRAM", shipped[OutputLayer.Tram].Name);
    }
}
