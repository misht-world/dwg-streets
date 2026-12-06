using System.Linq;
using DwgStreets.Core.Model;
using DwgStreets.UI.Palette;
using Xunit;

namespace DwgStreets.UI.Tests;

public class PaletteViewModelTests
{
    [Fact]
    public void LibraryBySectionsWithDefaultMarked()
    {
        var host = new FakeHost { DefaultId = "two" };
        var vm = new PaletteViewModel(host);
        Assert.Equal(new[] { "Магистральные", "Местные", "Проезды" }, vm.Sections.Select(s => s.Name));
        Assert.True(vm.Sections[2].IsEmpty);
        Assert.False(vm.Sections[0].Tiles[0].IsDefault);
        Assert.True(vm.Sections[1].Tiles[0].IsDefault);
        Assert.Equal(TemplateTile.PreviewWidth, vm.Sections[0].Tiles[0].Preview.Sum(p => p.Width), 6);
        Assert.False(vm.HasStreet);
    }

    [Fact]
    public void DefaultIsFirstTemplateWhenNotSet()
    {
        var vm = new PaletteViewModel(new FakeHost());
        Assert.True(vm.Sections[0].Tiles[0].IsDefault);
    }

    [Fact]
    public void TileAppliesToLinesWithItsSection()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        vm.ApplyTileCommand.Execute(vm.Sections[1].Tiles[0]);
        Assert.Equal("two", host.AppliedToLines!.Value.Template.Id);
        Assert.Equal("Местные", host.AppliedToLines.Value.Section);
        Assert.Contains("выберите линии", vm.Status);
    }

    [Fact]
    public void StarSetsDefault()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        var tile = vm.Sections[1].Tiles[0];
        Assert.True(vm.SetDefaultCommand.CanExecute(tile));
        vm.SetDefaultCommand.Execute(tile);
        Assert.Equal("two", host.DefaultId);
        Assert.True(vm.Sections[1].Tiles[0].IsDefault);
        Assert.False(vm.Sections[0].Tiles[0].IsDefault);
        Assert.False(vm.SetDefaultCommand.CanExecute(vm.Sections[1].Tiles[0]));
        Assert.Contains("по умолчанию", vm.Status);
    }

    [Fact]
    public void StreetIsShownRenamedAndEdited()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        var street = StreetTemplates.NewStreet("s", "ул. Новая", host.Templates[1]) with { CategoryId = "Магистральные" };
        vm.LoadRoad("Ось 2A3F · 142.8 м", street);
        Assert.True(vm.HasStreet);
        Assert.Equal("ул. Новая", vm.RoadName);
        Assert.Contains("Четыре полосы", vm.StreetTemplateInfo);
        Assert.NotEmpty(vm.StreetPreview);

        vm.RoadName = "ул. Старая";
        Assert.Equal("ул. Старая", host.Applied!.Value.Name);
        Assert.Same(host.Templates[1], host.Applied.Value.Template);

        vm.EditStreetCommand.Execute(null);
        var editor = Assert.Single(host.Editors);
        Assert.Equal("ул. Старая", editor.StreetName);
        Assert.Equal("Магистральные", editor.Section!.Name);
    }

    [Fact]
    public void LineWithoutStreet()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        vm.LoadRoad("Ось 1F", null);
        Assert.False(vm.HasStreet);
        Assert.False(vm.EditStreetCommand.CanExecute(null));
        Assert.Contains("не улица", vm.AxisInfo);
        vm.PickRoadCommand.Execute(null);
        Assert.Equal(1, host.PickRequests);
    }

    [Fact]
    public void EditTileOpensLibraryEditorAndRefreshesAfterSave()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        vm.EditTileCommand.Execute(vm.Sections[1].Tiles[0]);
        var editor = Assert.Single(host.Editors);
        Assert.False(editor.IsStreet);
        editor.TemplateName = "Мой";
        editor.SaveTemplateCommand.Execute(null);
        Assert.Equal(new[] { "Две полосы", "Мой" }, vm.Sections[1].Tiles.Select(t => t.Name));
    }

    [Fact]
    public void DuplicateGoesToSameSectionAndOpensEditor()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        vm.DuplicateTileCommand.Execute(vm.Sections[1].Tiles[0]);
        var (copy, folder) = Assert.Single(host.Saved);
        Assert.Equal("Две полосы (копия)", copy.Name);
        Assert.NotEqual("two", copy.Id);
        Assert.Equal("2 Местные", folder);
        Assert.True(copy.SameAs(host.Templates[0] with { Id = copy.Id, Name = copy.Name }));
        Assert.Equal(new[] { "Две полосы", "Две полосы (копия)" }, vm.Sections[1].Tiles.Select(t => t.Name));

        // Окно копии: сохранение перезаписывает копию, а не оригинал.
        var editor = Assert.Single(host.Editors);
        Assert.Equal(copy.Id, editor.TemplateId);
        Assert.Equal("Местные", editor.Section!.Name);

        // Вторая копия — со своим именем.
        vm.DuplicateTileCommand.Execute(vm.Sections[1].Tiles[0]);
        Assert.Equal("Две полосы (копия 2)", host.Saved[1].Template.Name);
    }
}
