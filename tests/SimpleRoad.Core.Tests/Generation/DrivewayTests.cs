using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Serialization;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>Въезд с территории (этап 4): R 6 / срезы, режет газон, пунктир тротуара и велодорожки, до границы.</summary>
public class DrivewayTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(200, 0)) });

    internal static ElementTemplate Driveway() =>
        ElementTemplate.Parse(File.ReadAllText(Path.Combine(Snapshot.RepoRoot(), "data", "elements", "driveway.json")));

    private static Street Default() => StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());

    private static bool Near(Vec2 a, Vec2 b, double tol = 1e-3) => a.DistanceTo(b) <= tol;

    [Fact]
    public void DefaultsFromSpec()
    {
        var t = Driveway();
        Assert.Equal((AttachKind.Driveway, 6.0, CornerKind.Radius, 6.0, 3.0, 90.0), (t.Kind, t.Width, t.Corners, t.CornerRadius, t.Cut, t.Angle));
    }

    [Fact]
    public void ByTwoPointsInAnyOrderWithTemplateAngle()
    {
        var street = Default();
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);

        // Точки внутри газона и снаружи, порядок — от дальней к ближней: место — у ближней, длина — до дальней.
        var (withDw, dw) = ElementEdits.Add(Straight, street, Driveway(), new Vec2(80, -edge - 20), new Vec2(80, -edge - 1));
        Assert.Equal(Side.Right, dw.Side);
        Assert.False(dw.IsAttached);
        Assert.True(dw.IsCross);
        Assert.Equal(80.0, dw.Cross!.S, 6);
        Assert.Equal(90.0, dw.Cross.Angle, 6);
        Assert.Equal(20.0, dw.Cross.Length, 6);

        var axis = ElementAxes.Build(Straight, withDw, dw)!;
        Assert.True(Near(new Vec2(80, -edge), axis.Start));
        Assert.True(Near(new Vec2(80, -edge - 20), axis.End));

        // Щелчки наискось — угол всё равно из шаблона (пользователь, 2026-12-08), наклон — потом ручкой.
        var (_, skew) = ElementEdits.Add(Straight, street, Driveway(), new Vec2(100, -edge - 3), new Vec2(110, -edge - 20));
        Assert.Equal(100.0, skew.Cross!.S, 6);
        Assert.Equal(90.0, skew.Cross.Angle, 6);
        Assert.Equal(20.0, skew.Cross.Length, 6);

        // Шаблон с углом 60°: та же дальняя точка поперёк — ось длиннее.
        var (_, tilted) = ElementEdits.Add(Straight, street, Driveway() with { Angle = 60 }, new Vec2(100, -edge - 3), new Vec2(100, -edge - 20));
        Assert.Equal(60.0, tilted.Cross!.Angle, 6);
        Assert.Equal(20 / Math.Sin(Math.PI / 3), tilted.Cross.Length, 6);

        // Поперечник не меняется: въезд — не продольный элемент.
        var before = CrossSection.Build(street, 200);
        var after = CrossSection.Build(withDw, 200);
        Assert.Equal(before.Right.Count, after.Right.Count);

        // Обе точки внутри проезжей части — сообщение.
        Assert.Throws<GeometryException>(() => ElementEdits.Add(Straight, street, Driveway(), new Vec2(80, -edge + 1), new Vec2(80, -1)));
    }

    [Fact]
    public void AxisEditMovesAndTurnsIt()
    {
        var street = Default();
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        var dw = Driveway().CreateCross(street, Side.Right, 100, 20);
        street = AttachedTests.With(street, dw);

        // Ось сдвинули вдоль улицы на 10 м и повернули концом по ходу оси: 45°.
        var drawn = new Path2(new Segment[] { new LineSeg(new Vec2(110, -edge + 0.3), new Vec2(130, -edge - 20)) });
        var moved = ElementAxes.ApplyEdits(Straight, street, new Dictionary<string, Path2> { [dw.Id] = drawn }, new List<Issue>())
            .Elements.Single(e => e.Id == dw.Id).Cross!;
        Assert.Equal(110, moved.S, 6);
        Assert.Equal(45, moved.Angle, 6);
        Assert.Equal(Math.Sqrt(800), moved.Length, 6);

        // Ось внутрь улицы — элемент не меняется, сообщение.
        var warnings = new List<Issue>();
        var inward = new Path2(new Segment[] { new LineSeg(new Vec2(100, -edge), new Vec2(100, 0)) });
        var same = ElementAxes.ApplyEdits(Straight, street, new Dictionary<string, Path2> { [dw.Id] = inward }, warnings);
        Assert.Equal(dw.Cross, same.Elements.Single(e => e.Id == dw.Id).Cross);
        Assert.Single(warnings);
    }

    [Fact]
    public void PlanCutsGreenDashesSidewalkAndBikeKeepsCurb()
    {
        var street = Default();
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        street = AttachedTests.With(street, Driveway().CreateCross(street, Side.Right, 100, 25));
        var g = RoadGenerator.Generate(Straight, street);
        Assert.Empty(g.Warnings);

        // Кромка проезжей части справа — одна линия на всю длину (бортовой камень не прерывается).
        Assert.Contains(g.Curves, c => c.Layer == OutputLayer.Carriageway && Near(c.Path.Start, new Vec2(0, -edge)) && Near(c.Path.End, new Vec2(200, -edge)));

        // Закругления R 6: дуги от кромки на 97 − 6 = 91 и 103 + 6 = 109.
        var arcs = g.Curves.Where(c => c.Layer == OutputLayer.Driveway).SelectMany(c => c.Path.Segments.OfType<ArcSeg>()).ToList();
        Assert.Equal(2, arcs.Count);
        Assert.All(arcs, a => Assert.Equal(6, a.Radius, 6));
        Assert.Contains(arcs, a => Near(a.Start, new Vec2(91, -edge)) || Near(a.End, new Vec2(91, -edge)));
        Assert.Contains(arcs, a => Near(a.Start, new Vec2(109, -edge)) || Near(a.End, new Vec2(109, -edge)));

        // Газон 0,75 у кромки — внутри закругления; границы велодорожки и тротуара через въезд — пунктир:
        // наружная по ширине въезда 97…103, ближние — шире, по закруглениям.
        var dashes = g.Curves.Where(c => c.Layer == OutputLayer.Crossing).OrderBy(d => -d.Path.Start.Y).ToList();
        Assert.Equal(new[] { -(edge + 0.75), -(edge + 3.25), -(edge + 6.25) }, dashes.Select(d => Math.Round(d.Path.Start.Y, 6)));
        Assert.All(dashes, d => Assert.True(Math.Abs(d.Path.End.X - d.Path.Start.X) >= 6 - 1e-6));
        Assert.Equal(6, Math.Abs(dashes[2].Path.End.X - dashes[2].Path.Start.X), 6);

        // Въезд режет велодорожку и тротуар: каждая кромка — одна сплошная линия от кромки проезжей части до конца.
        var sides = g.Curves.Where(c => c.Role == RoadGenerator.Roles.Driveway).ToList();
        Assert.Equal(2, sides.Count);
        Assert.All(sides, d => Assert.Equal((-edge, -(edge + 25)), (Math.Round(d.Path.Start.Y, 6), Math.Round(d.Path.End.Y, 6))));

        // Покрытие въезда — контур проезжей части поверх полос улицы.
        var surface = Assert.Single(g.Strips, s => s.Index == -1);
        Assert.True(surface.Contour.IsClosed);
        Assert.True(surface.Area > 6 * 25);

        // Нет границ газона, велодорожки и тротуара поперёк въезда (кроме пунктира) и осевой велодорожки.
        foreach (var c in g.Curves.Where(c => (c.Role == RoadGenerator.Roles.Edge || c.Role == RoadGenerator.Roles.BikeCenter) && c.Layer is OutputLayer.Green or OutputLayer.Sidewalk or OutputLayer.Bike && c.Path.Segments.All(s => s is LineSeg)))
        {
            if (Math.Abs(c.Path.Start.Y - c.Path.End.Y) < 1e-9 && c.Path.Start.Y < -edge - 0.1)
            {
                var (a, b) = (Math.Min(c.Path.Start.X, c.Path.End.X), Math.Max(c.Path.Start.X, c.Path.End.X));
                Assert.False(a < 100 && b > 100, $"линия {c.Layer} на {c.Path.Start.Y:0.##} проходит через въезд");
            }
        }
    }

    [Fact]
    public void CutsInsteadOfRadii()
    {
        var street = Default();
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        var dw = Driveway().CreateCross(street, Side.Right, 100, 25);
        street = AttachedTests.With(street, dw with { Cross = dw.Cross! with { Corners = CornerKind.Cut } });
        var g = RoadGenerator.Generate(Straight, street);
        Assert.Empty(g.Warnings);
        var lines = g.Curves.Where(c => c.Layer == OutputLayer.Driveway).SelectMany(c => c.Path.Segments).ToList();
        Assert.DoesNotContain(lines, s => s is ArcSeg);
        // Срезы 3 × 3 от кромки (у велодорожки срез обрывается: она идёт через въезд).
        var diagonal = new Vec2(1, -1).Normalized();
        Assert.Contains(lines, s => Near(s.Start, new Vec2(94, -edge)) && Near((s.End - s.Start).Normalized(), diagonal));
        Assert.Contains(lines, s => Near(s.Start, new Vec2(106, -edge)) && Near((s.End - s.Start).Normalized(), new Vec2(-diagonal.X, diagonal.Y)));
    }

    [Fact]
    public void UpToTheParcelBoundary()
    {
        var street = Default();
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Right);
        var parcel = new Path2(new Segment[] { new LineSeg(new Vec2(50, -40), new Vec2(150, -30)) });
        var (withDw, dw) = ElementEdits.AddCross(Straight, street, Driveway(), new Vec2(100, -edge - 1), null, ("P", parcel));
        Assert.Equal("P", dw.Cross!.Boundary);
        Assert.Equal(35 - edge, dw.Cross.Length, 6);

        // Кромки въезда обрываются на границе (наклонной), а не на длине оси.
        var g = RoadGenerator.Generate(Straight, withDw, new Dictionary<string, Path2> { ["P"] = parcel });
        Assert.Empty(g.Warnings);
        var ends = g.Curves.Where(c => c.Layer == OutputLayer.Driveway).Select(c => c.Path.End).Where(p => p.Y < -20).ToList();
        Assert.Contains(ends, p => Near(p, new Vec2(97, -35.3)));
        Assert.Contains(ends, p => Near(p, new Vec2(103, -34.7)));

        // Граница сдвинута — длина по ней же.
        var moved = new Path2(new Segment[] { new LineSeg(new Vec2(50, -50), new Vec2(150, -50)) });
        Assert.Equal(50 - edge, Crossings.FitToBoundary(Straight, withDw, dw, moved, new List<Issue>()).Cross!.Length, 6);

        // Граница не пересечена — длина прежняя, сообщение.
        var warnings = new List<Issue>();
        var away = new Path2(new Segment[] { new LineSeg(new Vec2(300, -50), new Vec2(400, -50)) });
        Assert.Equal(dw.Cross.Length, Crossings.FitToBoundary(Straight, withDw, dw, away, warnings).Cross!.Length);
        Assert.Single(warnings);
    }

    [Fact]
    public void ShortDrivewayEndsWithACapAndSurvivesSaveAndTemplateChange()
    {
        var street = Default();
        var edge = StreetTemplates.EdgeOf(street.Template, Side.Left);
        var dw = Driveway().CreateCross(street, Side.Left, 100, 2);
        street = AttachedTests.With(street, dw);
        var g = RoadGenerator.Generate(Straight, street);
        Assert.Contains(g.Curves, c => c.Layer == OutputLayer.Driveway && c.Role == RoadGenerator.Roles.Cap
                                       && Math.Abs(c.Path.Start.Y - (edge + 2)) < 1e-6 && Math.Abs(c.Path.End.Y - (edge + 2)) < 1e-6);

        var json = StreetSerializer.Deserialize(StreetSerializer.Serialize(street)).Elements.Single(e => e.Id == dw.Id);
        Assert.Equal(dw.Cross, json.Cross);
        Assert.True(json.IsCross);

        var other = StreetTemplates.Reapply(street, new RoadTemplate("t", "t", new[] { TemplateElement.Carriageway(new Lane(3.5), new Lane(3.5)) }));
        Assert.Contains(other.Elements, e => e.Id == dw.Id && e.IsCross);
        Assert.Equal(7, ElementEdits.WidthOf(ElementEdits.SetWidth(street, dw.Id, 7).Elements.Single(e => e.Id == dw.Id)));
    }
}
