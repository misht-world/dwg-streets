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

/// <summary>Посадочная площадка остановки: 4 м у кромки (за карманом), тротуар и велодорожка огибают.</summary>
public class PlatformTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    internal static ElementTemplate Platform() =>
        ElementTemplate.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "elements", "stop_platform.json")));

    private static Street Default() => StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());

    private static Slot Of(CrossSection cs, string id) => cs.Right.Concat(cs.Left).Single(s => s.Attr.ElementId == id);

    private static string Id(Street street, Side side, ElementType type) =>
        street.Elements.Single(e => e.Side == side && e.Type == type && !e.IsAttached).Id;

    [Fact]
    public void DefaultsFromUserAndSpec()
    {
        var t = Platform();
        Assert.Equal((AttachKind.Platform, 4.0, 20.0, NeighborMode.Wrap, 15.0), (t.Kind, t.Width, t.Length!.Value, t.Neighbors, t.BendLength));
    }

    [Fact]
    public void AtTheCurbBikeAndSidewalkGoAround()
    {
        var street = Default();
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        var bike = Id(street, Side.Right, ElementType.Bike);
        var sidewalk = Id(street, Side.Right, ElementType.Sidewalk);
        var before = CrossSection.Build(street, 200);
        var bikeInner = -Of(before, bike).InnerOffset.At(90) - edge; // 0,75 — газон

        var platform = Platform().Create(street, Side.Right, 200, 80);
        Assert.Equal((80.0, 100.0), (platform.Profile.Points[0].S, platform.Profile.Points[1].S));
        street = AttachedTests.With(street, platform);
        var cs = CrossSection.Build(street, 200);
        Assert.Empty(cs.Warnings);

        var slot = Of(cs, platform.Id);
        Assert.Equal(ElementType.Sidewalk, slot.Type);
        Near.Equal(-edge, slot.InnerOffset.At(90));
        Near.Equal(-(edge + 4), slot.OuterOffset.At(90));

        // Велодорожка вплотную за площадкой, тротуар — за ней; переходы по 15 м, вне их — на месте.
        var need = 4 - bikeInner;
        Near.Equal(-(edge + 4), Of(cs, bike).InnerOffset.At(90));
        Near.Equal(-(edge + (need / 2) + (bikeInner * Math.Sqrt(1 + Math.Pow(need / 15, 2)))), Of(cs, bike).InnerOffset.At(72.5)); // по нормали
        Near.Equal(-(edge + bikeInner), Of(cs, bike).InnerOffset.At(60));
        Near.Equal(-(edge + bikeInner), Of(cs, bike).InnerOffset.At(120));
        Near.Equal(Of(before, sidewalk).InnerOffset.At(90) - need, Of(cs, sidewalk).InnerOffset.At(90));

        // Торцы площадки закрыты поперечными линиями.
        var g = RoadGenerator.Generate(Straight, street);
        foreach (var x in new[] { 80.0, 100.0 })
        {
            Assert.Contains(g.Curves, c => System.Math.Abs(c.Path.Start.X - x) < 1e-6 && System.Math.Abs(c.Path.End.X - x) < 1e-6
                                           && System.Math.Abs(System.Math.Abs(c.Path.Start.Y - c.Path.End.Y) - 4) < 1e-6);
        }

        // Оси элементов на чертеже — тоже в обход.
        var axis = ElementAxes.Build(Straight, street, street.Elements.Single(e => e.Id == bike))!;
        Near.Equal(Of(cs, bike).InnerOffset.At(90) - 1.25, axis.PointAt(90).Y);
        Assert.Empty(RoadGenerator.Generate(Straight, street).Warnings);
    }

    [Fact]
    public void InAPocketItTakesTheStopAndNeighboursGoFurther()
    {
        var street = Default();
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        var bike = Id(street, Side.Right, ElementType.Bike);
        street = AttachedTests.With(street, AttachedTests.Pocket().Create(street, Side.Right, 200, 60)); // стоянка 80…100
        var platform = Platform().Create(street, Side.Right, 200, 92);
        Assert.Equal((80.0, 100.0), (platform.Profile.Points[0].S, platform.Profile.Points[1].S));
        street = AttachedTests.With(street, platform);

        var cs = CrossSection.Build(street, 200);
        Assert.Empty(cs.Warnings);
        Near.Equal(-(edge + 2.75), Of(cs, platform.Id).InnerOffset.At(90));
        Near.Equal(-(edge + 2.75 + 4), Of(cs, bike).InnerOffset.At(90));
        Assert.Empty(RoadGenerator.Generate(Straight, street).Warnings);
    }

    [Fact]
    public void LeftSideGoesAgainstTheAxisAndRoundTrips()
    {
        var street = Default();
        var platform = Platform().Create(street, Side.Left, 200, 150);
        Assert.Equal((130.0, 150.0), (platform.Profile.Points[0].S, platform.Profile.Points[1].S));
        street = AttachedTests.With(street, platform);

        var axis = ElementAxes.Build(Straight, street, platform)!;
        var again = ElementAxes.ProfileFrom(Straight, street, platform, axis);
        Assert.True(StreetTemplates.SameProfile(platform.Profile, again));

        var json = StreetSerializer.Deserialize(StreetSerializer.Serialize(street)).Elements.Single(e => e.Id == platform.Id);
        Assert.Equal((AttachKind.Platform, NeighborMode.Wrap, 15.0, ElementType.Sidewalk), (json.Attach!.Value, json.Neighbors, json.BendLength, json.Type));

        // Ширина 5 — велодорожка отходит дальше.
        var wider = ElementEdits.SetWidth(street, platform.Id, 5);
        Assert.Equal(5, ElementEdits.WidthOf(wider.Elements.Single(e => e.Id == platform.Id)));
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Left);
        Near.Equal(edge + 5, Of(CrossSection.Build(wider, 200), Id(street, Side.Left, ElementType.Bike)).InnerOffset.At(140));
    }

    [Fact]
    public void NoBendIfNeighboursAreAlreadyClear()
    {
        // Тротуар далеко за газоном 6 м: площадка 4 м помещается — ничего не сдвигается.
        var street = StreetTemplates.NewStreet("s", "", new RoadTemplate("t", "t", new[]
        {
            TemplateElement.Carriageway(new Lane(3.5)),
            TemplateElement.Of(ElementType.Green, 6),
            TemplateElement.Of(ElementType.Sidewalk, 3),
        }));
        street = AttachedTests.With(street, Platform().Create(street, Side.Right, 200, 80));
        Assert.True(Attached.Displacement(street, Side.Right, 200).IsZero);
        var cs = CrossSection.Build(street, 200);
        Assert.Empty(cs.Warnings);
        Near.Equal(2, cs.Right.Single(s => s.Type == ElementType.Green && s.Width.At(90) > 0).Width.At(90));
    }
}
