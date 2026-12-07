using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.UI.Palette;
using Xunit;

namespace SimpleRoad.UI.Tests;

public class JunctionCardTests
{
    private static Path2 Line(double x1, double y1, double x2, double y2) => new(new SimpleRoad.Core.Geometry.Segment[] { new LineSeg(new Vec2(x1, y1), new Vec2(x2, y2)) });

    /// <summary>
    /// Крест трамвайных улиц: «ул. Ленина» запад → восток, «пр. Мира» юг → север; угол СВ — свой R 20; поворот трамвая
    /// с восточной ветви Ленина на северную ветвь Мира.
    /// </summary>
    internal static (Junction Junction, JunctionGeometry Geometry, Dictionary<string, string> Names) Sample()
    {
        var tram = new RoadTemplate("tram", "Трамвай", new[]
        {
            TemplateElement.TramBed(atAxis: true),
            TemplateElement.Carriageway(new Lane(3.5)),
            TemplateElement.Of(ElementType.Sidewalk, 3),
        });
        var roads = new Dictionary<string, JunctionRoad>
        {
            ["a"] = new(Line(-100, 0, 100, 0), StreetTemplates.NewStreet("a", "ул. Ленина", tram)),
            ["b"] = new(Line(0, -100, 0, 100), StreetTemplates.NewStreet("b", "пр. Мира", tram)),
        };
        var junction = new Junction("j", Vec2.Zero, new[] { "a", "b" }, 12) { CornerRadii = new Dictionary<string, double> { ["0+"] = 20 } };
        var tracks = JunctionGenerator.Generate(junction, roads).Tracks;
        var east = tracks.First(t => t.Ref is { Road: 0, Direction: 1 }).Ref;
        var north = tracks.First(t => t.Ref is { Road: 1, Direction: 1 }).Ref;
        junction = junction with { TramTurns = new[] { new TramTurn(east, north, 30) } };
        return (junction, JunctionGenerator.Generate(junction, roads), new Dictionary<string, string> { ["a"] = "ул. Ленина", ["b"] = "пр. Мира" });
    }

    private static (PaletteViewModel Vm, JunctionCardViewModel Card, FakeHost Host, Junction Junction) Load()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        var (junction, geometry, names) = Sample();
        vm.LoadJunction(junction, geometry, names);
        return (vm, vm.Junction!, host, junction);
    }

    [Fact]
    public void CardShowsStreetsCornersAndTramTurns()
    {
        var (vm, card, _, _) = Load();
        Assert.Equal(PaletteMode.Junction, vm.Mode);
        Assert.Null(vm.CrossSection);
        Assert.Contains("Радиусы", vm.Hint);
        Assert.Equal("ул. Ленина × пр. Мира", card.Title);
        Assert.Equal("12", card.CornerRadius);

        // Четыре угла, названы по сторонам света; свой радиус — только у СВ.
        Assert.Equal(4, card.Corners.Count);
        var ne = card.Corners.Single(c => c.Key == "0+");
        Assert.Equal("СВ · ул. Ленина — пр. Мира", ne.Name);
        Assert.Equal(("20", true), (ne.Radius, ne.IsOwn));
        Assert.All(card.Corners.Where(c => c != ne), c => Assert.Equal(("12", false), (c.Radius, c.IsOwn)));
        Assert.Equal(new[] { "СВ", "СЗ", "ЮВ", "ЮЗ" }, card.Corners.Select(c => c.Name.Split(' ')[0]));

        var turn = Assert.Single(card.TramTurns);
        Assert.Equal("ул. Ленина (В) → пр. Мира (С)", turn.Name);
        Assert.True(turn.IsInner);
        Assert.Equal("30", turn.Radius);
        Assert.True(card.AddTramTurnCommand.CanExecute(null));
    }

    [Fact]
    public void EditsGoToTheDrawing()
    {
        var (vm, card, host, junction) = Load();

        card.CornerRadius = "15";
        Assert.Equal(15, host.JunctionEdits.Last().Change(junction).CornerRadius);

        var ne = card.Corners.Single(c => c.Key == "0+");
        ne.Radius = "25,5";
        Assert.Equal(25.5, host.JunctionEdits.Last().Change(junction).CornerRadii["0+"]);
        ne.ResetCommand.Execute(null);
        Assert.Empty(host.JunctionEdits.Last().Change(junction).CornerRadii);
        Assert.False(card.Corners.Single(c => c.Key == "0-").ResetCommand.CanExecute(null));

        // Не число — в чертёж ничего, в подсказке — почему.
        var edits = host.JunctionEdits.Count;
        ne.Radius = "много";
        Assert.Equal(edits, host.JunctionEdits.Count);
        Assert.Contains("число", vm.Hint);

        ne.ShowCommand.Execute(null);
        Assert.Equal(("j", "0+"), host.Highlighted.Single());

        // Радиус поворота: меньше 30 — 30 (уже 30 — ничего не уходит); 40 — уходит.
        var turn = card.TramTurns[0];
        turn.Radius = "25";
        Assert.Equal(edits, host.JunctionEdits.Count);
        Assert.Contains("не меньше 30", vm.Hint);
        turn.Radius = "40";
        Assert.Equal(40, host.JunctionEdits.Last().Change(junction).TramTurns[0].Radius);
        turn.RemoveCommand.Execute(null);
        Assert.Empty(host.JunctionEdits.Last().Change(junction).TramTurns);
        Assert.All(host.JunctionEdits, e => Assert.Equal("j", e.Id));

        card.AddTramTurnCommand.Execute(null);
        Assert.Equal("j", host.TramTurnRequests.Single());
        Assert.Contains("откуда", vm.Hint);
    }

    [Fact]
    public void DeleteAndOtherSelectionLeaveTheCard()
    {
        var (vm, card, host, _) = Load();
        card.DeleteCommand.Execute(null);
        Assert.Equal("j", host.DeletedJunctions.Single());
        Assert.Contains("Undo", vm.Hint);

        vm.LoadRoad("Ось", StreetTemplates.NewStreet("s", "ул. Новая", host.Templates[1]));
        Assert.Equal(PaletteMode.Street, vm.Mode);
        Assert.Null(vm.Junction);

        var (junction, geometry, names) = Sample();
        vm.LoadJunction(junction, geometry, names);
        vm.ClearSelection();
        Assert.Equal(PaletteMode.Library, vm.Mode);
        Assert.Null(vm.Junction);
    }

    [Fact]
    public void CompassFollowsTheDrawing()
    {
        Assert.Equal("В", JunctionCardViewModel.Compass(0));
        Assert.Equal("С", JunctionCardViewModel.Compass(System.Math.PI / 2));
        Assert.Equal("ЮВ", JunctionCardViewModel.Compass(-System.Math.PI / 4));
        Assert.Equal("В", JunctionCardViewModel.Compass(2 * System.Math.PI - 0.1));
    }

    [Fact]
    public void JunctionHelpers()
    {
        var (junction, _, _) = Sample();
        Assert.Empty(junction.WithCornerRadius("0+", 12).CornerRadii);
        Assert.Equal(30, junction.WithTramTurnRadius(0, 10).TramTurns[0].Radius);
        Assert.Same(junction, junction.WithoutTramTurn(5));
    }
}
