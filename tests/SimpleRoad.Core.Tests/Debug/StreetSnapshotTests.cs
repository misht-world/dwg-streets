using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.Core.Tests.Generation;
using Xunit;

namespace SimpleRoad.Core.Tests.Debug;

/// <summary>SVG-снапшоты улиц SPEC v2: элементы на своих осях (пунктир) и газоны в промежутках.</summary>
public class StreetSnapshotTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    private static Path2 Curved() => new PiPolyline(
        new[] { new Vec2(0, 0), new Vec2(120, 0), new Vec2(200, 80), new Vec2(200, 160) },
        new double[] { 0, 90, 70, 0 }).ToPath();

    internal static RoadTemplate DefaultTemplate() =>
        TemplateLibrary.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "templates", "2 Магистральные улицы районного значения", "street_2x2_bike.json")));

    /// <summary>Пользователь сдвинул ось тротуара справа: с 60 м отгон 20 м на 2 м наружу, дальше параллельно.</summary>
    private static Street JoggedSidewalk(Path2 main)
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        var sidewalk = street.Elements.Single(e => e.Id == "R2");
        var axis = ElementAxes.Build(main, street, sidewalk)!;
        var o = axis.Start.Y; // −16
        var drawn = new Path2(new Segment[]
        {
            new LineSeg(new Vec2(0, o), new Vec2(60, o)),
            new LineSeg(new Vec2(60, o), new Vec2(80, o - 2)),
            new LineSeg(new Vec2(80, o - 2), new Vec2(200, o - 2)),
        });
        return ElementAxes.WithProfile(street, "R2", ElementAxes.ProfileFrom(main, street, sidewalk, drawn));
    }

    [Fact]
    public void DefaultStreet()
    {
        var street = StreetTemplates.NewStreet("s", "", DefaultTemplate());
        Snapshot.Match("street_default", RoadSnapshotTests.Render("Улица по умолчанию (SR_STREET): 2+2, велодорожка 2,5 в 0,75 м от кромки, тротуар 3", Curved(), street, elementAxes: true));
    }

    [Fact]
    public void SidewalkMovedByItsAxis()
    {
        var street = JoggedSidewalk(Straight);
        Assert.Equal(4, street.Elements.Single(e => e.Id == "R2").Profile.Points.Count);
        Snapshot.Match("street_sidewalk_jog", RoadSnapshotTests.Render("Тротуар справа сдвинут своей осью на 2 м: газон заполняет промежуток", Straight, street, elementAxes: true));
    }

    [Fact]
    public void MainAxisEditedEverythingFollows()
    {
        // Профили остались от прямой оси, основную ось изогнули — сдвиг тротуара сохраняется.
        var street = JoggedSidewalk(Straight);
        Snapshot.Match("street_main_axis_edited", RoadSnapshotTests.Render("Основная ось изогнута: оси элементов и сдвиг тротуара следуют за ней", Curved(), street, elementAxes: true));
    }

    [Fact]
    public void LanesAddedOuterElementsShift()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.TwoLane());
        var wider = street with
        {
            Template = street.Template with
            {
                Symmetric = false,
                Right = street.Template.Left,
                Left = new[] { TemplateElement.Carriageway(new Lane(3.5), new Lane(3.5)) }.Concat(street.Template.Left.Skip(1)).ToList(),
            },
        };
        Snapshot.Match("street_lanes_changed", RoadSnapshotTests.Render("Слева +1 полоса: газон и тротуар отъехали, отступы те же", Straight, wider, elementAxes: true));
    }

    [Fact]
    public void ShortBikePathAndOverlap()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        street = ElementAxes.WithProfile(street, "L1", new OffsetProfile(new[] { new ProfilePoint(50, 4.25), new ProfilePoint(150, 4.25) }, false, false));
        street = ElementAxes.WithProfile(street, "R1", new OffsetProfile(new[] { new ProfilePoint(0, 4.25), new ProfilePoint(90, 4.25), new ProfilePoint(110, 1.25), new ProfilePoint(200, 1.25) }, true, true));
        Snapshot.Match("street_gap_cases", RoadSnapshotTests.Render("Слева велодорожка 50…150 м (вне её газон до тротуара); справа велодорожка прижата к проезжей части", Straight, street, elementAxes: true));
    }

    [Fact]
    public void ExtraLaneDisplacesSidewalk()
    {
        var street = StreetTemplates.NewStreet("s", "", DefaultTemplate());
        street = AttachedTests.With(street, AttachedTests.ExtraLane().Create(street, Side.Right, Curved().Length, 40, 150));
        Snapshot.Match("street_extra_lane", RoadSnapshotTests.Render("Доп. полоса справа 40…150 м (отгоны 30): велодорожка и тротуар сдвинуты", Curved(), street, elementAxes: true));
    }

    [Fact]
    public void PocketEatsGreen()
    {
        var street = StreetTemplates.NewStreet("s", "", SampleTemplates.FourLane());
        street = AttachedTests.With(street, AttachedTests.Pocket().Create(street, Side.Right, 200, 60));
        street = AttachedTests.With(street, AttachedTests.Pocket().Create(street, Side.Left, 200, 160));
        Snapshot.Match("street_pocket", RoadSnapshotTests.Render("Карманы 20/20/10 по движению: съедают газон, тротуар на месте", Straight, street, elementAxes: true));
    }

    [Fact]
    public void AxisFillet()
    {
        var street = StreetTemplates.NewStreet("s", "", DefaultTemplate());
        var bike = street.Elements.Single(e => e.Side == Side.Right && e.Type == ElementType.Bike).Id;
        var sidewalk = street.Elements.Single(e => e.Side == Side.Right && e.Type == ElementType.Sidewalk).Id;
        street = FilletTests.Jog(FilletTests.Jog(street, sidewalk, 40, 60, 2.5, 25), bike, 100, 115, 1.5, 8);
        Snapshot.Match("axis_fillet", RoadSnapshotTests.Render("FILLET на осях: тротуар — уступ 2,5 м R 25, велодорожка — 1,5 м R 8 (явная дуга главнее R 10)", Straight, street, elementAxes: true));
    }

    [Fact]
    public void TramIslandPlatforms()
    {
        // Трамвай по центру: островные платформы 4 × 20 м — справа с 50 м, слева (по своему ходу) с 150 м; проезжая
        // часть, газон, велодорожка и тротуар отгибаются на 4 м (переходы по 15 м).
        var street = StreetTemplates.NewStreet("s", "", TramTests.TramTemplate());
        street = ElementEdits.Add(Straight, street, TramPlatformTests.Platform(), new Vec2(50, -3)).Street;
        street = ElementEdits.Add(Straight, street, TramPlatformTests.Platform(), new Vec2(150, 3)).Street;
        Snapshot.Match("street_tram_platform", RoadSnapshotTests.Render("Островные платформы трамвая 4 × 20 м: проезжая часть и всё снаружи отгибаются (обратные кривые, R 40, ширины те же)", Straight, street, elementAxes: true));
    }

    [Fact]
    public void TramCentralStation()
    {
        // Остановка трамвая по центру: платформы друг напротив друга, 90…110 м (слева — по своему ходу, щелчок в 110 м).
        var street = StreetTemplates.NewStreet("s", "", TramTests.TramTemplate());
        street = ElementEdits.Add(Straight, street, TramPlatformTests.Platform(), new Vec2(90, -3)).Street;
        street = ElementEdits.Add(Straight, street, TramPlatformTests.Platform(), new Vec2(110, 3)).Street;
        Snapshot.Match("street_tram_station", RoadSnapshotTests.Render("Остановка трамвая по центру: платформы 4 × 20 м друг напротив друга, проезжая часть отгибается с обеих сторон", Straight, street, elementAxes: true));
    }

    /// <summary>Бульвар с трамваем: полотно по центру, газон <paramref name="lawn"/> м между полотном и проезжей частью.</summary>
    internal static RoadTemplate TramBoulevard(double lawn = 6) => TemplateLibrary.Parse("""
        {
          "id": "boulevard_tram", "name": "Бульвар с трамваем", "symmetric": true,
          "left": [
            { "type": "TramBed", "width": 3.75, "trackSpacing": 3.2 },
            { "type": "Green", "width": LAWN },
            { "type": "Carriageway", "lanes": [ { "width": 3.5, "usage": "General" }, { "width": 3.5, "usage": "General" } ] },
            { "type": "Green", "width": 0.75 },
            { "type": "Sidewalk", "width": 3.0 }
          ]
        }
        """.Replace("LAWN", lawn.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void TramBoulevardStation()
    {
        // Бульвар: газон 6 м между полотном и проезжей частью; остановка по центру, как выше. Платформы встают в газон
        // (его остаётся 2 м), проезжая часть прямая.
        var street = StreetTemplates.NewStreet("s", "", TramBoulevard());
        street = ElementEdits.Add(Straight, street, TramPlatformTests.Platform(), new Vec2(90, -3)).Street;
        street = ElementEdits.Add(Straight, street, TramPlatformTests.Platform(), new Vec2(110, 3)).Street;
        Snapshot.Match("street_tram_boulevard", RoadSnapshotTests.Render("Бульвар с трамваем (газон 6 м у полотна): остановка по центру, платформы 4 × 20 м в газоне, проезжая часть прямая", Straight, street, elementAxes: true));
    }

    [Fact]
    public void TramNarrowBoulevardStation()
    {
        // Газон 2 м: платформы берут из него 1,25 м (остаётся 0,75), проезжая часть отгибается на остаток 2,75 м.
        var street = StreetTemplates.NewStreet("s", "", TramBoulevard(2));
        street = ElementEdits.Add(Straight, street, TramPlatformTests.Platform(), new Vec2(90, -3)).Street;
        street = ElementEdits.Add(Straight, street, TramPlatformTests.Platform(), new Vec2(110, 3)).Street;
        Snapshot.Match("street_tram_boulevard_narrow", RoadSnapshotTests.Render("Бульвар с газоном 2 м: платформы берут 1,25 м газона, проезжая часть отгибается на 2,75 м", Straight, street, elementAxes: true));
    }

    [Fact]
    public void StopPlatforms()
    {
        var street = StreetTemplates.NewStreet("s", "", DefaultTemplate());
        street = AttachedTests.With(street, AttachedTests.Pocket().Create(street, Side.Right, 200, 40));
        street = AttachedTests.With(street, PlatformTests.Platform().Create(street, Side.Right, 200, 70));
        street = AttachedTests.With(street, PlatformTests.Platform().Create(street, Side.Left, 200, 160));
        Snapshot.Match("street_stop_platform", RoadSnapshotTests.Render("Площадки 4 м: справа на стоянке кармана, слева у кромки; велодорожка и тротуар огибают (переход 15 м)", Straight, street, elementAxes: true));
    }

    [Fact]
    public void Driveways()
    {
        var street = StreetTemplates.NewStreet("s", "", DefaultTemplate());
        var t = DrivewayTests.Driveway();
        var parcel = new Path2(new Segment[] { new LineSeg(new Vec2(110, -40), new Vec2(190, -28)) });
        street = AttachedTests.With(street, t.CreateCross(street, Side.Right, 50, 22));
        var skew = t.CreateCross(street, Side.Right, 140, 30, "P1");
        skew = skew with { Cross = skew.Cross! with { Angle = 60, Corners = CornerKind.Cut } };
        street = AttachedTests.With(street, Crossings.FitToBoundary(Straight, street, skew, parcel, new List<string>()));
        street = AttachedTests.With(street, t.CreateCross(street, Side.Left, 100, 12));
        Snapshot.Match("street_driveways", RoadSnapshotTests.Render(
            "Въезды 6 м: справа R 6 на 50 м и под 60° со срезами 3×3 до границы участка, слева R 6 на 12 м; въезд режет газон, велодорожку и тротуар (их границы — пунктир), борт не прерывается",
            Straight, street, elementAxes: true, parcels: new Dictionary<string, Path2> { ["P1"] = parcel }));
    }

    [Fact]
    public void CrossSidewalks()
    {
        var street = StreetTemplates.NewStreet("s", "", CrossSidewalkTests.WideGreen());
        var t = CrossSidewalkTests.CrossSidewalk();
        street = ElementEdits.Add(Straight, street, t, new Vec2(60, -20), new Vec2(60, 20)).Street;
        street = ElementEdits.Add(Straight, street, t, new Vec2(130, -20), new Vec2(150, 20)).Street;
        Snapshot.Match("street_cross_sidewalk", RoadSnapshotTests.Render(
            "Поперечные тротуары 3 м: режут газон, через проезжую часть — переход пунктиром, у тротуара фаски 1 м; справа — наискось",
            Straight, street, elementAxes: true));
    }

    [Fact]
    public void SideRoads()
    {
        var street = StreetTemplates.NewStreet("s", "", DefaultTemplate());
        street = AttachedTests.With(street, SideRoadTests.SideRoad().Create(street, Side.Right, 200, 40, 170));
        street = AttachedTests.With(street, AttachedTests.ExtraLane().Create(street, Side.Left, 200, 10, 199.5));
        street = AttachedTests.With(street, SideRoadTests.SideRoad().Create(street, Side.Left, 200, 30, 140));
        Snapshot.Match("street_side_road", RoadSnapshotTests.Render("Боковые проезды 7 м, островок 3 м, 145°, R 12 / нос R 1; слева — от полосы торможения", Straight, street, elementAxes: true));
    }

    [Fact]
    public void ExtraLanesIntoSideRoad()
    {
        // Справа: полоса торможения 10 → щелчок на оси проезда — без отгона, съезд от её кромки; после въезда —
        // полоса разгона от кромки въезда. Слева — полоса без отгона в конце (галочка снята).
        var street = StreetTemplates.NewStreet("s", "", DefaultTemplate());
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        street = AttachedTests.With(street, SideRoadTests.SideRoad().Create(street, Side.Right, 200, 60, 140));
        var lane = AttachedTests.ExtraLane();
        street = ElementEdits.Add(Straight, street, lane, new Vec2(10, -edge - 1), new Vec2(70, -edge - 5)).Street;
        street = ElementEdits.Add(Straight, street, lane, new Vec2(135, -edge - 5), new Vec2(195, -edge - 1)).Street;
        street = ElementEdits.Add(Straight, street, lane, new Vec2(40, edge + 1), new Vec2(150, edge + 1), taperFirst: true, taperSecond: false).Street;
        Snapshot.Match("street_lane_into_side_road", RoadSnapshotTests.Render(
            "Доп. полосы: справа — торможения в съезд и разгона от въезда (без отгонов у проезда); слева — без отгона в конце",
            Straight, street, elementAxes: true));
    }
}
