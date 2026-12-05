using System.Linq;
using DwgStreets.Core.Model;
using DwgStreets.UI.Palette;
using Xunit;

namespace DwgStreets.UI.Tests;

public class EventsEditorViewModelTests
{
    private static Road SampleRoad(FakeHost host) => new("id", "ул. Новая", host.Templates[0])
    {
        Regions = new[] { new Region(60, 230, host.Templates[1], 40, 30) },
        Events = new RoadEvent[]
        {
            new Driveway(120, 6, 8) { Side = Side.Right },
            new Widening(20, 90, 1, 3.5, 25, 0, WideningMode.LaneInner) { Side = Side.Left },
            new BusPocket(150, 25, 30, 20, 3, 2) { Side = Side.Right },
            new SideRoad(170, 260, 2, new[] { new Lane(3.5, LaneUsage.BusShared) }, 20, 20) { Side = Side.Left },
            new BusStopOnLane(200, 30, 2.5) { Side = Side.Left },
        },
    };

    private static EventsEditorViewModel Loaded(out FakeHost host, bool autoApply = false)
    {
        host = new FakeHost();
        var vm = new EventsEditorViewModel(host) { AutoApply = autoApply };
        vm.Load("Ось 2A · 300 м", SampleRoad(host));
        return vm;
    }

    [Fact]
    public void ListsRegionsAndEventsByStation()
    {
        var vm = Loaded(out _);
        Assert.Equal(6, vm.Items.Count);
        Assert.Equal(new[] { "Уширение", "Участок «Четыре полосы»", "Примыкание", "Карман", "Боковой проезд", "Остановка на полосе" },
            vm.Items.Select(i => i.Kind));
        Assert.Equal("Уширение · слева · 0+20.00 — 0+90.00", vm.Items[0].Title);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void UnchangedItemsRoundTrip()
    {
        var vm = Loaded(out var host);
        var road = SampleRoad(host);
        var models = vm.Items.Select(i => i.ToModel()).ToList();
        Assert.Equal(road.Regions, models.OfType<Region>());
        foreach (var e in road.Events.Where(e => e is not SideRoad))
        {
            Assert.Contains(e, models.OfType<RoadEvent>());
        }

        var side = Assert.Single(models.OfType<SideRoad>());
        Assert.Equal(new Lane(3.5, LaneUsage.BusShared), Assert.Single(side.Lanes));
    }

    [Fact]
    public void EditingFieldUpdatesModelAndTitle()
    {
        var vm = Loaded(out var host);
        var driveway = vm.Items.Single(i => i.Kind == "Примыкание");
        driveway.Field("radius")!.Text = "10,5";
        driveway.Field("station")!.Text = "1+25";
        driveway.Field("side")!.Choice = nameof(Side.Left);
        driveway.Field("curb")!.Flag = false;
        Assert.True(vm.IsDirty);
        Assert.Equal("Примыкание · слева · 1+25", driveway.Title);

        vm.ApplyCommand.Execute(null);
        var applied = Assert.IsType<Driveway>(host.AppliedEvents!.Value.Events.Single(e => e is Driveway));
        Assert.Equal(new Driveway(125, 6, 10.5, Curb: false) { Side = Side.Left }, applied);
    }

    [Fact]
    public void InvalidFieldBlocksApply()
    {
        var vm = Loaded(out var host, autoApply: true);
        var widening = vm.Items[0];
        widening.Field("width")!.Text = "abc";
        Assert.True(widening.HasErrors);
        Assert.True(vm.HasErrors);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.Equal(0, host.ApplyEventsCount);
        Assert.Null(widening.ToModel());

        widening.Field("width")!.Text = "4";
        Assert.Equal(1, host.ApplyEventsCount);
        Assert.Equal(4, Assert.IsType<Widening>(host.AppliedEvents!.Value.Events.Single(e => e is Widening)).Width);
    }

    [Fact]
    public void AutoApplyAfterEachValidEdit()
    {
        var vm = Loaded(out var host, autoApply: true);
        vm.Items.Single(i => i.IsRegion).Field("in")!.Text = "50";
        Assert.Equal(1, host.ApplyEventsCount);
        Assert.Equal(50, Assert.Single(host.AppliedEvents!.Value.Regions).TransitionIn);
    }

    [Fact]
    public void DeleteRemovesSelected()
    {
        var vm = Loaded(out var host);
        vm.Selected = vm.Items.Single(i => i.Kind == "Карман");
        vm.DeleteCommand.Execute(null);
        Assert.Equal(5, vm.Items.Count);
        vm.ApplyCommand.Execute(null);
        Assert.DoesNotContain(host.AppliedEvents!.Value.Events, e => e is BusPocket);
        Assert.Equal(4, host.AppliedEvents!.Value.Events.Count);
    }

    [Fact]
    public void SideRoadLanesKeepUsage()
    {
        var vm = Loaded(out _);
        var item = vm.Items.Single(i => i.Kind == "Боковой проезд");
        item.Field("lanes")!.Text = "3.75; 3";
        var model = Assert.IsType<SideRoad>(item.ToModel());
        Assert.Equal(new[] { new Lane(3.75, LaneUsage.BusShared), new Lane(3) }, model.Lanes);
    }

    [Fact]
    public void ShowUsesExtent()
    {
        var vm = Loaded(out var host);
        vm.Selected = vm.Items.Single(i => i.Kind == "Карман");
        vm.ShowCommand.Execute(null);
        Assert.Equal((150.0, 225.0), host.Shown);
    }

    [Fact]
    public void RevertRestoresLoadedRoad()
    {
        var vm = Loaded(out _);
        vm.Items[0].Field("width")!.Text = "9";
        vm.RevertCommand.Execute(null);
        Assert.False(vm.IsDirty);
        Assert.Equal("3.5", vm.Items[0].Field("width")!.Text);
    }

    [Fact]
    public void SideRoadEndsAreEditable()
    {
        var road = new SideRoad(130, 300, 2, new[] { new Lane(7) }, 0, 0)
        {
            Side = Side.Right, StartEnd = SideRoadEnd.Lane, EndEnd = SideRoadEnd.Plain,
            LaneLength = 70, LaneTaper = 30, EntryLength = 20, EntryRadius = 15, IslandRadius = 1, BikeGap = 0.75,
        };
        var item = EventItemViewModel.From(road);
        var same = (SideRoad)item.ToModel();
        Assert.Equal(road with { Lanes = same.Lanes }, same);
        Assert.Equal(7, Assert.Single(same.Lanes).Width);

        item.Field("endEnd")!.Choice = nameof(SideRoadEnd.Lane);
        item.Field("entryRadius")!.Text = "12";
        var changed = (SideRoad)item.ToModel();
        Assert.Equal((SideRoadEnd.Lane, 12.0, 70.0), (changed.EndEnd, changed.EntryRadius, changed.LaneLength));
    }
}
