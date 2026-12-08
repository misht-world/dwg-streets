using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.Core.Tests.Generation;
using Xunit;

namespace SimpleRoad.Core.Tests.Serialization;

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
            "{\"id\":\"x\",\"left\":[{\"type\":\"Street\",\"width\":3}]}"));
        Assert.Contains("Carriageway", ex.Message);
    }

    [Fact]
    public void RoadRoundTrip()
    {
        var road = new Street("8f1c", "ул. Новая", SampleTemplates.Asymmetric())
        {
            AxisHandle = "2A3F",
            OutputBlockHandle = "2B10",
        };
        var json = StreetSerializer.Serialize(road);
        Assert.Contains($"\"schemaVersion\":{StreetSerializer.CurrentVersion}", json);

        var again = StreetSerializer.Deserialize(json);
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
        var json = StreetSerializer.Serialize(new Street("x", "", SampleTemplates.TwoLane())).Replace($"\"schemaVersion\":{StreetSerializer.CurrentVersion}", "\"schemaVersion\":99");
        var ex = Assert.Throws<JsonException>(() => StreetSerializer.Deserialize(json));
        Assert.Contains("новой версией", ex.Message);
    }

    [Fact]
    public void ElementsRoundTripWithProfiles()
    {
        var street = StreetTemplates.NewStreet("s1", "ул. Новая", SampleTemplates.FourLane());
        var moved = street.Elements[1] with
        {
            Profile = new OffsetProfile(new[] { new ProfilePoint(0, 7), new ProfilePoint(40, 7), new ProfilePoint(60, 9.125) }, true, false),
            Justification = Justification.Left,
            Neighbors = NeighborMode.FillGreen,
            AxisHandle = "3C1",
        };
        street = street with { Elements = new[] { street.Elements[0], moved }.Concat(street.Elements.Skip(2)).ToList() };

        var again = StreetSerializer.Deserialize(StreetSerializer.Serialize(street));
        Assert.Equal(street.Elements.Select(e => e.Id), again.Elements.Select(e => e.Id));
        for (var i = 0; i < street.Elements.Count; i++)
        {
            var (x, y) = (street.Elements[i], again.Elements[i]);
            Assert.Equal(x.Side, y.Side);
            Assert.Equal(x.Justification, y.Justification);
            Assert.Equal(x.Neighbors, y.Neighbors);
            Assert.Equal(x.AxisHandle, y.AxisHandle);
            Assert.True(x.Element.SameAs(y.Element));
            Assert.Equal(x.Profile.FromStart, y.Profile.FromStart);
            Assert.Equal(x.Profile.ToEnd, y.Profile.ToEnd);
            Assert.Equal(x.Profile.Points, y.Profile.Points);
        }
    }

    [Fact]
    public void ElementWithoutProfilePointsIsRejected()
    {
        var json = StreetSerializer.Serialize(StreetTemplates.NewStreet("s", "", SampleTemplates.TwoLane()));
        var o = (JsonObject)JsonNode.Parse(json);
        var profile = o.Array("elements").Objects.First().Object("profile");
        profile["points"] = new JsonArray(new JsonNode[] { new JsonObject { ["s"] = new JsonNumber(0), ["offset"] = new JsonNumber(1) } });
        var ex = Assert.Throws<JsonException>(() => StreetSerializer.Deserialize(o.ToJson(indented: false)));
        Assert.Contains("двух точек", ex.Message);
    }

    [Fact]
    public void MinAxisRadiusRoundTripsAndIsValidated()
    {
        var template = SampleTemplates.TwoLane() with { MinAxisRadius = 250 };
        var road = StreetSerializer.Deserialize(StreetSerializer.Serialize(new Street("r", "", template)));
        Assert.Equal(250, road.Template.MinAxisRadius);
        Assert.True(road.Template.SameAs(template));
        Assert.False(road.Template.SameAs(SampleTemplates.TwoLane()));
        Assert.Contains((template with { MinAxisRadius = 0 }).Validate(), e => e.Contains("радиус"));
    }

    [Fact]
    public void PassageFlagAndJoinRadiusRoundTripAndDefault()
    {
        var street = StreetTemplates.NewStreet("p", "", SampleTemplates.TwoLane()) with { IsPassage = true, JoinRadius = 10, Joined = new[] { "a", "b" } };
        var again = StreetSerializer.Deserialize(StreetSerializer.Serialize(street));
        Assert.True(again.IsPassage);
        Assert.Equal(10, again.JoinRadius);
        Assert.Equal(new[] { "a", "b" }, again.Joined);

        // Старый чертёж: полей нет — обычная улица, радиус по умолчанию.
        var o = (JsonObject)JsonNode.Parse(StreetSerializer.Serialize(street));
        o["passage"] = null;
        o["joinRadius"] = null;
        o["joined"] = null;
        var old = StreetSerializer.Deserialize(o.ToJson(indented: false));
        Assert.False(old.IsPassage);
        Assert.Equal(Street.DefaultJoinRadius, old.JoinRadius);
        Assert.Empty(old.Joined);
    }

    [Fact]
    public void MissingSchemaIsRejected() =>
        Assert.Throws<JsonException>(() => StreetSerializer.Deserialize("{\"id\":\"x\"}"));

    [Fact]
    public void MigrationChainRunsInOrder()
    {
        var steps = new Dictionary<int, Func<JsonObject, JsonObject>>
        {
            [1] = o => { o["a"] = new JsonNumber(1); return o; },
            [2] = o => { o["b"] = new JsonNumber(o.Number("a") + 1); return o; },
        };
        var result = StreetSerializer.Migrate(new JsonObject(), 1, 3, steps);
        Assert.Equal(2, result.Number("b"));
        Assert.Equal(3, result.Number("schemaVersion"));
        Assert.Throws<JsonException>(() => StreetSerializer.Migrate(new JsonObject(), 1, 4, steps));
    }

    [Fact]
    public void ShippedTemplatesAreValidAndGenerate()
    {
        var dir = Path.Combine(Snapshot.RepoRoot(), "data", "templates");
        var library = TemplateLibrary.Load(dir);
        Assert.Empty(library.Errors);
        Assert.Equal(
            new[] { "Магистральные улицы городского значения", "Магистральные улицы районного значения", "Улицы местного значения", "Проезды" },
            library.Sections.Select(s => s.Name));
        Assert.Equal("Магистральные улицы районного значения", library.SectionOf("street_2x2_bike"));
        Assert.True(library.IsPassage("passage_6"));
        Assert.False(library.IsPassage("street_2x2_bike"));
        var axis = new Path2(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(50, 0)) });
        foreach (var t in library.Templates)
        {
            Assert.Empty(RoadGenerator.Generate(axis, t).Warnings);
        }
    }

    [Fact]
    public void UserDirectoryOverridesById()
    {
        var root = Path.Combine(Path.GetTempPath(), "simpleroad-test-" + Guid.NewGuid().ToString("N"));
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
    public void SectionsAreFoldersMergedAcrossRoots()
    {
        var root = Path.Combine(Path.GetTempPath(), "simpleroad-test-" + Guid.NewGuid().ToString("N"));
        var shipped = Path.Combine(root, "a");
        var user = Path.Combine(root, "b");
        try
        {
            Directory.CreateDirectory(Path.Combine(shipped, "1 Магистральные"));
            Directory.CreateDirectory(Path.Combine(shipped, "2 Местные", "старые"));
            Directory.CreateDirectory(Path.Combine(user, "2 Местные"));
            Directory.CreateDirectory(Path.Combine(user, "Мои"));
            File.WriteAllText(Path.Combine(shipped, "2 Местные", "старые", "t.json"), TemplateLibrary.ToJson(SampleTemplates.TwoLane()));
            File.WriteAllText(Path.Combine(user, "2 Местные", "f.json"), TemplateLibrary.ToJson(SampleTemplates.FourLane()));
            File.WriteAllText(Path.Combine(user, "Мои", "a.json"), TemplateLibrary.ToJson(SampleTemplates.Asymmetric()));
            File.WriteAllText(Path.Combine(user, "loose.json"), TemplateLibrary.ToJson(SampleTemplates.TwoLane() with { Id = "loose" }));

            var library = TemplateLibrary.Load(shipped, user);
            Assert.Empty(library.Errors);
            Assert.Equal(new[] { "Магистральные", "Местные", "Мои", TemplateLibrary.OtherSection }, library.Sections.Select(s => s.Name));
            Assert.Empty(library.Sections[0].Templates); // пустая папка — пустой раздел
            Assert.Equal(new[] { "2 полосы", "4 полосы" }, library.Sections[1].Templates.Select(t => t.Name));
            Assert.Equal("2 Местные", library.Sections[1].Folder);
            Assert.Equal("Мои", library.SectionOf("asym"));
            Assert.Equal(new[] { "2lane", "4lane", "asym", "loose" }, library.Templates.Select(t => t.Id));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("2+2 полосы, велодорожка", "2_2_полосы_велодорожка")]
    [InlineData("  ", "template")]
    public void IdFromName(string name, string id) => Assert.Equal(id, TemplateLibrary.IdFromName(name));

    [Fact]
    public void LayerConfigDefaultsAndOverrides()
    {
        Assert.Equal("SR_CARRIAGEWAY", LayerConfig.Default[OutputLayer.Carriageway].Name);
        var config = LayerConfig.Parse("{\"Lane\":{\"name\":\"РАЗМЕТКА\",\"color\":2}}");
        Assert.Equal("РАЗМЕТКА", config[OutputLayer.Lane].Name);
        Assert.Equal(2, config[OutputLayer.Lane].Color);
        Assert.Equal("DASHED", config[OutputLayer.Lane].Linetype);
        Assert.Equal("SR_STREET", config.Road.Name);
        Assert.Equal("SR_AXES", config.Axes.Name);
        Assert.Throws<JsonException>(() => LayerConfig.Parse("{\"Lanes\":{}}"));

        var shipped = LayerConfig.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "layers.json")));
        Assert.Equal("SR_TRAM", shipped[OutputLayer.Tram].Name);
        Assert.Equal(("SR_FILL_SIDEWALK", (short)41, 20), (shipped.Fill(ElementType.Sidewalk)!.Name, shipped.Fill(ElementType.Sidewalk)!.Color, shipped.Fill(ElementType.Sidewalk)!.Transparency));
        Assert.Equal(0, shipped.Fill(ElementType.Bike)!.Transparency);

        // Оси (основные и элементов) не печатаются; остальные слои — печатаются; "plot" можно поменять.
        Assert.Equal(("SR_STREET_AXIS", false), (shipped.StreetAxis.Name, shipped.StreetAxis.Plot));
        Assert.False(shipped.Axes.Plot);
        Assert.False(LayerConfig.Default.Axes.Plot);
        Assert.True(shipped[OutputLayer.Carriageway].Plot);
        Assert.True(LayerConfig.Parse("{\"Axes\":{\"plot\":true}}").Axes.Plot);
    }

    [Fact]
    public void FillLayersFollowElementTypes()
    {
        var config = LayerConfig.Parse("{\"FillGreen\":{\"color\":3,\"transparency\":50}}");
        Assert.Equal(("SR_FILL_GREEN", (short)3, 50), (config.Fill(ElementType.Median)!.Name, config.Fill(ElementType.Median)!.Color, config.Fill(ElementType.Median)!.Transparency));
        Assert.Equal(252, config.Fill(ElementType.Carriageway)!.Color);
        Assert.Null(config.Fill(ElementType.Gap));
        Assert.Null(config.Fill(ElementType.TramBed));
    }
}
