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
/// 4 × 20 м между полотном и проезжей частью, проезжая часть и всё снаружи отгибаются на 4 м. Отгиб — без изломов:
/// обратная кривая, радиус кромок проезжей части не меньше минимального радиуса шаблона (не задан — 40 м), ширины
/// элементов поперёк — те же (пользователь, 2026-12-07).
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

        // Отгиб — обратная кривая без прямой: у платформы кромка R 40 (центр внутри), у прямой — R 47 (центр снаружи):
        // наружная кромка проезжей части (на 7 м дальше) — R 40. Переход 87·sin(arccos(1 − 4/87)) = 26,08 м (больше 15).
        var l = 87 * Math.Sqrt(1 - Math.Pow(1 - (4.0 / 87), 2));
        Near.Equal(l, Attached.IslandTransition(street, Side.Right, 4, 15), 1e-9);
        var start = 50 - l;
        Near.Equal(-3.75, lanes[0].InnerOffset.At(start - 0.5), 1e-9);
        // Дуги — хордами с шагом аппроксимации 0,5 м: отклонение от дуги R 40 — до 1 мм.
        Near.Equal(-(3.75 + 4 - (40 - Math.Sqrt((40 * 40) - 25))), lanes[0].InnerOffset.At(45), 1e-3);
        Near.Equal(4 - (40 - Math.Sqrt((40 * 40) - 25)), SlotOf(cs, ElementType.Median, 45).Width.At(45), 1e-3);
        Near.Equal(-(3.75 + 47 - Math.Sqrt((40 * 40) - 100)), lanes[1].OuterOffset.At(start + 10), 2e-3);

        // Ширина полосы поперёк — та же: на самом крутом месте расстояние от кромки до другой кромки полосы — 3,5.
        var alpha = Math.Acos(1 - (4.0 / 87));
        var steep = start + (47 * Math.Sin(alpha));
        var near = Enumerable.Range(0, 4001).Select(i => steep - 10 + (i * 0.005))
            .Min(x => new Vec2(x, lanes[0].OuterOffset.At(x)).DistanceTo(new Vec2(steep, lanes[0].InnerOffset.At(steep))));
        Near.Equal(3.5, near, 2e-3);
        Near.Equal(3.5, lanes[0].Width.At(steep), 1e-9);

        // После платформы — так же, зеркально.
        Near.Equal(-(3.75 + 4 - (40 - Math.Sqrt((40 * 40) - 25))), lanes[0].InnerOffset.At(75), 1e-3);
        Near.Equal(-3.75, lanes[0].InnerOffset.At(70 + l + 0.5), 1e-9);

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
    public void PaletteKnowsWhereThePlatformFits()
    {
        // Палитра приглушает плитку на улице без трамвайного полотна у оси (docs/palette-plan.md, П2).
        Assert.Null(Platform().CannotAddReason(StreetTemplates.NewStreet("s", "", TramTests.TramTemplate())));
        Assert.Contains("трамвайного полотна", Platform().CannotAddReason(StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate())));

        // Поперечным элементам проезжая часть не нужна; элементам у кромки — нужна.
        var path = StreetTemplates.NewStreet("s", "", new RoadTemplate("p", "Тротуар", new[] { TemplateElement.Of(ElementType.Sidewalk, 3) }));
        var cross = ElementTemplate.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "elements", "cross_sidewalk.json")));
        var lane = ElementTemplate.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "elements", "extra_lane.json")));
        Assert.Null(cross.CannotAddReason(path));
        Assert.Contains("нет проезжей части", lane.CannotAddReason(path));
    }

    [Fact]
    public void PlatformWithBendsMustFitTheStreet()
    {
        // Начало в 20 м: отгиб до платформы (26 м) выходит за начало улицы.
        Assert.Throws<GeometryException>(() => WithPlatform(s: 20));
    }

    [Fact]
    public void OnABoulevardThePlatformTakesTheLawn()
    {
        // Газон 6 м у полотна (пользователь, 2026-12-07: «брать место из газона»): платформа 4 м встаёт в него, газона
        // остаётся 2 м, проезжая часть прямая; отгибов нет — платформа помещается и у самого начала улицы.
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.TramBoulevard());
        Near.Equal(0, Attached.IslandBendWidth(street.Template, Side.Right, 4), 1e-9);
        (street, _) = ElementEdits.Add(Straight, street, Platform(), new Vec2(5, -3));
        var cs = CrossSection.Build(street, Straight.Length);
        Assert.Empty(cs.Warnings);
        var lanes = cs.Right.Where(x => x.Type == ElementType.Carriageway).ToList();
        Assert.All(new[] { 1.0, 15, 50, 199 }, s => Near.Equal(-9.75, lanes[0].InnerOffset.At(s), 1e-9));
        var lawn = cs.Right.First(x => x.Type == ElementType.Green);
        Near.Equal(2, lawn.Width.At(15), 1e-9);
        Near.Equal(-7.75, lawn.InnerOffset.At(15), 1e-9);
        Near.Equal(6, lawn.Width.At(50), 1e-9);
        Assert.DoesNotContain(cs.Right, x => x.Type == ElementType.Median && !x.Width.IsZero);
        Assert.Empty(RoadGenerator.Generate(Straight, street).Warnings);
    }

    [Fact]
    public void NarrowLawnKeepsItsMinimumAndTheRestBends()
    {
        // Газон 2 м: платформа берёт 1,25 м (газона остаётся 0,75), проезжая часть отгибается на 2,75 м.
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.TramBoulevard(2));
        Near.Equal(2.75, Attached.IslandBendWidth(street.Template, Side.Right, 4), 1e-9);
        (street, _) = ElementEdits.Add(Straight, street, Platform(), new Vec2(50, -3));
        var cs = CrossSection.Build(street, Straight.Length);
        Assert.Empty(cs.Warnings);
        var lanes = cs.Right.Where(x => x.Type == ElementType.Carriageway).ToList();
        var lawn = cs.Right.First(x => x.Type == ElementType.Green);
        Near.Equal(-(3.75 + 2 + 2.75), lanes[0].InnerOffset.At(60), 1e-9);
        Near.Equal(0.75, lawn.Width.At(60), 1e-9);
        Near.Equal(-5.75, lanes[0].InnerOffset.At(10), 1e-9);

        // Переход — по отгибу 2,75 м: радиусы те же (R 40 у кромок проезжей части), переход короче.
        var l = Attached.IslandTransition(street, Side.Right, 2.75, 15);
        Near.Equal(87 * Math.Sqrt(1 - Math.Pow(1 - (2.75 / 87), 2)), l, 1e-9);
        Near.Equal(-5.75, lanes[0].InnerOffset.At(50 - l - 0.5), 1e-9);
        Near.Equal(2, lawn.Width.At(50 - l - 0.5), 1e-9);
        Assert.Empty(RoadGenerator.Generate(Straight, street).Warnings);
    }

    [Fact]
    public void BendRadiusComesFromTheTemplate()
    {
        // Минимальный радиус шаблона 100 м — переход длиннее: 207·sin(arccos(1 − 4/207)).
        var template = TramTests.TramTemplate() with { MinAxisRadius = 100 };
        var street = StreetTemplates.NewStreet("s", "", template);
        Near.Equal(207 * Math.Sqrt(1 - Math.Pow(1 - (4.0 / 207), 2)), Attached.IslandTransition(street, Side.Right, 4, 15), 1e-9);

        // Длина перехода больше нужной — между дугами прямая, отгиб всё равно ровно на ширину.
        var (y, xs) = Attached.ReverseCurve(47, 40, 4, 40);
        Near.Equal(0, y(0), 1e-9);
        Near.Equal(4, y(40), 1e-9);
        Assert.Equal(40, xs[xs.Count - 1]);
    }
}
