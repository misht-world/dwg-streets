using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

/// <summary>Отгоны переходов участков скругляются минимальным радиусом шаблона.</summary>
public class RoundedTransitionTests
{
    private static readonly Path2 Axis = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(400, 0)) });

    private static Road RoadWith(double? mainRadius, double? regionRadius, double tIn = 80, double tOut = 40) =>
        new("r", "", SampleTemplates.TwoLane() with { MinAxisRadius = mainRadius })
        {
            Regions = new[] { new Region(100, 300, SampleTemplates.FourLane() with { MinAxisRadius = regionRadius }, tIn, tOut) },
        };

    [Fact]
    public void TransitionsTakeLargerRadiusOfTwoTemplates()
    {
        var cs = CrossSection.Build(RoadWith(60, 100), Axis.Length);
        Assert.Equal(new[] { new RoundedRamp(100, 180, 100), new RoundedRamp(260, 300, 100) }, cs.RoundedTransitions);
        Assert.Empty(CrossSection.Build(RoadWith(null, null), Axis.Length).RoundedTransitions);
    }

    [Fact]
    public void EdgesAreRoundedAndShortTransitionWarns()
    {
        var geometry = RoadGenerator.Generate(Axis, RoadWith(null, 100));
        // Кромки дороги (носы разделительной и велодорожка скругляются своими радиусами).
        static bool Road(OutputCurve c) => c.Role == RoadGenerator.Roles.Edge && c.Layer != OutputLayer.Bike;
        var arcs = geometry.Curves.Where(Road).SelectMany(c => c.Path.Segments).OfType<ArcSeg>().ToList();

        // Въезд 80 м: все сдвиги (до 9.75 м) вписывают R 100 — дуги R 100 и никаких других.
        Assert.Contains(arcs, a => a.Start.X < 180 && Tolerance.AreEqual(a.Radius, 100));
        Assert.DoesNotContain(arcs, a => a.Start.X < 180 && !Tolerance.AreEqual(a.Radius, 100));

        // Выезд 40 м: сдвиг 9.75 м вписывает только две дуги R 43.5 м — предупреждение с нужной длиной.
        var warning = Assert.Single(geometry.Warnings, w => w.Contains("не вписывается"));
        Assert.Contains("ПК 2+60", warning);
        Assert.Contains("R 43.5", warning);
        Assert.Contains("не короче 61.7", warning);

        // Без радиуса в шаблонах — прямые отгоны.
        Assert.DoesNotContain(RoadGenerator.Generate(Axis, RoadWith(null, null)).Curves.Where(Road).SelectMany(c => c.Path.Segments), s => s is ArcSeg);
    }
}
