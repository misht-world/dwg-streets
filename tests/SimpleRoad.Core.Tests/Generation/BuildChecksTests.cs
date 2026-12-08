using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Tests.Debug;
using Xunit;

namespace SimpleRoad.Core.Tests.Generation;

/// <summary>
/// Подстраховка от сбоев построения (этап 6б): построенные ширины сверяются с заданными, допуск 0,001 м.
/// Улица по умолчанию по оси X (0…200): кромка ±7, велодорожка 7,75…10,25, тротуар 10,25…13,25.
/// </summary>
public class BuildChecksTests
{
    private static readonly Path2 Axis = JunctionSnapshotTests.Line(0, 0, 200, 0);

    internal static (CrossSection Cs, List<OutputCurve> Curves) Default()
    {
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        return (CrossSection.Build(street, 200), RoadGenerator.Generate(Axis, street).Curves.ToList());
    }

    /// <summary>Продольная кромка на смещении <paramref name="y"/> заменена кусками <paramref name="pieces"/> (от, до, смещение).</summary>
    internal static List<OutputCurve> Replace(List<OutputCurve> curves, double y, params (double From, double To, double Y)[] pieces)
    {
        var line = curves.Single(c => c.Role == RoadGenerator.Roles.Edge && Tolerance.AreEqual(c.Path.Start.Y, y) && Tolerance.AreEqual(c.Path.End.Y, y));
        return curves.Where(c => c != line)
            .Concat(pieces.Select(p => line with { Path = JunctionSnapshotTests.Line(p.From, p.Y, p.To, p.Y) }))
            .ToList();
    }

    [Fact]
    public void BuiltAsSetGivesNothing()
    {
        var (cs, curves) = Default();
        Assert.Empty(BuildChecks.Widths(Axis, cs, curves));
        Assert.DoesNotContain(RoadGenerator.Generate(Axis, StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate())).Warnings, w => w.Contains("сбой построения"));
    }

    [Fact]
    public void NarrowerSidewalkWarnsAtItsNarrowestPlace()
    {
        var (cs, curves) = Default();
        curves = Replace(curves, 13.25, (0, 100, 13.25), (100, 200, 13.24));
        var w = Assert.Single(BuildChecks.Widths(Axis, cs, curves), x => x.Contains("Тротуар 2.99 м вместо 3 м"));
        Assert.InRange(w.S!.Value, 100, 200);
        Assert.InRange(w.Place(Axis)!.Value.Y, 10.25, 13.25);
    }

    [Fact]
    public void WithinToleranceIsFine()
    {
        var (cs, curves) = Default();
        Assert.Empty(BuildChecks.Widths(Axis, cs, Replace(curves, 13.25, (0, 200, 13.2495))));
    }

    [Fact]
    public void MissingCurbWarnsWithTheStretch()
    {
        var (cs, curves) = Default();
        curves = Replace(curves, 7, (0, 80, 7), (120, 200, 7));
        var w = Assert.Single(BuildChecks.Widths(Axis, cs, curves));
        Assert.Contains("Проезжая часть: кромка не на своём месте с 80 до 120 м", w.Message);
        Near.Equal(7, w.Place(Axis)!.Value.Y, 1e-9);
    }

    [Fact]
    public void LawnIsNotChecked()
    {
        // Газон между кромкой и велодорожкой уже (кромка проезжей части на месте) — не проверяем.
        var street = StreetTemplates.NewStreet("s", "", StreetSnapshotTests.DefaultTemplate());
        var bike = street.Elements.First(e => e.Side == Side.Left && e.Type == ElementType.Bike);
        street = ElementAxes.WithProfile(street, bike.Id, OffsetProfile.Constant(bike.Profile.Points[0].Offset - 0.5));
        Assert.DoesNotContain(RoadGenerator.Generate(Axis, street).Warnings, w => w.Contains("сбой построения"));
    }

    [Theory]
    [InlineData(300, true)]
    [InlineData(310, false)]
    [InlineData(400, false)]
    public void AxisArcBelowTheTemplateMinimumWarnsAtItsMiddle(double radius, bool warns)
    {
        // Шаблон МУРЗ: минимальный радиус оси 310 м. Ось: прямая 50 м, дуга 30°, прямая 50 м.
        var template = MainTemplatesSnapshotTests.Load("murz");
        var axis = FillSnapshotTests.Bend(radius, 30);
        var issues = BuildChecks.AxisRadii(axis, template);
        if (!warns)
        {
            Assert.Empty(issues);
            return;
        }

        var w = Assert.Single(issues);
        Assert.Contains("Радиус оси R 300 м меньше минимального R 310 м шаблона", w.Message);
        var arc = axis.Segments.OfType<ArcSeg>().Single();
        Near.Equal(axis.Segments[0].Length + (arc.Length / 2), w.S!.Value, 1e-9);
        Assert.Contains(RoadGenerator.Generate(axis, StreetTemplates.NewStreet("s", "", template)).Warnings, x => x.Contains("Радиус оси R 300"));
    }

    [Fact]
    public void TemplateWithoutMinimumIsNotChecked() =>
        Assert.Empty(BuildChecks.AxisRadii(FillSnapshotTests.Bend(20, 90), StreetSnapshotTests.DefaultTemplate()));
}
