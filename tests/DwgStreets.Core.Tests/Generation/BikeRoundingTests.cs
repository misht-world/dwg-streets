using System;
using System.Linq;
using DwgStreets.Core.Generation;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;
using Xunit;

namespace DwgStreets.Core.Tests.Generation;

/// <summary>Велодорожка без острых углов, разделительная не сходится в ноль.</summary>
public class BikeRoundingTests
{
    private static readonly Path2 Axis = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(400, 0)) });

    // 2 полосы → 4 полосы с велодорожкой и разделительной 4 м, отгоны 80 и 50 м.
    private static Road TransitionRoad() => new("r", "", SampleTemplates.TwoLane())
    {
        Regions = new[] { new Region(100, 300, SampleTemplates.FourLane(), 80, 50) },
    };

    [Fact]
    public void BikeDeadEndIsArcToSidewalkWithoutCap()
    {
        var road = TransitionRoad();
        var cs = CrossSection.Build(road, Axis.Length);
        var end = cs.BikeEnds.First(e => e.Bike.Side == Side.Right && !e.Ahead);
        var geometry = RoadGenerator.Generate(Axis, road);
        var bike = geometry.Curves.Where(c => c.Layer == OutputLayer.Bike).ToList();

        // Дуга R 10: от свободной кромки (касательно) до кромки тротуара в точке тупика.
        var free = -end.Bike.InnerOffset.Right(end.X);
        var shared = -end.Bike.OuterOffset.Right(end.X);
        var arc = Assert.Single(bike.SelectMany(c => c.Path.Segments).OfType<ArcSeg>(), a => a.Start.Y < 0 && Math.Abs(a.End.X - end.X) < 1e-6 || Math.Abs(a.Start.X - end.X) < 1e-6);
        Near.Equal(DesignRadii.Bike, arc.Radius, 1e-3);
        var (onFree, onShared) = Math.Abs(arc.End.X - end.X) < 1e-6 ? (arc.Start, arc.End) : (arc.End, arc.Start);
        Near.Equal(free, -onFree.Y);
        Near.Equal(shared, -onShared.Y);
        Near.Equal(end.X + Math.Sqrt((2 * 10 * 2.5) - (2.5 * 2.5)), onFree.X, 1e-6);
        var tangent = Math.Abs(arc.End.X - end.X) < 1e-6 ? arc.StartTangent : arc.EndTangent;
        Near.Equal(0, tangent.Y, 1e-9);

        // Поперечного торца нет.
        Assert.DoesNotContain(
            geometry.Curves.Where(c => c.Layer is OutputLayer.Bike or OutputLayer.Sidewalk).SelectMany(c => c.Path.Segments),
            s => Math.Abs(s.Start.X - end.X) < 1e-6 && Math.Abs(s.End.X - end.X) < 1e-6 && s.Length > 1);
    }

    [Fact]
    public void MedianWedgeEndsWithNoseOfOneMeter()
    {
        var geometry = RoadGenerator.Generate(Axis, TransitionRoad());

        // Разделительная 2 + 2 м растёт от 0 на отгоне 100 … 180: нос R 1 там, где она 2 м (x = 140), и в конце (250 … 300).
        var noses = geometry.Curves.Where(c => c.Role == RoadGenerator.Roles.Cap).SelectMany(c => c.Path.Segments).OfType<ArcSeg>().ToList();
        Assert.Equal(2, noses.Count);
        Assert.All(noses, n => Near.Equal(DesignRadii.Nose, n.Radius, 1e-3));
        Assert.Contains(noses, n => Math.Abs(n.Start.X - 140) < 0.1);

        // Кромки разделительной до носа срезаны: у вершины (x = 100 … 139) их нет.
        Assert.DoesNotContain(
            geometry.Curves.Where(c => c.Role == RoadGenerator.Roles.Edge).Select(c => c.Path),
            p => Enumerable.Range(0, 101).Select(i => p.PointAt(p.Length * i / 100)).Any(q => q.X > 101 && q.X < 139 && Math.Abs(q.Y) < 0.9 && Math.Abs(q.Y) > 0.01));
    }
}
