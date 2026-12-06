using System;
using System.Collections.Generic;
using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using DwgStreets.Core.Serialization;
using DwgStreets.Core.Tests.Debug;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

/// <summary>FILLET на оси элемента: радиус в вершине профиля, ось с дугой, план по дуге (SPEC v2 §3.1, этап 2).</summary>
public class FilletTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    internal static Path2 Curved() => new PiPolyline(
        new[] { new Vec2(0, 0), new Vec2(120, 0), new Vec2(200, 80), new Vec2(200, 160) },
        new double[] { 0, 90, 70, 0 }).ToPath();

    /// <summary>Улица, у элемента которой уступ наружу на <paramref name="delta"/> между s1 и s2 с радиусом в обоих изломах.</summary>
    internal static Street Jog(Street street, string id, double s1, double s2, double delta, double radius, double length = 200)
    {
        var e = street.Elements.Single(x => x.Id == id);
        var o = e.Profile.Points[0].Offset;
        var profile = new OffsetProfile(
            new[] { new ProfilePoint(0, o), new ProfilePoint(s1, o, radius), new ProfilePoint(s2, o + delta, radius), new ProfilePoint(length, o + delta) },
            true,
            true);
        return ElementAxes.WithProfile(street, id, profile);
    }

    private static Street FourLane() => StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());

    [Fact]
    public void UserFilletBecomesRadiusInProfile()
    {
        // Тротуар R2 (ось −16): уступ 2 м наружу на 60…80 м, оба излома — FILLET R 30.
        var street = FourLane();
        var sidewalk = street.Elements.Single(e => e.Id == "R2");
        var sharp = new Path2(new Segment[]
        {
            new LineSeg(new Vec2(0, -16), new Vec2(60, -16)),
            new LineSeg(new Vec2(60, -16), new Vec2(80, -18)),
            new LineSeg(new Vec2(80, -18), new Vec2(200, -18)),
        });
        var drawn = Fillets.Round(Fillets.Round(sharp, 1, 30)!, 3, 30)!;
        Assert.Equal(2, drawn.Segments.OfType<ArcSeg>().Count());

        var profile = ElementAxes.ProfileFrom(Straight, street, sidewalk, drawn);
        Assert.Equal(4, profile.Points.Count);
        Near.Equal(60, profile.Points[1].S, 1e-6);
        Near.Equal(80, profile.Points[2].S, 1e-6);
        Near.Equal(30, profile.Points[1].Radius, 1e-6);
        Near.Equal(30, profile.Points[2].Radius, 1e-6);
        Assert.Equal(0, profile.Points[0].Radius);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AxisWithArcsRoundTrips(bool curved)
    {
        var main = curved ? Curved() : Straight;
        var street = Jog(FourLane(), "R2", 20, 40, 2, 25, main.Length);
        var e = street.Elements.Single(x => x.Id == "R2");
        var axis = ElementAxes.Build(main, street, e)!;
        Assert.Equal(2, axis.Segments.OfType<ArcSeg>().Count(a => Math.Abs(a.Radius - 25) < 1e-6));

        var again = ElementAxes.ProfileFrom(main, street, e, axis);
        Assert.True(StreetTemplates.SameProfile(e.Profile, again), string.Join(" ", again.Points));

        // Остальные оси (без дуг, в т. ч. концентрические дуги кривой) не получают радиусов.
        var warnings = new List<string>();
        var all = ElementAxes.ApplyEdits(main, street, ElementAxes.BuildAll(main, street), warnings);
        Assert.Empty(warnings);
        Assert.All(all.Elements.Where(x => x.Id != "R2"), x => Assert.All(x.Profile.Points, p => Assert.Equal(0, p.Radius)));
    }

    [Fact]
    public void PlanFollowsTheArcAndBikeRuleStepsAside()
    {
        // Велодорожка: уступ 1,5 м с явным радиусом 6 (меньше правила R 10) — правило шаблона не вмешивается.
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var bike = street.Elements.Single(e => e.Side == Side.Right && e.Type == ElementType.Bike).Id;
        var sidewalk = street.Elements.Single(e => e.Side == Side.Right && e.Type == ElementType.Sidewalk).Id;
        street = Jog(Jog(street, sidewalk, 40, 60, 2.5, 25), bike, 100, 115, 1.5, 8);
        var g = RoadGenerator.Generate(Straight, street);
        Assert.Empty(g.Warnings);

        // Внешняя кромка тротуара в середине первой дуги не проходит через острый излом: она на дуге.
        var cs = CrossSection.Build(ElementAxes.Rounded(Straight, street, new List<string>()), 200);
        var outer = cs.Right.Single(s => s.Attr.ElementId == sidewalk).OuterOffset;
        Assert.True(Math.Abs(outer.At(40) - CrossSection.Build(street, 200).Right.Single(s => s.Attr.ElementId == sidewalk).OuterOffset.At(40)) > 0.01);
        Assert.True(outer.Points.Count() > 10); // выборки по дуге
    }

    [Fact]
    public void RadiusThatDoesNotFitWarnsAndStaysSharp()
    {
        var street = Jog(FourLane(), "R2", 60, 70, 2, 500);
        var e = street.Elements.Single(x => x.Id == "R2");
        var warnings = new List<string>();
        var axis = ElementAxes.Build(Straight, street, e, warnings)!;
        Assert.Empty(axis.Segments.OfType<ArcSeg>());
        Assert.Contains(warnings, w => w.Contains("не помещается"));
        Assert.Contains(RoadGenerator.Generate(Straight, street).Warnings, w => w.Contains("Радиус 500"));
    }

    [Fact]
    public void RadiusIsSavedInDrawing()
    {
        var street = Jog(FourLane(), "R2", 60, 80, 2, 30);
        var json = StreetSerializer.Serialize(street);
        Assert.Contains("\"r\"", json);
        var again = StreetSerializer.Deserialize(json);
        Assert.Equal(30, again.Elements.Single(x => x.Id == "R2").Profile.Points[1].Radius);
        Assert.DoesNotContain("\"r\"", StreetSerializer.Serialize(FourLane()));
    }

    [Fact]
    public void InnerEdgeAxisOfAttachedIgnoresRadius()
    {
        var street = FourLane();
        var lane = AttachedTests.ExtraLane().Create(street, Side.Right, 200, 50, 150) with { Justification = Justification.Left };
        lane = lane with { Profile = new OffsetProfile(lane.Profile.Points.Select(p => p with { Radius = 20 }), false, false) };
        street = AttachedTests.With(street, lane);
        Assert.Empty(ElementAxes.Build(Straight, street, lane)!.Segments.OfType<ArcSeg>());
        Assert.Empty(RoadGenerator.Generate(Straight, street).Warnings);
    }
}
