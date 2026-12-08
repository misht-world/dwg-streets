using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.UI.Palette;
using Xunit;

namespace SimpleRoad.UI.Tests;

/// <summary>Раздел «Проверки» палитры: проблемы выбранной улицы, щелчок — место на чертеже.</summary>
public class IssuesSectionTests
{
    private static (PaletteViewModel Vm, FakeHost Host, Street Street) Load()
    {
        var host = new FakeHost();
        var vm = new PaletteViewModel(host);
        return (vm, host, StreetTemplates.NewStreet("s", "ул. Новая", host.Templates[1]));
    }

    [Fact]
    public void NotCheckedYet()
    {
        var (vm, _, street) = Load();
        vm.LoadRoad("Ось", street);
        Assert.False(vm.HasIssues);
        Assert.Contains("SR_CHECK", vm.IssuesInfo);
    }

    [Fact]
    public void NoIssues()
    {
        var (vm, _, street) = Load();
        vm.LoadRoad("Ось", street, issues: new Issue[0]);
        Assert.False(vm.HasIssues);
        Assert.Contains("замечаний нет", vm.IssuesInfo);
    }

    [Fact]
    public void WarningsFirstAndClickShowsThePlace()
    {
        var (vm, host, street) = Load();
        vm.LoadRoad("Ось", street, issues: new[]
        {
            Issue.Near("Велодорожка обрывается", new Vec2(48, 9), IssueLevel.Info),
            Issue.Near("Радиус не вписывается", new Vec2(60, 7)),
        });

        Assert.True(vm.HasIssues);
        Assert.Equal(new[] { "!", "i" }, vm.Issues.Select(i => i.Mark));
        Assert.Contains("предупреждений: 1, сведений: 1", vm.IssuesInfo);

        vm.ShowIssueCommand.Execute(vm.Issues[1]);
        Assert.Equal(new Vec2(48, 9), Assert.Single(host.Shown));
    }

    [Fact]
    public void IssueWithoutPlaceIsNotClickable()
    {
        var (vm, _, street) = Load();
        vm.LoadRoad("Ось", street, issues: new Issue[] { "без места" });
        Assert.False(vm.ShowIssueCommand.CanExecute(vm.Issues[0]));
    }
}
