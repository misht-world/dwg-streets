using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Model;
using SimpleRoad.UI.Palette;
using Xunit;

namespace SimpleRoad.UI.Tests;

public class CrossSectionViewModelTests
{
    /// <summary>Разрез шаблона библиотеки «Две полосы» (раздел «Местные») или улицы по нему.</summary>
    private static (CrossSectionViewModel Vm, FakeHost Host) Create(string? street = null, Action<Action>? defer = null, int template = 0)
    {
        var host = new FakeHost();
        return (new CrossSectionViewModel(host, host.Templates[template], host.LoadLibrary().Sections, "Местные", street, defer: defer), host);
    }

    [Fact]
    public void LibraryTemplateIsSavedNotApplied()
    {
        var (vm, host) = Create();
        Assert.Equal("two", vm.TemplateId);
        Assert.Equal(2, vm.Left.Count);
        Assert.False(vm.IsDirty);
        Assert.True(vm.IsTemplate);
        Assert.Equal("Местные", vm.Section!.Name);
        Assert.Equal("Две полосы", vm.Title);

        vm.Left[1].Width = 2.5;
        Assert.True(vm.IsDirty);
        Assert.Null(host.Applied);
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
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void StreetEditsGoToTheDrawingAtOnce()
    {
        var (vm, host) = Create("ул. Новая");
        Assert.True(vm.IsStreet);
        Assert.False(vm.IsDirty);
        Assert.Null(host.Applied);

        vm.Left[0].Lanes[0].Width = 3.75;
        Assert.Equal("ул. Новая", host.Applied!.Value.Name);
        Assert.Equal(3.75, host.Applied.Value.Template.Left[0].Lanes[0].Width);
        Assert.Equal(1, host.ApplyCount);

        // То же значение ещё раз — в чертёж ничего не уходит.
        vm.Left[0].Lanes[0].Width = 3.75;
        Assert.Equal(1, host.ApplyCount);
    }

    [Fact]
    public void OneActionIsOneCommand()
    {
        // Смена типа меняет и ширину, и полосы — в чертёж уходит одна команда, когда действие закончилось.
        var queue = new List<Action>();
        var (vm, host) = Create("ул. Новая", queue.Add);
        vm.Left[1].Type = ElementType.Carriageway;
        vm.Left[1].Lanes[0].Usage = LaneUsage.BusDedicated;
        Assert.Equal(0, host.ApplyCount);
        Assert.Single(queue);
        queue[0]();
        Assert.Equal(1, host.ApplyCount);
        Assert.Equal(new Lane(3.75, LaneUsage.BusDedicated), host.Applied!.Value.Template.Left[1].Lanes[0]);
    }

    [Fact]
    public void InvalidSectionIsNotApplied()
    {
        var (vm, host) = Create("ул. Новая");
        vm.Left[1].Width = 0;
        Assert.Null(host.Applied);
        Assert.StartsWith("Не применено:", vm.ErrorText);
        Assert.Contains("ширина", vm.ErrorText);

        vm.Left[1].Width = 1.5;
        Assert.Equal(1.5, host.Applied!.Value.Template.Left[1].Width);
        Assert.Equal(string.Empty, vm.ErrorText);
    }

    [Fact]
    public void ClickOnABandSelectsItsElement()
    {
        // «Четыре полосы»: слева снаружи → ось — тротуар, вело, газон, проезжая часть, разделительная; ось; справа так же.
        var (vm, _) = Create(template: 1);
        Assert.Equal(11, vm.Bands.Count);
        Assert.True(vm.Bands[5].IsAxis);
        Assert.False(vm.SelectBandCommand.CanExecute(vm.Bands[5]));

        vm.SelectBandCommand.Execute(vm.Bands[1]);
        Assert.Same(vm.Left[3], vm.Selected);
        Assert.Equal("Обе стороны", vm.SelectedSide);

        // Симметричный: отмечены обе полосы — слева и справа.
        Assert.Equal(new[] { 1, 9 }, vm.Bands.Select((b, i) => (b, i)).Where(x => x.b.IsSelected).Select(x => x.i));

        // Проезжая часть — полосы движения; слева от оси — справа налево.
        var carriageway = vm.Bands[3];
        Assert.True(carriageway.HasLanes);
        Assert.Equal(new[] { true, false }, carriageway.Lanes.Select(l => l.IsSpecial));
        Assert.Equal(new[] { false, true }, vm.Bands[7].Lanes.Select(l => l.IsSpecial));
        Assert.Equal(carriageway.Width, carriageway.Lanes.Sum(l => l.Width), 6);
    }

    [Fact]
    public void BandsFitTheWidthAndNarrowOnesStayClickable()
    {
        var (vm, _) = Create(template: 1);
        Assert.Equal(CrossSectionViewModel.BandsWidth, vm.Bands.Sum(b => b.Width), 6);

        vm.Selected = vm.Left[0];
        vm.AddElement(ElementType.Gap);
        vm.Left[1].Width = 0.1;
        Assert.Equal(CrossSectionViewModel.BandsWidth, vm.Bands.Sum(b => b.Width), 6);
        Assert.Equal(CrossSectionViewModel.MinBandWidth, vm.Bands.Where(b => !b.IsAxis).Min(b => b.Width), 6);

        Assert.Equal(new[] { 6, 47, 47 }, CrossSectionViewModel.Scale(new[] { 0.01, 1, 1 }, 100, 6).Select(w => (int)Math.Round(w)));
    }

    [Fact]
    public void AddRemoveMoveElements()
    {
        var (vm, host) = Create("ул. Новая");
        vm.Selected = vm.Left[0];
        vm.AddElement(ElementType.Green);
        Assert.Equal(ElementType.Green, vm.Left[1].Type);
        Assert.Same(vm.Left[1], vm.Selected);
        Assert.Equal(ElementType.Green, host.Applied!.Value.Template.Left[1].Type);

        vm.MoveInCommand.Execute(null);
        Assert.Equal(ElementType.Green, vm.Left[0].Type);
        Assert.Equal(ElementType.Green, host.Applied.Value.Template.Left[0].Type);
        Assert.False(vm.MoveInCommand.CanExecute(null));
        Assert.True(vm.MoveOutCommand.CanExecute(null));

        vm.RemoveSelected();
        Assert.Equal(2, vm.Left.Count);
        Assert.Equal(ElementType.Carriageway, vm.Left[0].Type);
        Assert.Same(vm.Left[0], vm.Selected);
        Assert.Equal(3, host.ApplyCount);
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
        Assert.Equal(2, vm.Bands.First(b => b.HasLanes).Lanes.Count);
        vm.RemoveLaneCommand.Execute(vm.Left[0].Lanes[1]);
        Assert.Single(vm.Left[0].Lanes);
        Assert.False(vm.RemoveLaneCommand.CanExecute(null));
    }

    [Fact]
    public void UnsymmetricCopiesLeftToRightAndBandsPickTheirSide()
    {
        var (vm, host) = Create("ул. Новая");
        vm.Symmetric = false;
        Assert.Equal(vm.Left.Count, vm.Right.Count);
        Assert.Equal(1, host.ApplyCount);

        // Щелчок по правому тротуару — правая сторона; правка — только справа.
        vm.SelectBand(vm.Bands.Last());
        Assert.Same(vm.Right[1], vm.Selected);
        Assert.Equal("Справа", vm.SelectedSide);
        Assert.Same(vm.Right, vm.Current);
        Assert.Equal(new[] { false, false, false, false, true }, vm.Bands.Select(b => b.IsSelected));
        vm.Right[1].Width = 4;
        var t = host.Applied!.Value.Template;
        Assert.Equal(2, t.On(Side.Left)[1].Width);
        Assert.Equal(4, t.On(Side.Right)[1].Width);

        // Снова симметричный — выбор переходит на то же место слева.
        vm.Symmetric = true;
        Assert.Equal(0, vm.SideIndex);
        Assert.Same(vm.Left[1], vm.Selected);
        Assert.True(host.Applied.Value.Template.Symmetric);
    }

    [Fact]
    public void ReloadKeepsTheSelectedPlace()
    {
        var (vm, host) = Create("ул. Новая", template: 1);
        vm.Symmetric = false;
        vm.Selected = vm.Right[3];
        var applied = host.ApplyCount;

        // Тот же поперечник (после применения) — ничего не перезагружается.
        var same = vm.Right[3];
        vm.Update(host.Applied!.Value.Template);
        Assert.Same(same, vm.Selected);

        // Другой (Undo) — разрез перезагружен, выбор на той же стороне и месте, в чертёж ничего не уходит.
        vm.Update(host.Templates[1]);
        Assert.True(vm.Symmetric);
        Assert.Same(vm.Left[3], vm.Selected);
        Assert.Equal(applied, host.ApplyCount);
    }

    [Fact]
    public void SaveOverwritesSaveAsNewMakesANewTemplate()
    {
        var saved = 0;
        var messages = new List<string>();
        var host = new FakeHost();
        var vm = new CrossSectionViewModel(host, host.Templates[0], host.LoadLibrary().Sections, "Местные", onSaved: () => saved++, report: messages.Add);
        vm.Left[1].Width = 2.5;
        Assert.True(vm.SaveTemplateCommand.CanExecute(null));
        vm.SaveTemplateCommand.Execute(null);
        Assert.Equal(("two", "2 Местные"), (host.Saved[0].Template.Id, host.Saved[0].Folder));
        Assert.Equal(1, saved);
        Assert.False(vm.IsDirty);

        // «Сохранить» с новым именем — тот же шаблон (тот же id), переименованный.
        vm.TemplateName = "Две полосы узкие";
        vm.SaveTemplateCommand.Execute(null);
        Assert.Equal(("two", "Две полосы узкие"), (host.Saved[1].Template.Id, host.Saved[1].Template.Name));

        // «Сохранить как новый» — новый шаблон в выбранном разделе, дальше правится он.
        vm.TemplateName = "Проезд 6 м";
        vm.Section = vm.Sections.Single(s => s.Name == "Проезды");
        vm.SaveAsNewCommand.Execute(null);
        Assert.Equal(("проезд_6_м", "Проезд 6 м", "3 Проезды"), (host.Saved[2].Template.Id, host.Saved[2].Template.Name, host.Saved[2].Folder));
        Assert.Contains("Новый шаблон", messages.Last());
        Assert.Equal("Проезд 6 м", vm.Title);
        Assert.Equal("проезд_6_м", vm.TemplateId);

        // Имя занято — «… (копия)».
        vm.TemplateName = "Четыре полосы";
        vm.SaveAsNewCommand.Execute(null);
        Assert.Equal("Четыре полосы (копия)", host.Saved[3].Template.Name);
        Assert.Equal("Четыре полосы (копия)", vm.TemplateName);
        Assert.NotEqual("four", host.Saved[3].Template.Id);
    }

    [Fact]
    public void ErrorsBlockSaving()
    {
        var (vm, _) = Create();
        vm.Left[1].Width = 0;
        Assert.False(vm.SaveTemplateCommand.CanExecute(null));
        Assert.DoesNotContain("Не применено", vm.ErrorText);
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
