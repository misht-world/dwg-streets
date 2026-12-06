using System.Linq;
using DwgStreets.Core.Model;
using DwgStreets.UI.Palette;
using Xunit;

namespace DwgStreets.UI.Tests;

public class TemplateEditorViewModelTests
{
    private static (TemplateEditorViewModel Vm, FakeHost Host) Create()
    {
        var host = new FakeHost();
        return (new TemplateEditorViewModel(host), host);
    }

    [Fact]
    public void StartsWithFirstLibraryTemplate()
    {
        var (vm, _) = Create();
        Assert.Equal("two", vm.TemplateId);
        Assert.Equal(2, vm.Left.Count);
        Assert.False(vm.IsDirty);
        Assert.False(vm.HasAxis);
        Assert.False(vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public void MinAxisRadiusFieldGoesToTemplate()
    {
        var (vm, _) = Create();
        Assert.Equal(string.Empty, vm.MinAxisRadius);
        Assert.Null(vm.ToTemplate().MinAxisRadius);

        vm.MinAxisRadius = "250,5";
        Assert.Equal(250.5, vm.ToTemplate().MinAxisRadius);
        Assert.True(vm.IsDirty);

        vm.MinAxisRadius = "много";
        Assert.Contains(vm.Errors, e => e.Contains("радиус"));

        vm.LoadTemplate(vm.ToTemplate() with { MinAxisRadius = 400 });
        Assert.Equal("400", vm.MinAxisRadius);
    }

    [Fact]
    public void LoadRoadAndApply()
    {
        var (vm, host) = Create();
        var road = new Street("id", "ул. Новая", host.Templates[1]);
        vm.LoadRoad("Ось 2A3F, 120 м", road);
        Assert.True(vm.HasAxis);
        Assert.Equal("ул. Новая", vm.RoadName);
        Assert.Equal(5, vm.Left.Count);
        Assert.False(vm.IsDirty);
        Assert.Equal("four", vm.SelectedLibraryTemplate!.Id);

        vm.Left[1].Lanes[0].Width = 3.75;
        Assert.True(vm.IsDirty);
        vm.ApplyCommand.Execute(null);
        Assert.NotNull(host.Applied);
        Assert.Equal("ул. Новая", host.Applied!.Value.Name);
        Assert.Equal(3.75, host.Applied.Value.Template.Left[1].Lanes[0].Width);
    }

    [Fact]
    public void AxisWithoutRoadKeepsCurrentTemplate()
    {
        var (vm, _) = Create();
        vm.LoadRoad("Ось 1F", null);
        Assert.Equal("two", vm.TemplateId);
        Assert.Equal("Улица", vm.RoadName);
        Assert.Contains("Применить", vm.Status);
    }

    [Fact]
    public void AddRemoveMoveElements()
    {
        var (vm, _) = Create();
        vm.Selected = vm.Left[0];
        vm.AddElement(ElementType.Green);
        Assert.Equal(ElementType.Green, vm.Left[1].Type);
        Assert.Same(vm.Left[1], vm.Selected);

        vm.Move(-1);
        Assert.Equal(ElementType.Green, vm.Left[0].Type);
        Assert.False(vm.CanMove(-1));

        vm.RemoveSelected();
        Assert.Equal(2, vm.Left.Count);
        Assert.Equal(ElementType.Carriageway, vm.Left[0].Type);
    }

    [Fact]
    public void ChangingTypeKeepsElementValid()
    {
        var (vm, _) = Create();
        var sidewalk = vm.Left[1];
        sidewalk.Type = ElementType.Carriageway;
        Assert.Single(sidewalk.Lanes);
        Assert.Empty(vm.Errors);

        var carriageway = vm.Left[0];
        carriageway.Type = ElementType.Green;
        Assert.Equal(3.5, carriageway.Width);
        Assert.Empty(vm.Errors);
    }

    [Fact]
    public void LanesEditing()
    {
        var (vm, _) = Create();
        vm.Selected = vm.Left[0];
        vm.AddLaneCommand.Execute(null);
        Assert.Equal(2, vm.Left[0].Lanes.Count);
        Assert.Equal(7, vm.ToTemplate().Left[0].TotalWidth);
        vm.RemoveLaneCommand.Execute(vm.Left[0].Lanes[1]);
        Assert.Single(vm.Left[0].Lanes);
        Assert.False(vm.RemoveLaneCommand.CanExecute(null));
    }

    [Fact]
    public void UnsymmetricCopiesLeftToRight()
    {
        var (vm, _) = Create();
        vm.Symmetric = false;
        Assert.Equal(vm.Left.Count, vm.Right.Count);
        vm.SideIndex = 1;
        Assert.Same(vm.Right, vm.Current);
        vm.Right[1].Width = 4;
        var t = vm.ToTemplate();
        Assert.Equal(2, t.On(Side.Left)[1].Width);
        Assert.Equal(4, t.On(Side.Right)[1].Width);

        vm.Symmetric = true;
        Assert.Equal(0, vm.SideIndex);
    }

    [Fact]
    public void ErrorsBlockApplyAndSave()
    {
        var (vm, _) = Create();
        vm.LoadRoad("Ось", null);
        vm.Left[1].Width = 0;
        Assert.NotEmpty(vm.Errors);
        Assert.Contains("ширина", vm.ErrorText);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.False(vm.SaveTemplateCommand.CanExecute(null));
    }

    [Fact]
    public void PreviewOrderLeftOuterToRightOuter()
    {
        var (vm, host) = Create();
        vm.LoadTemplate(host.Templates[1]);
        var labels = vm.Preview.Select(p => p.Label).ToList();
        Assert.Equal("Тротуар", labels.First());
        Assert.Equal("Ось", labels[5]);
        Assert.Equal("Тротуар", labels.Last());
        Assert.Equal(TemplateEditorViewModel.PreviewWidth, vm.Preview.Where(p => !p.IsAxis).Sum(p => p.Width) + 2, 6);
    }

    [Fact]
    public void SaveAndLoadLibrary()
    {
        var (vm, host) = Create();
        vm.TemplateId = "mine";
        vm.SaveTemplateCommand.Execute(null);
        Assert.Equal("mine", Assert.Single(host.Saved).Id);
        Assert.Contains("mine.json", vm.Status);

        vm.SelectedLibraryTemplate = host.Templates[1];
        vm.LoadTemplateCommand.Execute(null);
        Assert.Equal("four", vm.TemplateId);
    }

    [Fact]
    public void PickDelegatesToHost()
    {
        var (vm, host) = Create();
        vm.PickRoadCommand.Execute(null);
        Assert.Equal(1, host.PickRequests);
    }

    [Fact]
    public void StartsWithDefaultTemplateAndMarksItsTile()
    {
        var host = new FakeHost { DefaultId = "four" };
        var vm = new TemplateEditorViewModel(host);
        Assert.Equal("four", vm.TemplateId);
        Assert.Equal(new[] { false, true }, vm.Tiles.Select(t => t.IsDefault));
        Assert.Same(vm.Tiles[1], vm.SelectedTile);
        Assert.False(vm.SetDefaultCommand.CanExecute(null));
        Assert.Equal(TemplateTile.PreviewWidth, vm.Tiles[1].Preview.Sum(p => p.Width), 6);
    }

    [Fact]
    public void SetDefaultSavesSelectedTemplate()
    {
        var (vm, host) = Create();
        Assert.True(vm.Tiles[0].IsDefault); // не задан — первый
        vm.SelectedTile = vm.Tiles[1];
        Assert.Null(host.Applied); // ось не выбрана — только загрузка в редактор
        Assert.Equal("four", vm.TemplateId);
        vm.SetDefaultCommand.Execute(null);
        Assert.Equal("four", host.DefaultId);
        Assert.True(vm.Tiles[1].IsDefault);
        Assert.False(vm.Tiles[0].IsDefault);
        Assert.Contains("по умолчанию", vm.Status);
    }

    [Fact]
    public void TileAppliesToSelectedStreet()
    {
        var (vm, host) = Create();
        vm.LoadRoad("Ось 1", StreetTemplates.NewStreet("s", "ул. Новая", host.Templates[0]));
        vm.SelectedTile = vm.Tiles[1];
        Assert.Equal("ул. Новая", host.Applied!.Value.Name);
        Assert.Equal("four", host.Applied!.Value.Template.Id);
    }
}
