using System.IO;
using SimpleRoad.Core.Serialization;
using Xunit;

namespace SimpleRoad.Core.Tests.Serialization;

public class PresetsTests
{
    [Fact]
    public void ShippedPresetsParse()
    {
        var file = Path.Combine(Snapshot.RepoRoot(), "data", "presets.json");
        var presets = Presets.Parse(File.ReadAllText(file));
        Assert.Equal(new AxisPreset(40), presets.Axis);
        Assert.Equal("street_2x2_bike", presets.Street.DefaultTemplate);
        Assert.Equal(0.5, presets.Grips.RadiusStep);
        Assert.Equal(new SimpleRoad.Core.Generation.MarkingStyle(0.4, 1.0, 0.5, 0.5, 1.0), presets.Markings);

        // Шаблон по умолчанию есть в поставке.
        var library = TemplateLibrary.Load(Path.Combine(Snapshot.RepoRoot(), "data", "templates"));
        Assert.Equal("street_2x2_bike", presets.DefaultTemplate(library.Templates)!.Id);
    }

    [Fact]
    public void DefaultTemplateIsChosenAndRewritten()
    {
        var templates = new[] { Generation.SampleTemplates.TwoLane(), Generation.SampleTemplates.FourLane() };
        Assert.Same(templates[0], Presets.Empty.DefaultTemplate(templates));
        Assert.Null(Presets.Empty.DefaultTemplate(System.Array.Empty<Model.RoadTemplate>()));

        // Файла пользователя нет — создаётся; есть — прочие ключи сохраняются.
        var created = Presets.Parse(Presets.WithDefaultTemplate(null, templates[1].Id));
        Assert.Same(templates[1], created.DefaultTemplate(templates));
        var json = Presets.WithDefaultTemplate("{ \"schemaVersion\": 1, \"axis\": { \"defaultRadius\": 60 } }", "nope");
        var kept = Presets.Parse(json);
        Assert.Equal(60, kept.Axis.DefaultRadius);
        Assert.Same(templates[0], kept.DefaultTemplate(templates)); // нет такого шаблона — первый
        Assert.Throws<JsonException>(() => Presets.Parse("{ \"street\": { \"defaultTemplate\": 5 } }"));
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
