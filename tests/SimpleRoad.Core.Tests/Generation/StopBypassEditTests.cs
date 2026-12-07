using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>
/// Правка осей велодорожки и тротуара на обходе остановки (замечания из AutoCAD): дальше и ближе к площадке,
/// плавнее и круче. Улица по умолчанию, остановка справа: заезд с 60 м, площадка 80…100 м, обход 15 м.
/// Оси элементов до правки: велодорожка (0; −9) (44,6; −9) (59,6; −15) …, тротуар (0; −11,75) (44,1; −11,75) (59,1; −17,75) ….
/// </summary>
public class StopBypassEditTests
{
    private static Path2 Straight(double length) => new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(length, 0)) });

    private static (Street Street, string Bike, string Walk) WithStops(Path2 main, params double[] at)
    {
        var street = StreetTemplates.NewStreet("s", "s", StreetSnapshotTests.DefaultTemplate());
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        foreach (var x in at)
        {
            street = ElementEdits.Add(main, street, StopTests.Stop(), new Vec2(x, -edge - 1)).Street;
        }

        var bike = street.Elements.Single(e => e.Side == Side.Right && e.Type == ElementType.Bike && !e.IsAttached).Id;
        var walk = street.Elements.Single(e => e.Side == Side.Right && e.Type == ElementType.Sidewalk && !e.IsAttached).Id;
        return (street, bike, walk);
    }

    /// <summary>Ось элемента с перенесёнными вершинами (как ручками): номер вершины, сдвиг.</summary>
    private static Path2 Moved(Path2 main, Street street, string id, params (int I, double Dx, double Dy)[] moves)
    {
        var axis = ElementAxes.Build(main, street, street.Elements.Single(e => e.Id == id))!;
        var v = new[] { axis.Start }.Concat(axis.Segments.Select(s => s.End)).ToArray();
        foreach (var (i, dx, dy) in moves)
        {
            v[i] += new Vec2(dx, dy);
        }

        return AxisEditFillTests.Polyline(v);
    }

    public static TheoryData<string> Edits => new() { "walk farther", "walk smoother", "both smoother", "both farther", "both steeper" };

    private static (Street Street, Dictionary<string, Path2> Drawn) Edit(Path2 main, string name)
    {
        var (street, bike, walk) = WithStops(main, 60);
        var drawn = new Dictionary<string, Path2>();
        void Apply(string id, params (int, double, double)[] moves)
        {
            drawn[id] = Moved(main, street, id, moves);
            street = AxisEditFillTests.Edited(main, street, id, drawn[id]);
        }

        switch (name)
        {
            case "walk farther":
                Apply(walk, (2, 0, -1.5), (3, 0, -1.5));
                break;
            case "walk smoother":
                Apply(walk, (1, -20, 0), (4, 20, 0));
                break;
            case "both smoother":
                Apply(bike, (1, -20, 0), (4, 20, 0));
                Apply(walk, (1, -20, 0), (4, 20, 0));
                break;
            case "both farther":
                Apply(walk, (2, 0, -1.5), (3, 0, -1.5));
                Apply(bike, (2, 0, -1.5), (3, 0, -1.5));
                break;
            case "both steeper":
                Apply(bike, (1, 7, 0), (4, -7, 0));
                Apply(walk, (1, 6.6, 0), (2, -0.4, 0), (3, 0.4, 0), (4, -6.6, 0));
                break;
        }

        return (street, drawn);
    }

    [Theory]
    [MemberData(nameof(Edits))]
    public void EditedBypassIsBuiltExactlyAsDrawn(string name)
    {
        // Ось по профилю совпадает с нарисованной (лишних точек нет), обход по шаблону не мешает правке.
        var main = Straight(200);
        var (street, drawn) = Edit(main, name);
        foreach (var (id, path) in drawn)
        {
            var built = ElementAxes.Build(main, street, street.Elements.Single(e => e.Id == id))!;
            Assert.Equal(path.Segments.Count, built.Segments.Count);
            Assert.True(ElementAxes.Matches(path, built), $"{name}: ось {id} перестроена не так, как нарисована");
        }

        Assert.Empty(RoadGenerator.Generate(main, street).Warnings);
    }

    [Fact]
    public void OnlyTheBikeMovedWarnsWhereItRunsIntoTheSidewalk()
    {
        // Велодорожка плавнее (отход с 24,6 м), тротуар не тронут: наложение, больше всего — у отхода тротуара (44 м).
        var main = Straight(200);
        var (street, bike, _) = WithStops(main, 60);
        street = AxisEditFillTests.Edited(main, street, bike, Moved(main, street, bike, (1, -20, 0), (4, 20, 0)));
        Assert.Contains(RoadGenerator.Generate(main, street).Warnings, w => w.Contains("R2 (Sidewalk) заходит на R1 (Bike) около 44 м"));

        // Велодорожка ближе к площадке — на площадку.
        (street, bike, _) = WithStops(main, 60);
        street = AxisEditFillTests.Edited(main, street, bike, Moved(main, street, bike, (2, 0, 1), (3, 0, 1)));
        Assert.Contains(RoadGenerator.Generate(main, street).Warnings, w => w.Contains("заходит на площадку остановки"));
    }

    [Fact]
    public void Snapshot_StopBypassEdits()
    {
        // Две остановки: у первой обход по умолчанию, у второй велодорожка и тротуар плавнее, тротуар дальше.
        var main = Straight(320);
        var (street, bike, walk) = WithStops(main, 60, 220);
        street = AxisEditFillTests.Edited(main, street, bike, Moved(main, street, bike, (5, -20, 0), (8, 20, 0)));
        street = AxisEditFillTests.Edited(main, street, walk, Moved(main, street, walk, (5, -20, 0), (6, 0, -1.5), (7, 0, -1.5), (8, 20, 0)));
        Snapshot.Match("fills_stop_bypass_edits", FillSnapshotTests.Render(
            "Обход остановок: слева по умолчанию (углы тротуара скруглены концентрично велодорожке), справа оси правлены — отход на 20 м раньше, тротуар на 1,5 м дальше",
            new Dictionary<string, JunctionRoad> { ["s"] = new(main, street) },
            null));
    }
}
