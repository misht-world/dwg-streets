using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>Правки улицы: оси элементов на чертеже, смена шаблона.</summary>
public class StreetEditTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(100, 0)) });

    private static Path2 Line(double y) => new(new Segment[] { new LineSeg(new Vec2(0, y), new Vec2(100, y)) });

    [Fact]
    public void EditedAxisBecomesProfileAndBadAxisIsReported()
    {
        // Кромка 4 полос — 9 м от оси; тротуар L2 (ось 7 м от кромки) отодвинут на 18 м от оси.
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        var dot = new Path2(new Segment[] { new LineSeg(new Vec2(50, -20), new Vec2(50, -30)) });
        var warnings = new List<string>();
        var edited = ElementAxes.ApplyEdits(Straight, street, new Dictionary<string, Path2> { ["L2"] = Line(18), ["R2"] = dot }, warnings);

        Near.Equal(9, edited.Elements.Single(e => e.Id == "L2").Profile.Points[0].Offset);
        Assert.Same(street.Elements.Single(e => e.Id == "R2").Profile, edited.Elements.Single(e => e.Id == "R2").Profile);
        Assert.Contains(warnings, w => w.Contains("R2"));
        Near.Equal(18, ElementAxes.Build(Straight, edited, edited.Elements.Single(e => e.Id == "L2"))!.PointAt(50).Y);
    }

    [Fact]
    public void ReapplyKeepsEditedElementsAndTheirAxes()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        var jog = new OffsetProfile(new[] { new ProfilePoint(0, 7), new ProfilePoint(40, 9), new ProfilePoint(100, 9) }, true, true);
        street = street with
        {
            Elements = street.Elements.Select(e => e with
            {
                AxisHandle = "A" + e.Id,
                Profile = e.Id == "L2" ? jog : e.Profile,
            }).ToList(),
        };

        // 2 полосы: только тротуары; велодорожки уходят, тротуары сохраняют id и оси.
        var two = StreetTemplates.Reapply(street, SampleTemplates.TwoLane());
        Assert.Equal(new[] { "L2", "R2" }, two.Elements.Select(e => e.Id));
        Assert.Equal(new[] { "AL2", "AR2" }, two.Elements.Select(e => e.AxisHandle));
        Assert.Same(jog, two.Elements[0].Profile); // изменён пользователем — сохраняется
        Near.Equal(2 + 1.125, two.Elements[1].Profile.Points[0].Offset); // нетронутый — по новому шаблону
        Near.Equal(2.25, two.Elements[1].Width);

        // Обратно на 4 полосы: велодорожки — новые элементы со своими id и без осей.
        var four = StreetTemplates.Reapply(two, SampleTemplates.FourLane());
        Assert.Equal(new[] { "L1", "L2", "R1", "R2" }, four.Elements.Select(e => e.Id));
        Assert.Null(four.Elements[0].AxisHandle);
        Assert.Equal("AL2", four.Elements[1].AxisHandle);
        Assert.Same(jog, four.Elements[1].Profile);
        Near.Equal(7, four.Elements[3].Profile.Points[0].Offset);
    }

    [Fact]
    public void WithoutAndUnlinked()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        street = street with { Elements = street.Elements.Select(e => e with { AxisHandle = "A" }).ToList() };
        Assert.Equal(new[] { "L2", "R1" }, ElementAxes.Without(street, new HashSet<string> { "L1", "R2" }).Elements.Select(e => e.Id));
        Assert.All(ElementAxes.Unlinked(street).Elements, e => Assert.Null(e.AxisHandle));
    }
}
