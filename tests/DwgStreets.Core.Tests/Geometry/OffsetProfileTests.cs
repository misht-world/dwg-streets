using System;
using System.Linq;
using DwgStreets.Core.Geometry;
using Xunit;

namespace DwgStreets.Core.Tests.Geometry;

public class OffsetProfileTests
{
    private static readonly Path2 Straight = new(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(100, 0)) });

    /// <summary>Ось элемента на чертеже по профилю и обратно.</summary>
    private static OffsetProfile RoundTrip(Path2 main, OffsetProfile profile)
    {
        var span = profile.On(main.Length)!;
        var drawn = VariableOffset.Build(main, span.Offset, span.From, span.To)!;
        return OffsetProfile.FromSamples(OffsetProfile.Sample(main, drawn), main.Length);
    }

    private static void SameOn(Path2 main, OffsetProfile expected, OffsetProfile actual, double tol)
    {
        var a = expected.On(main.Length)!;
        var b = actual.On(main.Length)!;
        Near.Equal(a.From, b.From, tol);
        Near.Equal(a.To, b.To, tol);
        for (var s = a.From; s <= a.To; s += 0.25)
        {
            Near.Equal(a.Offset.At(s), b.Offset.At(s), tol);
        }
    }

    [Fact]
    public void StraightJogRoundTripsExactly()
    {
        var profile = new OffsetProfile(
            new[] { new ProfilePoint(0, 5), new ProfilePoint(30, 5), new ProfilePoint(50, 8), new ProfilePoint(100, 8) }, true, true);
        var again = RoundTrip(Straight, profile);
        Assert.Equal(4, again.Points.Count);
        Assert.True(again.FromStart && again.ToEnd);
        for (var i = 0; i < 4; i++)
        {
            Near.Equal(profile.Points[i].S, again.Points[i].S, 1e-6);
            Near.Equal(profile.Points[i].Offset, again.Points[i].Offset, 1e-6);
        }
    }

    [Theory]
    [InlineData(5)]
    [InlineData(-5)]
    [InlineData(30)] // внутренняя сторона дуги R 40
    [InlineData(-25)]
    public void ConstantOffsetOnCurvedAxisCollapsesToTwoPoints(double offset)
    {
        var main = Path2Tests.LineArcLine();
        var again = RoundTrip(main, OffsetProfile.Constant(offset, main.Length));
        Assert.Equal(2, again.Points.Count);
        Near.Equal(offset, again.Points[0].Offset, 1e-6);
        Near.Equal(offset, again.Points[1].Offset, 1e-6);
        Assert.True(again.FromStart && again.ToEnd);
    }

    [Fact]
    public void RampAlongArcRoundTripsWithinTolerance()
    {
        var main = Path2Tests.LineArcLine();
        var arcEnd = 50 + (20 * Math.PI);
        var profile = new OffsetProfile(
            new[] { new ProfilePoint(0, -3), new ProfilePoint(50, -3), new ProfilePoint(arcEnd, -6.5), new ProfilePoint(main.Length, -6.5) }, true, true);
        var again = RoundTrip(main, profile);
        SameOn(main, profile, again, 0.01);
        Assert.True(again.Points.Count <= 12, $"Точек профиля {again.Points.Count}");
    }

    [Fact]
    public void ShortenedAxisIsNotAnchored()
    {
        var drawn = new Path2(new Segment[] { new LineSeg(new Vec2(20, -6), new Vec2(80, -6)) });
        var profile = OffsetProfile.FromSamples(OffsetProfile.Sample(Straight, drawn), Straight.Length);
        Assert.False(profile.FromStart);
        Assert.False(profile.ToEnd);
        var span = profile.On(100)!;
        Near.Equal(20, span.From);
        Near.Equal(80, span.To);
        Near.Equal(-6, span.Offset.At(50));
    }

    [Fact]
    public void ReversedAxisGivesSameProfile()
    {
        var drawn = new Path2(new Segment[] { new LineSeg(new Vec2(100, 4), new Vec2(40, 4)), new LineSeg(new Vec2(40, 4), new Vec2(0, 2)) });
        var profile = OffsetProfile.FromSamples(OffsetProfile.Sample(Straight, drawn), Straight.Length);
        Assert.Equal(new[] { 0.0, 40, 100 }, profile.Points.Select(p => Math.Round(p.S, 6)));
        Near.Equal(2, profile.Points[0].Offset);
        Near.Equal(4, profile.Points[2].Offset);
    }

    [Fact]
    public void AnchoredEndsFollowMainAxisLength()
    {
        var profile = new OffsetProfile(
            new[] { new ProfilePoint(0, 5), new ProfilePoint(60, 5), new ProfilePoint(80, 9), new ProfilePoint(100, 9) }, true, true);

        // Ось длиннее — конец уезжает, излом на месте.
        var longer = profile.On(150)!;
        Near.Equal(150, longer.To);
        Near.Equal(9, longer.Offset.At(140));
        Near.Equal(5, longer.Offset.At(60));

        // Ось короче излома — профиль обрезается со значением в новом конце.
        var shorter = profile.On(70)!;
        Near.Equal(70, shorter.To);
        Near.Equal(7, shorter.Offset.Left(70));

        // Непривязанный конец не следует за осью.
        var free = new OffsetProfile(profile.Points, true, false);
        Near.Equal(100, free.On(150)!.To);
        Assert.Null(new OffsetProfile(new[] { new ProfilePoint(120, 1), new ProfilePoint(130, 1) }, false, false).On(100));
    }

    [Fact]
    public void ProjectionAroundSharpCornerIsContinuous()
    {
        // Основная ось с изломом 90° без дуги; ось элемента снаружи угла (справа).
        var main = new Path2(new Segment[] { new LineSeg(new Vec2(0, 0), new Vec2(50, 0)), new LineSeg(new Vec2(50, 0), new Vec2(50, 50)) });
        var drawn = main.Offset(-4);
        var samples = OffsetProfile.Sample(main, drawn);
        Assert.All(samples, p => Near.Equal(-4, p.Offset, 1e-6));
        for (var i = 1; i < samples.Count; i++)
        {
            Assert.True(samples[i].S >= samples[i - 1].S - 1e-9, $"s убывает в точке {i}");
        }
    }

    [Fact]
    public void DegenerateAxisIsRejected()
    {
        var dot = new Path2(new Segment[] { new LineSeg(new Vec2(30, -2), new Vec2(30, -8)) });
        Assert.Throws<GeometryException>(() => OffsetProfile.FromSamples(OffsetProfile.Sample(Straight, dot), 100));
    }
}
