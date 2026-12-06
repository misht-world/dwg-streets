using System;
using System.Globalization;
using System.Linq;
using DwgStreets.Core.Debug;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Tests.Geometry;
using Xunit;

namespace DwgStreets.Core.Tests.Debug;

/// <summary>SVG-снапшоты оси с пикетажем и эквидистантами — для визуальной проверки.</summary>
public class AlignmentSnapshotTests
{
    [Fact]
    public void LineArcLine() =>
        Snapshot.Match("alignment_line_arc_line", Draw(new Alignment(Path2Tests.LineArcLine()), new[] { 3.5, 7.0, -3.5, -7.0 }, 10));

    [Fact]
    public void SCurveWithStationStart()
    {
        // Прямая → дуга влево R=60 (60°) → дуга вправо R=45 (90°) → прямая. Начальный пикет 2+40.
        var path = Path2.FromBulgeVertices(
            new[]
            {
                new Vec2(0, 0),
                new Vec2(40, 0),
                new Vec2(40 + (60 * Math.Sin(Math.PI / 3)), 60 - (60 * Math.Cos(Math.PI / 3))),
            },
            new[] { 0, Math.Tan(Math.PI / 12), 0 },
            closed: false);
        var arc1 = (ArcSeg)path.Segments[1];
        var t = arc1.EndTangent;
        var arc2Center = arc1.End + (t.PerpLeft * -45);
        var arc2 = new ArcSeg(arc2Center, 45, (arc1.End - arc2Center).Angle, -Math.PI / 2);
        var tail = new LineSeg(arc2.End, arc2.End + (arc2.EndTangent * 50));
        var axis = new Alignment(new Path2(new Segment[] { path.Segments[0], arc1, arc2, tail }), stationStart: 240);

        Snapshot.Match("alignment_s_curve", Draw(axis, new[] { 5.0, 12.0, -5.0, -12.0 }, 20));
    }

    [Fact]
    public void FilletedPiPolyline()
    {
        // Ломаная по вершинам угла: поворот влево, излом без кривой (R=0), составная пара кривых.
        var pis = new PiPolyline(
            new[] { new Vec2(0, 0), new Vec2(80, 0), new Vec2(120, 60), new Vec2(200, 60), new Vec2(260, 0), new Vec2(300, 10) },
            new double[] { 0, 25, 0, 30, 15, 0 });
        var path = pis.ToPath();

        var scene = new SvgScene("Вписание радиусов в ломаную: пунктир — ломаная ВУ, красная — ось с кривыми");
        for (var i = 0; i < pis.Count - 1; i++)
        {
            scene.AddLine(pis.Points[i], pis.Points[i + 1], new SvgStyle("#7f8c8d", 0.75, "4 3"));
        }

        scene.Add(path, new SvgStyle("#c0392b", 1.5));
        foreach (var seg in path.Segments.OfType<ArcSeg>())
        {
            scene.AddPoint(seg.Start, SvgStyle.Marker, 2.5);
            scene.AddPoint(seg.End, SvgStyle.Marker, 2.5);
        }

        for (var i = 0; i < pis.Count; i++)
        {
            scene.AddPoint(pis.Points[i], SvgStyle.Text, 2);
            var label = pis.Radii[i] > 0 ? $"{pis.Label(i)} R={pis.Radii[i]:0.#}" : pis.Label(i);
            scene.AddText(pis.Points[i] + new Vec2(2, 3), label, 10);
        }

        Snapshot.Match("pi_polyline_fillet", scene.ToSvg(pixelsPerMeter: 3, marginPx: 50));
    }

    private static string Draw(Alignment axis, double[] offsets, double tickStep)
    {
        var list = string.Join(", ", Array.ConvertAll(offsets, d => d.ToString("+0.##;−0.##", CultureInfo.InvariantCulture)));
        var scene = new SvgScene(
            FormattableString.Invariant($"Ось {axis.StationStart:0.##} — {axis.StationEnd:0.##} м; эквидистанты {list} м (тёмные — слева)"));
        foreach (var d in offsets)
        {
            scene.Add(axis.Path.Offset(d), d > 0 ? SvgStyle.Edge : SvgStyle.Thin);
        }

        scene.Add(axis.Path, SvgStyle.Axis);

        // Засечки расстояний справа от оси, подписи — за самой дальней правой эквидистантой.
        var labelOffset = -(offsets.Max(Math.Abs) + 3);
        var first = Math.Ceiling(axis.StationStart / tickStep) * tickStep;
        for (var st = first; st <= axis.StationEnd + Tolerance.Eps; st += tickStep)
        {
            var isMajor = Math.Abs(Math.IEEERemainder(st, tickStep * 5)) < Tolerance.Eps;
            scene.AddLine(axis.PointAt(st, 1), axis.PointAt(st, isMajor ? -3 : -1.5), SvgStyle.Axis);
            if (isMajor)
            {
                scene.AddPoint(axis.PointAt(st), SvgStyle.Marker, 2);
                scene.AddText(axis.PointAt(st, labelOffset), st.ToString("0", CultureInfo.InvariantCulture) + " м", 10);
            }
        }

        scene.AddPoint(axis.PointAt(axis.StationStart), SvgStyle.Marker, 4);
        scene.AddText(axis.PointAt(axis.StationStart, offsets.Max() + 2), "начало оси, слева (+)", 10);
        return scene.ToSvg(pixelsPerMeter: 5, marginPx: 70);
    }
}
