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

/// <summary>
/// Островная платформа трамвая (пользователь, 2026-12-07: «островная, с отгибом»; размеры — как у площадки остановки):
/// 4 × 20 м между полотном и проезжей частью, проезжая часть и всё снаружи отгибаются на 4 м с переходами по 15 м.
/// </summary>
public class TramPlatformTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    internal static ElementTemplate Platform() =>
        ElementTemplate.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "elements", "tram_platform.json")));

    /// <summary>Улица с трамваем по центру; платформа справа от щелчка у полотна в 50 м (по ходу — до 70 м).</summary>
    internal static (Street Street, StreetElement Platform) WithPlatform(RoadTemplate? template = null, double s = 50)
    {
        var street = StreetTemplates.NewStreet("s", "", template ?? TramTests.TramTemplate());
        return ElementEdits.Add(Straight, street, Platform(), new Vec2(s, -3));
    }

    private static Slot SlotOf(CrossSection cs, ElementType type, double s) =>
        cs.Right.First(x => x.Type == type && x.Width.At(s) > Tolerance.Eps);

    [Fact]
    public void PlatformSitsBetweenBedAndCarriagewayWhichBendsOut()
    {
        var (street, platform) = WithPlatform();
        Assert.Equal(AttachKind.TramPlatform, platform.Attach);
        Assert.Equal(Side.Right, platform.Side);
        var cs = CrossSection.Build(street, Straight.Length);
        Assert.Empty(cs.Warnings);

        // На платформе: полотно 0…3,75, платформа 3,75…7,75, проезжая часть с 7,75; тротуар — на 4 м дальше, чем за отгибом.
        var p = SlotOf(cs, ElementType.Sidewalk, 60);
        Assert.Equal(platform.Id, p.Attr.ElementId);
        Near.Equal(-3.75, p.InnerOffset.At(60), 1e-9);
        Near.Equal(-7.75, p.OuterOffset.At(60), 1e-9);
        var lanes = cs.Right.Where(x => x.Type == ElementType.Carriageway).ToList();
        Near.Equal(-7.75, lanes[0].InnerOffset.At(60), 1e-9);
        Near.Equal(-3.75, lanes[0].InnerOffset.At(20), 1e-9);

        // Отгиб: в середине перехода (42,5 м) — 2 м, клин — разделительная.
        Near.Equal(-5.75, lanes[0].InnerOffset.At(42.5), 1e-9);
        Near.Equal(2, SlotOf(cs, ElementType.Median, 42.5).Width.At(42.5), 1e-9);
        Near.Equal(2, SlotOf(cs, ElementType.Median, 77.5).Width.At(77.5), 1e-9);

        var sidewalk = cs.Right.Last(x => x.Type == ElementType.Sidewalk);
        Near.Equal(4, Math.Abs(sidewalk.OuterOffset.At(60)) - Math.Abs(sidewalk.OuterOffset.At(20)), 1e-9);
        Near.Equal(0, Math.Abs(sidewalk.OuterOffset.At(100)) - Math.Abs(sidewalk.OuterOffset.At(20)), 1e-9);

        // Левая сторона не тронута.
        Assert.DoesNotContain(cs.Left, x => x.Attr.ElementId == platform.Id);
    }

    [Fact]
    public void AxesFollowTheBendAndProjectBack()
    {
        var (street, platform) = WithPlatform();

        // Ось платформы — по её середине (5,75 м от оси улицы), отрезок 50…70 м.
        var axis = ElementAxes.Build(Straight, street, platform)!;
        Near.Equal(new Vec2(50, -5.75), axis.Start, 1e-9);
        Near.Equal(new Vec2(70, -5.75), axis.End, 1e-9);
        Assert.Equal(platform.Profile.Points, ElementAxes.ProfileFrom(Straight, street, platform, axis).Points);

        // Ось тротуара огибает платформу вместе с проезжей частью и проецируется обратно в тот же профиль.
        var sidewalk = street.Elements.Single(e => e.Side == Side.Right && e.Type == ElementType.Sidewalk && !e.IsAttached);
        var path = ElementAxes.Build(Straight, street, sidewalk)!;
        Near.Equal(4, OffsetProfile.Project(Straight, path.PointAt(path.ClosestParameter(new Vec2(20, -20)))).Offset - OffsetProfile.Project(Straight, path.PointAt(path.ClosestParameter(new Vec2(60, -20)))).Offset, 1e-6);
        var back = ElementAxes.ProfileFrom(Straight, street, sidewalk, path);
        Assert.All(new[] { 20.0, 42.5, 60, 150 }, s => Near.Equal(sidewalk.Profile.On(200)!.Offset.At(s), back.On(200)!.Offset.At(s), 1e-3));
    }

    [Fact]
    public void PlanIsBuiltAndSavedWithoutWarnings()
    {
        var (street, platform) = WithPlatform();
        var g = RoadGenerator.Generate(Straight, street);
        Assert.Empty(g.Warnings);
        var json = StreetSerializer.Serialize(street);
        var saved = StreetSerializer.Deserialize(json).Elements.Single(e => e.Id == platform.Id);
        Assert.Equal((AttachKind.TramPlatform, 15.0), (saved.Attach!.Value, saved.BendLength));
        Assert.Equal(platform.Profile.Points, saved.Profile.Points);
        Assert.Equal(json, StreetSerializer.Serialize(StreetSerializer.Deserialize(json)));
    }

    [Fact]
    public void WithoutTramBedThePlatformIsNotBuilt()
    {
        var (street, _) = WithPlatform(StreetSnapshotTests.DefaultTemplate());
        Assert.Contains(CrossSection.Build(street, Straight.Length).Warnings, w => w.Contains("нет трамвайного полотна"));
    }

    [Fact]
    public void PlatformWithBendsMustFitTheStreet()
    {
        // Начало в 10 м: отгиб до платформы (15 м) выходит за начало улицы.
        Assert.Throws<GeometryException>(() => WithPlatform(s: 10));
    }
}
