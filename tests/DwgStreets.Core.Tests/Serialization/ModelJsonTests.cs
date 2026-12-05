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
            StationStart = 120.5,
            OutputBlockHandle = "2B10",
        };
        var json = RoadSerializer.Serialize(road);
        Assert.Contains($"\"schemaVersion\":{RoadSerializer.CurrentVersion}", json);

        var again = RoadSerializer.Deserialize(json);
        Assert.Equal(road.Id, again.Id);
        Assert.Equal(road.Name, again.Name);
        Assert.Null(again.CategoryId);
        Assert.Equal("2A3F", again.AxisHandle);
        Assert.Equal(120.5, again.StationStart);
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
    public void Version1IsMigratedToCurrent()
    {
        // Модель этапа 1: шаблон без участков и событий.
        var v1 = "{\"schemaVersion\":1,\"id\":\"r1\",\"name\":\"ул. Старая\",\"stationStart\":100,"
                 + "\"template\":{\"id\":\"t\",\"name\":\"t\",\"symmetric\":true,\"left\":[{\"type\":\"Sidewalk\",\"width\":3}],\"right\":[]}}";
        var road = RoadSerializer.Deserialize(v1);
        Assert.Equal("ул. Старая", road.Name);
        Assert.Equal(100, road.StationStart);
        Assert.Empty(road.Regions);
        Assert.Empty(road.Events);
        Assert.Contains($"\"schemaVersion\":{RoadSerializer.CurrentVersion}", RoadSerializer.Serialize(road));
    }

    [Fact]
    public void Version3TemplatesGetNoMinAxisRadius()
    {
        var v3 = "{\"schemaVersion\":3,\"id\":\"r\",\"name\":\"\",\"template\":{\"id\":\"t\",\"name\":\"t\",\"left\":[{\"type\":\"Sidewalk\",\"width\":3}]},"
                 + "\"regions\":[{\"from\":10,\"to\":50,\"transitionIn\":0,\"transitionOut\":0,\"template\":{\"id\":\"u\",\"name\":\"u\",\"left\":[{\"type\":\"Sidewalk\",\"width\":4}]}}],\"events\":[]}";
        var migrated = RoadSerializer.MigrateToCurrent((JsonObject)JsonNode.Parse(v3), 3);
        Assert.IsType<JsonNull>(migrated.Object("template")["minAxisRadius"]);
        Assert.IsType<JsonNull>(migrated.Array("regions").Objects.Single().Object("template")["minAxisRadius"]);
        var road = RoadSerializer.Deserialize(v3);
        Assert.Null(road.Template.MinAxisRadius);
        Assert.Null(road.Regions[0].Template.MinAxisRadius);
    }

    [Fact]
    public void SideRoadEndsRoundTripAndOldSideRoadsKeepTapers()
    {
        var r = DwgStreets.Core.Tests.Debug.EventSnapshotTests.TypicalSideRoad(130, 300, SideRoadEnd.Lane, SideRoadEnd.Plain) with { Side = Side.Left };
        var back = (SideRoad)RoadSerializer.Deserialize(RoadSerializer.Serialize(new Road("r", "", SampleTemplates.TwoLane()) { Events = new RoadEvent[] { r } })).Events[0];
        Assert.Equal((SideRoadEnd.Lane, SideRoadEnd.Plain, 70.0, 30.0, 146.0, 12.0, 1.0, 0.75),
            (back.StartEnd, back.EndEnd, back.LaneLength, back.LaneTaper, back.EntryAngle, back.EntryRadius, back.IslandRadius, back.BikeGap));
        Assert.Equal(Side.Left, back.Side);

        var v3 = "{\"schemaVersion\":3,\"id\":\"r\",\"name\":\"\",\"template\":{\"id\":\"t\",\"name\":\"t\",\"left\":[{\"type\":\"Sidewalk\",\"width\":3}]},\"regions\":[],"
                 + "\"events\":[{\"kind\":\"sideRoad\",\"side\":\"Right\",\"from\":40,\"to\":220,\"separatorWidth\":2,\"lanes\":[{\"width\":3.5}],\"transitionIn\":25,\"transitionOut\":25}]}";
        var migrated = RoadSerializer.MigrateToCurrent((JsonObject)JsonNode.Parse(v3), 3);
        Assert.Equal("Taper", migrated.Array("events").Objects.Single().String("startEnd"));
        var old = (SideRoad)RoadSerializer.Deserialize(v3).Events[0];
        Assert.Equal((SideRoadEnd.Taper, SideRoadEnd.Taper, 25.0), (old.StartEnd, old.EndEnd, old.TransitionIn));
    }

    [Fact]
    public void Version4GetsWideningRadiusAndSideRoadEntryAngle()
    {
        var v4 = "{\"schemaVersion\":4,\"id\":\"r\",\"name\":\"\",\"template\":{\"id\":\"t\",\"name\":\"t\",\"minAxisRadius\":null,\"left\":[{\"type\":\"Sidewalk\",\"width\":3}]},\"regions\":[],"
                 + "\"events\":[{\"kind\":\"widening\",\"side\":\"Right\",\"from\":40,\"to\":140,\"elementIndex\":0,\"width\":3.5,\"transitionIn\":30,\"transitionOut\":0,\"mode\":\"LaneOuter\"},"
                 + "{\"kind\":\"sideRoad\",\"side\":\"Right\",\"from\":200,\"to\":300,\"separatorWidth\":2,\"lanes\":[{\"width\":7}],\"transitionIn\":0,\"transitionOut\":0,"
                 + "\"startEnd\":\"Lane\",\"endEnd\":\"Plain\",\"laneLength\":70,\"laneTaper\":30,\"entryLength\":20,\"entryRadius\":15,\"islandRadius\":1,\"bikeGap\":0.75}]}";
        var migrated = RoadSerializer.MigrateToCurrent((JsonObject)JsonNode.Parse(v4), 4);
        var events = migrated.Array("events").Objects.ToList();
        Assert.Equal(0, events[0].OptNumber("radius", -1));
        Assert.Equal(SideRoad.DefaultEntryAngle, events[1].OptNumber("entryAngle", -1));

        var road = RoadSerializer.Deserialize(v4);
        Assert.Equal(0, ((Widening)road.Events[0]).Radius);
        Assert.Equal(146, ((SideRoad)road.Events[1]).EntryAngle);

        var widening = (Widening)road.Events[0] with { Radius = 12 };
        var back = RoadSerializer.Deserialize(RoadSerializer.Serialize(road with { Events = new RoadEvent[] { widening } }));
        Assert.Equal(12, ((Widening)back.Events[0]).Radius);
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
    public void RegionsAndEventsRoundTrip()
    {
        var road = new Road("r", "Улица", SampleTemplates.TwoLane())
        {
            Regions = new[] { new Region(100, 300, SampleTemplates.FourLane(), 40, 30) },
            Events = new RoadEvent[]
            {
                new Widening(50, 120, 0, 3.5, 30, 0, WideningMode.LaneInner) { Side = Side.Left },
                new BusPocket(400, 20, 30, 15, 3, 2) { Side = Side.Right },
                new BusStopOnLane(500, 25, 2.5) { Side = Side.Left },
                new SideRoad(600, 800, 4, new[] { new Lane(3.5), new Lane(3.5, LaneUsage.BusShared) }, 20, 25) { Side = Side.Right },
                new Driveway(700, 6, 8, 75, false, 4) { Side = Side.Left },
            },
        };
        var back = RoadSerializer.Deserialize(RoadSerializer.Serialize(road));
        var region = Assert.Single(back.Regions);
        Assert.Equal((100.0, 300.0, 40.0, 30.0), (region.From, region.To, region.TransitionIn, region.TransitionOut));
        Assert.True(region.Template.SameAs(SampleTemplates.FourLane()));
        Assert.Equal(5, back.Events.Count);
        Assert.Equal(road.Events[0], back.Events[0]);
        Assert.Equal(road.Events[1], back.Events[1]);
        Assert.Equal(road.Events[2], back.Events[2]);
        var side = Assert.IsType<SideRoad>(back.Events[3]);
        Assert.Equal(Side.Right, side.Side);
        Assert.Equal(new[] { new Lane(3.5), new Lane(3.5, LaneUsage.BusShared) }, side.Lanes);
        Assert.Equal(road.Events[4], back.Events[4]);
    }

    [Fact]
    public void Version2DrivewaysKeepOpenMouth()
    {
        // Примыкание из беты 0.2.0-beta.1 (схема v2): поля curb нет, створ был открыт.
        var v2 = "{\"schemaVersion\":2,\"id\":\"r\",\"name\":\"\",\"stationStart\":0,"
                 + "\"template\":{\"id\":\"t\",\"name\":\"t\",\"symmetric\":true,\"left\":[{\"type\":\"Sidewalk\",\"width\":3}],\"right\":[]},"
                 + "\"regions\":[],\"events\":[{\"kind\":\"driveway\",\"side\":\"Left\",\"station\":50,\"width\":6,\"radius\":8}]}";
        var d = Assert.IsType<Driveway>(Assert.Single(RoadSerializer.Deserialize(v2).Events));
        Assert.False(d.Curb);
        Assert.True(new Driveway(10, 5, 5).Curb);
    }

    [Fact]
    public void UnknownEventKindIsReported()
    {
        var json = RoadSerializer.Serialize(new Road("x", "", SampleTemplates.TwoLane())).Replace("\"events\":[]", "\"events\":[{\"kind\":\"ufo\",\"side\":\"Left\"}]");
        var ex = Assert.Throws<JsonException>(() => RoadSerializer.Deserialize(json));
        Assert.Contains("ufo", ex.Message);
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
        Assert.Equal("SF_CARRIAGEWAY", LayerConfig.Default[OutputLayer.Carriageway].Name);
        var config = LayerConfig.Parse("{\"Lane\":{\"name\":\"РАЗМЕТКА\",\"color\":2}}");
        Assert.Equal("РАЗМЕТКА", config[OutputLayer.Lane].Name);
        Assert.Equal(2, config[OutputLayer.Lane].Color);
        Assert.Equal("DASHED", config[OutputLayer.Lane].Linetype);
        Assert.Equal("SF_ROAD", config.Road.Name);
        Assert.Throws<JsonException>(() => LayerConfig.Parse("{\"Lanes\":{}}"));

        var shipped = LayerConfig.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "layers.json")));
        Assert.Equal("SF_TRAM", shipped[OutputLayer.Tram].Name);
    }
}
