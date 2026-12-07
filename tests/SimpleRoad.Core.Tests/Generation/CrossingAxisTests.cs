using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>
/// Замечание 1б: ось перехода и велопереезда — по краю к началу улицы, по центру или по краю к концу. Переключили —
/// полоса на месте, переезжает ось; ось по краю правится и ставится привязкой как обычно.
/// </summary>
public class CrossingAxisTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    /// <summary>Кривая R 80 (дуга 90°), за ней прямая.</summary>
    private static readonly Path2 Curved = new(new Segment[]
    {
        new LineSeg(new Vec2(0, 0), new Vec2(60, 0)),
        new ArcSeg(new Vec2(60, 80), 80, -System.Math.PI / 2, System.Math.PI / 2),
        new LineSeg(new Vec2(140, 80), new Vec2(140, 200)),
    });

    private static (Street Street, StreetElement Crossing) Placed(Path2 main, ElementTemplate template, Vec2 p0, Vec2 p1)
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        return ElementEdits.Add(main, street, template, p0, p1);
    }

    /// <summary>Линии самого перехода (кромки, пунктир, зебра, фаски) — по ним видно, что полоса не сдвинулась.</summary>
    private static List<string> Own(Path2 main, Street street) => RoadGenerator.Generate(main, street).Curves
        .Where(c => c.Layer == OutputLayer.Crossing || c.Role is RoadGenerator.Roles.CrossSidewalk or RoadGenerator.Roles.BikeCrossing
                    or RoadGenerator.Roles.Zebra or RoadGenerator.Roles.Chamfer or RoadGenerator.Roles.CrossCorner or RoadGenerator.Roles.BikeCrossingMark)
        .Select(c => FormattableString(c.Path.Start) + FormattableString(c.Path.End))
        .OrderBy(x => x, System.StringComparer.Ordinal)
        .ToList();

    private static string FormattableString(Vec2 p) => System.FormattableString.Invariant($"({p.X:0.000};{p.Y:0.000})");

    public static TheoryData<string, double> Cases => new()
    {
        { "переход на прямой", 90 },
        { "переход наискось", 60 },
        { "велопереезд на кривой", 90 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void SwitchingTheAxisKeepsTheStripInPlace(string name, double angle)
    {
        var curved = name.Contains("кривой");
        var main = curved ? Curved : Straight;
        var template = name.StartsWith("велопереезд") ? CrossSidewalkTests.BikeCrossing() : CrossSidewalkTests.CrossSidewalk();
        var at = curved ? main.PointAt(100) : new Vec2(100, 0);
        var t = main.TangentAt(100);
        var a = angle * System.Math.PI / 180;
        var dir = (t * System.Math.Cos(a)) + (t.PerpLeft * System.Math.Sin(a));
        var (street, crossing) = Placed(main, template, at - (dir * 22), at + (dir * 22));
        var before = Own(main, street);
        var axis = ElementAxes.Build(main, street, crossing)!;
        var width = crossing.Element.TotalWidth;

        foreach (var (j, towardStart) in new[] { (Justification.Left, 1.0), (Justification.Right, -1.0) })
        {
            var moved = ElementEdits.SetJustification(street, crossing.Id, j);
            var e = moved.Elements.Single(x => x.Id == crossing.Id);
            Assert.Equal(crossing.Cross, e.Cross);
            Assert.Equal(before, Own(main, moved));

            // Ось — на краю полосы: к началу улицы (против хода основной оси) или к концу, на ½ ширины.
            var edge = ElementAxes.Build(main, moved, e)!;
            var shift = edge.Start - axis.Start;
            Near.Equal(width / 2, shift.Length, 1e-6);
            Assert.True(shift.Dot(t) * towardStart < 0, $"{name}: ось {j} не на том краю");
            Near.Equal(0, shift.Dot(dir), 1e-6);

            // Ось по краю правят ручками: ровно назад на неё — полоса на месте; сдвинули на 2 м — полоса на 2 м.
            Same(e.Cross!, ElementAxes.ApplyEdits(main, moved, new Dictionary<string, Path2> { [e.Id] = edge }, new List<string>())
                .Elements.Single(x => x.Id == e.Id).Cross!);
            var along = dir.PerpLeft * 2;
            var dragged = new Path2(new Segment[] { new LineSeg(edge.Start + along, edge.End + along) });
            var again = ElementAxes.ApplyEdits(main, moved, new Dictionary<string, Path2> { [e.Id] = dragged }, new List<string>());
            var rebuilt = ElementAxes.Build(main, again, again.Elements.Single(x => x.Id == e.Id))!;
            Assert.True(ElementAxes.Matches(dragged, rebuilt, 1e-6), $"{name}: ось {j} после правки построена не там");
        }
    }

    private static void Same(CrossPlacement a, CrossPlacement b)
    {
        Near.Equal(a.S, b.S, 1e-6);
        Near.Equal(a.Angle, b.Angle, 1e-6);
        Near.Equal(a.Start, b.Start, 1e-6);
        Near.Equal(a.Length, b.Length, 1e-6);
    }

    [Fact]
    public void TemplateWithTheAxisOnTheEdgeTakesTheClickedLineAsThatEdge()
    {
        // Шаблон перехода с осью по краю к концу улицы: щёлкнутая прямая x = 100 — край, полоса 3 м — к началу (97…100).
        var template = CrossSidewalkTests.CrossSidewalk() with { Justification = Justification.Right };
        var (street, crossing) = Placed(Straight, template, new Vec2(100, -22), new Vec2(100, 22));
        Assert.Equal(Justification.Right, crossing.Justification);
        Near.Equal(98.5, crossing.Cross!.S, 1e-6);
        var axis = ElementAxes.Build(Straight, street, crossing)!;
        Near.Equal(100, axis.Start.X, 1e-6);
        Near.Equal(100, axis.End.X, 1e-6);

        var json = StreetSerializer.Deserialize(StreetSerializer.Serialize(street)).Elements.Single(x => x.Id == crossing.Id);
        Assert.Equal((Justification.Right, crossing.Cross), (json.Justification, json.Cross));
    }

    [Fact]
    public void Snapshot_CrossingAxes()
    {
        // Три перехода и велопереезд: ось по краю к началу, по центру, по краю к концу (оси — на чертеже штрихпунктиром).
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var walk = CrossSidewalkTests.CrossSidewalk() with { Width = 4 };
        var bike = CrossSidewalkTests.BikeCrossing();
        foreach (var (x, j) in new[] { (40.0, Justification.Left), (80.0, Justification.Center), (120.0, Justification.Right) })
        {
            var (s, e) = ElementEdits.Add(Straight, street, walk, new Vec2(x, -22), new Vec2(x, 22));
            street = ElementEdits.SetJustification(s, e.Id, j);
            var (s2, b) = ElementEdits.Add(Straight, street, bike, new Vec2(x + 6, -22), new Vec2(x + 6, 22));
            street = ElementEdits.SetJustification(s2, b.Id, j);
        }

        Snapshot.Match("crossing_axes", RoadSnapshotTests.Render(
            "Ось перехода 4 м и велопереезда: слева — по краю к началу улицы, в середине — по центру, справа — по краю к концу; переключение не двигает полосу",
            Straight,
            street,
            elementAxes: true));
    }
}
