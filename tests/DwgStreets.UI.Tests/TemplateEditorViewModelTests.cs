using System.Linq;
using DwgStreets.Core.Model;
using DwgStreets.UI.Palette;
using Xunit;

namespace DwgStreets.UI.Tests;

public class TemplateEditorViewModelTests
{
    /// <summary>Редактор шаблона библиотеки «Две полосы» (раздел «Местные»).</summary>
    private static (TemplateEditorViewModel Vm, FakeHost Host) Create(string? street = null)
    {
        var host = new FakeHost();
        return (new TemplateEditorViewModel(host, host.Templates[0], host.LoadLibrary().Sections, "Местные", street), host);
    }

    [Fact]
    public void LibraryTemplateCanBeSavedButNotApplied()
    {
        var (vm, _) = Create();
        Assert.Equal("two", vm.TemplateId);
        Assert.Equal(2, vm.Left.Count);
        Assert.False(vm.IsDirty);
        Assert.False(vm.IsStreet);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.Equal("Местные", vm.Section!.Name);
        Assert.Equal("Шаблон — Две полосы", vm.Title);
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
    public void StreetCrossSectionIsApplied()
    {
        var (vm, host) = Create("ул. Новая");
        Assert.True(vm.IsStreet);
        Assert.Equal("Поперечник — ул. Новая", vm.Title);
        vm.Left[0].Lanes[0].Width = 3.75;
        Assert.True(vm.IsDirty);
        vm.ApplyCommand.Execute(null);
        Assert.Equal("ул. Новая", host.Applied!.Value.Name);
        Assert.Equal(3.75, host.Applied.Value.Template.Left[0].Lanes[0].Width);
        Assert.False(vm.IsDirty);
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
        var (vm, _) = Create("ул. Новая");
        vm.Left[1].Width = 0;
        Assert.NotEmpty(vm.Errors);
        Assert.Contains("ширина", vm.ErrorText);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.False(vm.SaveTemplateCommand.CanExecute(null));
    }

    [Fact]
    public void PreviewOrderLeftOuterToRightOuter()
    {
        var host = new FakeHost();
        var vm = new TemplateEditorViewModel(host, host.Templates[1], host.LoadLibrary().Sections);
        var labels = vm.Preview.Select(p => p.Label).ToList();
        Assert.Equal("Тротуар", labels.First());
        Assert.Equal("Ось", labels[5]);
        Assert.Equal("Тротуар", labels.Last());
        Assert.Equal(TemplateEditorViewModel.PreviewWidth, vm.Preview.Where(p => !p.IsAxis).Sum(p => p.Width) + 2, 6);
    }

    [Fact]
    public void SaveKeepsIdUntilRenamedAndGoesToChosenSection()
    {
        var saved = 0;
        var host = new FakeHost();
        var vm = new TemplateEditorViewModel(host, host.Templates[0], host.LoadLibrary().Sections, "Местные", onSaved: () => saved++);
        vm.Left[1].Width = 2.5;
        vm.SaveTemplateCommand.Execute(null);
        Assert.Equal(("two", "2 Местные"), (host.Saved[0].Template.Id, host.Saved[0].Folder));
        Assert.Equal(1, saved);

        vm.TemplateName = "Проезд 6 м";
        vm.Section = vm.Sections.Single(s => s.Name == "Проезды");
        Assert.Equal("проезд_6_м", vm.TemplateId);
        vm.SaveTemplateCommand.Execute(null);
        Assert.Equal(("проезд_6_м", "3 Проезды"), (host.Saved[1].Template.Id, host.Saved[1].Folder));
        Assert.Contains("Проезды", vm.Status);
        Assert.Equal("Шаблон — Проезд 6 м", vm.Title);
    }

    [Fact]
    public void BusLaneBecomesWiderByDefault()
    {
        // Pick "dedicated bus lane" on a 3.5 m lane: the lane becomes 3.75 m; a wider lane keeps its width.
        var lane = new LaneViewModel(new Lane(3.5));
        lane.Usage = LaneUsage.BusDedicated;
        Assert.Equal(new Lane(3.75, LaneUsage.BusDedicated), lane.ToModel());
        var wide = new LaneViewModel(new Lane(4.0));
        wide.Usage = LaneUsage.BusDedicated;
        Assert.Equal(4.0, wide.Width);
    }
}
