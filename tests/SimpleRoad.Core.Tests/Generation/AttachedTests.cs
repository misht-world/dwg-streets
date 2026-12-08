using System;
using System.IO;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>Доп. полосы и карманы (этап 2): ширина по профилю, сдвиг соседей, газон, оси.</summary>
public class AttachedTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    internal static ElementTemplate ExtraLane() => Shipped("extra_lane.json");

    internal static ElementTemplate Pocket() => Shipped("pocket.json");

    private static ElementTemplate Shipped(string file) =>
        ElementTemplate.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "elements", file)));

    internal static Street With(Street street, StreetElement e) => street with { Elements = street.Elements.Append(e).ToList() };

    /// <summary>Y оси в точке с абсциссой <paramref name="x"/> (основная ось — по X).</summary>
    private static double YAt(Path2 axis, double x) => axis.PointAt(axis.ClosestParameter(new Vec2(x, axis.PointAt(0).Y))).Y;

    private static Slot Of(CrossSection cs, Side side, string id) => cs.On(side).Single(s => s.Attr.ElementId == id);

    [Fact]
    public void ShippedDefaultsAreFromSpec()
    {
        var lane = ExtraLane();
        Assert.Equal((AttachKind.ExtraLane, 3.5, 30.0, NeighborMode.Displace), (lane.Kind, lane.Width, lane.TaperIn, lane.Neighbors));
        var pocket = Pocket();
        Assert.Equal((2.75, 20.0, 20.0, 10.0, NeighborMode.FillGreen), (pocket.Width, pocket.TaperIn, pocket.Length!.Value, pocket.TaperOut, pocket.Neighbors));
        var errors = new System.Collections.Generic.List<string>();
        Assert.Equal(11, ElementTemplate.Load(errors, Path.Combine(Snapshot.RepoRoot(), "data", "elements")).Count);
        Assert.Empty(errors);
    }

    [Fact]
    public void ExtraLaneDisplacesOuterElements()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        var lane = ExtraLane().Create(street, Side.Right, 200, 50, 150);
        Assert.Equal("R3", lane.Id);
        street = With(street, lane);
        var cs = CrossSection.Build(street, 200);
        Assert.Empty(cs.Warnings);

        var slot = Of(cs, Side.Right, "R3");
        Assert.Equal(ElementType.Carriageway, slot.Type);
        Assert.Equal(cs.Right.First(s => s.Type == ElementType.Carriageway).Group, slot.Group); // та же проезжая часть
        Near.Equal(3.5, slot.Width.At(100));
        Near.Equal(1.75, slot.Width.At(65));
        Near.Equal(0, slot.Width.At(20));

        // Тротуар R2 сдвинут на ширину полосы, газон и велодорожка — тоже.
        var sidewalk = Of(cs, Side.Right, "R2");
        Near.Equal(-(14.5 + 3.5), sidewalk.InnerOffset.At(100));
        Near.Equal(-(9 + 1.75 + (5.5 * Math.Sqrt(1 + Math.Pow(3.5 / 30, 2)))), sidewalk.InnerOffset.At(65)); // на отгоне — по нормали
        Near.Equal(-14.5, sidewalk.InnerOffset.At(20));
        Near.Equal(-(9 + 3.5), cs.Right.Single(s => s.Type == ElementType.Green && s.Width.At(100) > 0).InnerOffset.At(100));

        // Ось тротуара на чертеже — тоже сдвинута.
        Near.Equal(-(16 + 3.5), ElementAxes.Build(Straight, street, street.Elements.Single(e => e.Id == "R2"))!.PointAt(100).Y);
    }

    [Fact]
    public void PocketEatsGreenAndSidewalkStays()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane()); // газон 3 м
        var pocket = Pocket().Create(street, Side.Right, 200, 50);
        Assert.Equal((50.0, 100.0), (pocket.Profile.Points[0].S, pocket.Profile.Points[3].S));
        street = With(street, pocket);
        var cs = CrossSection.Build(street, 200);
        Assert.Contains("Велодорожка R1 ближе 0.75", Assert.Single(cs.Warnings).Message); // газона осталось 0,25 м
        Near.Equal(-14.5, Of(cs, Side.Right, "R2").InnerOffset.At(80));
        var green = cs.Right.Single(s => s.Type == ElementType.Green && s.Width.At(80) > 0);
        Near.Equal(3 - 2.75, green.Width.At(80));
        Near.Equal(3, cs.Right.Single(s => s.Type == ElementType.Green && s.Width.At(150) > 0).Width.At(150));
    }

    [Fact]
    public void PocketWiderThanGreenWarns()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.TwoLane()); // газон 2 м
        street = With(street, Pocket().Create(street, Side.Right, 200, 50));
        Assert.Contains(CrossSection.Build(street, 200).Warnings, w => w.Contains("заходит на проезжую часть"));
    }

    [Fact]
    public void LeftPocketRunsAgainstAxisAndLaneToTheEndHasNoReturn()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.TwoLane());
        var pocket = Pocket().Create(street, Side.Left, 200, 150);
        Assert.Equal(new[] { 100.0, 110, 130, 150 }, pocket.Profile.Points.Select(p => p.S));
        Assert.Equal(0, pocket.Profile.Points[3].Offset);

        var lane = ExtraLane().Create(street, Side.Right, 200, 120, 199.5);
        Assert.True(lane.Profile.ToEnd);
        Assert.Equal(3.5, lane.Profile.On(260)!.Offset.At(255)); // ось удлинилась — полоса до конца
        Assert.Throws<GeometryException>(() => ExtraLane().Create(street, Side.Right, 200, 100, 140));
        Assert.Throws<GeometryException>(() => Pocket().Create(street, Side.Right, 200, 170));
    }

    [Theory]
    [InlineData(Justification.Center)]
    [InlineData(Justification.Right)] // справа по ходу — внешняя кромка
    public void AxisRoundTripsWithJustification(Justification justification)
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        var lane = ExtraLane().Create(street, Side.Right, 200, 50, 150) with { Justification = justification };
        street = With(street, lane);
        var axis = ElementAxes.Build(Straight, street, lane)!;
        Near.Equal(-(9 + (3.5 * lane.OutwardFraction)), YAt(axis, 100));
        var again = ElementAxes.ProfileFrom(Straight, street, lane, axis);
        Assert.Equal(lane.Profile.Points.Count, again.Points.Count);
        for (var i = 0; i < 4; i++)
        {
            Near.Equal(lane.Profile.Points[i].S, again.Points[i].S, 1e-6);
            Near.Equal(lane.Profile.Points[i].Offset, again.Points[i].Offset, 1e-6);
        }
    }

    [Fact]
    public void InnerAxisMovesEndsKeepingTapers()
    {
        // Ось по внутренней кромке лежит на кромке проезжей части; конец передвинули привязкой на 10 м раньше.
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        var lane = ExtraLane().Create(street, Side.Right, 200, 50, 150) with { Justification = Justification.Left };
        Assert.Equal(0, lane.OutwardFraction);
        street = With(street, lane);
        var axis = ElementAxes.Build(Straight, street, lane)!;
        Near.Equal(-9, YAt(axis, 100));
        var moved = new Path2(new Segment[] { new LineSeg(new Vec2(40, -9), new Vec2(150, -9)) });
        var again = ElementAxes.ProfileFrom(Straight, street, lane, moved);
        Assert.Equal(new[] { 40.0, 70, 120, 150 }, again.Points.Select(p => System.Math.Round(p.S, 6)));
        Assert.Equal(new[] { 0.0, 3.5, 3.5, 0 }, again.Points.Select(p => p.Offset));
    }

    [Fact]
    public void ReapplyAndSerializationKeepAttached()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        street = With(street, Pocket().Create(street, Side.Right, 200, 50));
        var two = StreetTemplates.Reapply(street, SampleTemplates.TwoLane());
        Assert.Contains(two.Elements, e => e.Attach == AttachKind.Pocket && e.Id == "R3");

        var again = StreetSerializer.Deserialize(StreetSerializer.Serialize(two));
        var pocket = again.Elements.Single(e => e.IsAttached);
        Assert.Equal((AttachKind.Pocket, NeighborMode.FillGreen), (pocket.Attach!.Value, pocket.Neighbors));
        Assert.Null(again.Elements.First().Attach);
    }

    [Fact]
    public void BikeCenterLineIsCentredAndTooCloseWarning()
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var cs = CrossSection.Build(street, 200);
        Assert.Empty(cs.Warnings);

        // Осевая разметка — посередине 2,5 м (1,25 + 1,25), там же ось элемента.
        var g = RoadGenerator.Generate(new Path2(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) }), street);
        var bike = cs.Right.Single(s => s.Type == ElementType.Bike);
        var middle = (bike.InnerOffset.At(100) + bike.OuterOffset.At(100)) / 2;
        Assert.Contains(g.Curves, c => c.Role == RoadGenerator.Roles.BikeCenter && Math.Abs(c.Path.PointAt(c.Path.ClosestParameter(new Vec2(100, middle))).Y - middle) < 1e-6);
        var axis = ElementAxes.Build(Straight, street, street.Elements.Single(e => e.Type == ElementType.Bike && e.Side == Side.Right))!;
        Near.Equal(middle, axis.PointAt(axis.ClosestParameter(new Vec2(100, middle))).Y);

        // Ось велодорожки подвинули к проезжей части: отступ 0,3 м.
        var moved = street with { Elements = street.Elements.Select(e => e.Type == ElementType.Bike ? e with { Profile = OffsetProfile.Constant(0.3 + 1.25) } : e).ToList() };
        Assert.Contains(CrossSection.Build(moved, 200).Warnings, w => w.Contains("Велодорожка") && w.Contains("0.75"));
    }

    // ---------------- аудит этапа 2: устойчивость ----------------

    private static Path2 Curved() => new PiPolyline(
        new[] { new Vec2(0, 0), new Vec2(120, 0), new Vec2(200, 80), new Vec2(200, 160) },
        new double[] { 0, 90, 70, 0 }).ToPath();

    [Theory]
    [InlineData(Justification.Center)]
    [InlineData(Justification.Left)]
    [InlineData(Justification.Right)]
    public void UntouchedAxesOnCurveGiveSameProfiles(Justification justification)
    {
        // Доп. полоса и карман друг за другом справа, на кривой; все оси «перерисованы» без изменений.
        var main = Curved();
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        street = With(street, ExtraLane().Create(street, Side.Right, main.Length, 40, 180) with { Justification = justification });
        street = With(street, Pocket().Create(street, Side.Right, main.Length, 90) with { Justification = justification });
        street = With(street, Pocket().Create(street, Side.Left, main.Length, 150));
        var drawn = ElementAxes.BuildAll(main, street);
        var warnings = new System.Collections.Generic.List<Issue>();
        var again = ElementAxes.ApplyEdits(main, street, drawn, warnings);
        Assert.Empty(warnings);
        foreach (var e in street.Elements)
        {
            var a = again.Elements.Single(x => x.Id == e.Id).Profile;
            Assert.True(StreetTemplates.SameProfile(e.Profile, a), $"{e.Id}: профиль изменился: {Dump(e.Profile)} → {Dump(a)}");
        }
    }

    private static string Dump(OffsetProfile p) =>
        string.Join(" ", p.Points.Select(x => FormattableString.Invariant($"({x.S:0.######},{x.Offset:0.######})"))) + $" {p.FromStart}/{p.ToEnd}";

    [Fact]
    public void StackedPocketSitsOnExtraLane()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        street = With(street, ExtraLane().Create(street, Side.Right, 200, 20, 180));
        street = With(street, Pocket().Create(street, Side.Right, 200, 80));
        var cs = CrossSection.Build(street, 200);
        var pocket = Of(cs, Side.Right, "R4");
        Near.Equal(-(9 + 3.5), pocket.InnerOffset.At(110));
        Near.Equal(-(9 + 3.5 + 2.75), pocket.OuterOffset.At(110));

        // Карман «газоном» поверх полосы «сдвигать»: тротуар сдвинут только полосой.
        Near.Equal(-(14.5 + 3.5), Of(cs, Side.Right, "R2").InnerOffset.At(110));
        Near.Equal(-(9 + 3.5 + 1.375), ElementAxes.Build(Straight, street, street.Elements.Single(e => e.Id == "R4"))!.PointAt(30 + 10).Y, 1e-6);
    }

    [Fact]
    public void LaneWithoutTapersInTheMiddleIsDrawn()
    {
        // Пользователь утащил вершины отгонов: полоса начинается и кончается уступом.
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        var lane = ExtraLane().Create(street, Side.Right, 200, 50, 150) with
        {
            Profile = new OffsetProfile(new[] { new ProfilePoint(50, 3.5), new ProfilePoint(150, 3.5) }, false, false),
        };
        street = With(street, lane);
        var g = RoadGenerator.Generate(Straight, street);
        Assert.Contains(g.Curves, c => c.Role == RoadGenerator.Roles.Edge && System.Math.Abs(c.Path.PointAt(c.Path.Length / 2).Y + 12.5) < 1e-6);
        Assert.All(g.Warnings, w => Assert.Contains("Велодорожка: излом", w.Message)); // уступ велодорожки не скруглить — честно
    }

    [Fact]
    public void DividerOnlyWhereTheLaneIs()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        street = With(street, ExtraLane().Create(street, Side.Right, 200, 20, 199.5));
        var g = RoadGenerator.Generate(Straight, street);
        var dividers = g.Curves.Where(c => c.Role == RoadGenerator.Roles.LaneDivider && c.Path.Bounds.MaxY < -6).ToList();
        var d = Assert.Single(dividers);
        Assert.True(System.Math.Min(d.Path.Start.X, d.Path.End.X) >= 20 - 1e-6, $"разметка с {System.Math.Min(d.Path.Start.X, d.Path.End.X):0.##} м");
    }
}
