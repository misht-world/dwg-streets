using System;
using System.Collections.Generic;
using System.Linq;
using SimpleRoad.Core.Debug;
using SimpleRoad.Core.Generation;
using SimpleRoad.Core.Geometry;
using SimpleRoad.Core.Model;
using SimpleRoad.Core.Tests.Generation;
using Xunit;

namespace SimpleRoad.Core.Tests.Debug;

/// <summary>SVG-снапшоты сгенерированного плана улицы.</summary>
public class RoadSnapshotTests
{
    [Fact]
    public void FourLaneOnCurvedAxis()
    {
        var axis = new PiPolyline(
            new[] { new Vec2(0, 0), new Vec2(120, 0), new Vec2(200, 80), new Vec2(200, 160) },
            new double[] { 0, 90, 70, 0 }).ToPath();
        Snapshot.Match("road_4lane_curved", Render("4 полосы, ось с кривыми R=90 и R=70", axis, SampleTemplates.FourLane()));
    }

    [Fact]
    public void TwoLaneOnKinkedAxis()
    {
        var axis = Path2.FromBulgeVertices(
            new[] { new Vec2(0, 0), new Vec2(70, 0), new Vec2(130, 35), new Vec2(190, 35) },
            new double[] { 0, 0, 0, 0 },
            closed: false);
        Snapshot.Match("road_2lane_kinked", Render("2 полосы, ось с изломами (R=0)", axis, SampleTemplates.TwoLane()));
    }

    [Fact]
    public void AsymmetricTram()
    {
        var axis = new PiPolyline(
            new[] { new Vec2(0, 0), new Vec2(100, 0), new Vec2(180, -50) },
            new double[] { 0, 120, 0 }).ToPath();
        Snapshot.Match("road_asym_tram", Render("Несимметричный: трамвай обособленный слева, на полосе справа", axis, SampleTemplates.Asymmetric()));
    }

    internal static string Render(string title, Path2 axis, RoadTemplate template) => Render(title, axis, StreetTemplates.NewStreet("", "", template));

    internal static string Render(string title, Path2 axis, Street road, bool elementAxes = false, IReadOnlyDictionary<string, Path2>? parcels = null)
    {
        var g = RoadGenerator.Generate(axis, road, parcels);
        var scene = new SvgScene(title + (g.Warnings.Count > 0 ? " — ПРЕДУПРЕЖДЕНИЯ: " + string.Join("; ", g.Warnings) : string.Empty));
        foreach (var strip in g.Strips)
        {
            scene.Add(strip.Contour, new SvgStyle("none", 0, null, Fills[strip.Type]));
        }

        foreach (var c in g.Curves)
        {
            AddCurve(scene, c);
        }

        if (elementAxes)
        {
            foreach (var path in ElementAxes.BuildAll(axis, road).Values)
            {
                scene.Add(path, ElementAxis);
            }
        }

        foreach (var parcel in parcels?.Values ?? Enumerable.Empty<Path2>())
        {
            scene.Add(parcel, Parcel);
        }

        scene.Add(axis, SvgStyle.Axis);
        return scene.ToSvg(pixelsPerMeter: 4, marginPx: 40);
    }

    /// <summary>Линия плана; с шириной (разметка) — залитая полоса этой ширины.</summary>
    internal static void AddCurve(SvgScene scene, OutputCurve c)
    {
        if (c.Width <= 0)
        {
            scene.Add(c.Path, Styles[c.Layer]);
            return;
        }

        // Контур полосы по каждому участку: дуги — ломаной, сужение (наконечник стрелки) — от Width к EndWidth.
        var total = c.Path.Length;
        var done = 0.0;
        foreach (var seg in c.Path.Segments)
        {
            var pieces = seg is ArcSeg ? Math.Max(2, (int)Math.Ceiling(seg.Length / 0.1)) : 1;
            var left = new List<Vec2>();
            var right = new List<Vec2>();
            for (var i = 0; i <= pieces; i++)
            {
                var t = seg.Length * i / pieces;
                var w = c.EndWidth is { } end ? c.Width + ((end - c.Width) * (done + t) / total) : c.Width;
                var n = seg.TangentAt(t).PerpLeft * (w / 2);
                left.Add(seg.PointAt(t) + n);
                right.Add(seg.PointAt(t) - n);
            }

            done += seg.Length;
            right.Reverse();
            var ring = left.Concat(right).ToList();
            ring.Add(ring[0]);
            var edges = new List<Segment>();
            for (var i = 0; i + 1 < ring.Count; i++)
            {
                if (ring[i].DistanceTo(ring[i + 1]) > 1e-9)
                {
                    edges.Add(new LineSeg(ring[i], ring[i + 1]));
                }
            }

            scene.Add(new Path2(edges), Mark);
        }
    }

    /// <summary>Разметка (зебра, чёрточки велопереезда).</summary>
    private static readonly SvgStyle Mark = new("#7f8c8d", 0.3, null, "#ffffff");

    /// <summary>Граница участка (контур), до которой дотянут въезд.</summary>
    private static readonly SvgStyle Parcel = new("#8e44ad", 1, "6 2 1 2");

    /// <summary>Вспомогательная ось элемента.</summary>
    private static readonly SvgStyle ElementAxis = new("#2980b9", 0.8, "2 3");

    private static readonly Dictionary<ElementType, string> Fills = new()
    {
        [ElementType.Carriageway] = "#d5d8dc",
        [ElementType.Median] = "#d4efdf",
        [ElementType.Green] = "#abebc6",
        [ElementType.Sidewalk] = "#fae5d3",
        [ElementType.Bike] = "#f5b7b1",
        [ElementType.TramBed] = "#d7bde2",
        [ElementType.Gap] = "none",
    };

    internal static readonly Dictionary<OutputLayer, SvgStyle> Styles = new()
    {
        [OutputLayer.Carriageway] = new SvgStyle("#2c3e50", 1.2),
        [OutputLayer.Lane] = new SvgStyle("#ffffff", 1, "8 6"),
        [OutputLayer.LaneBus] = new SvgStyle("#e67e22", 1.2, "8 6"),
        [OutputLayer.Median] = new SvgStyle("#27ae60", 1),
        [OutputLayer.Green] = new SvgStyle("#27ae60", 0.8),
        [OutputLayer.Sidewalk] = new SvgStyle("#a04000", 1),
        [OutputLayer.Bike] = new SvgStyle("#c0392b", 1),
        [OutputLayer.Tram] = new SvgStyle("#8e44ad", 1),
        [OutputLayer.Stop] = new SvgStyle("#2980b9", 1),
        [OutputLayer.Check] = new SvgStyle("#e74c3c", 1),
        [OutputLayer.Driveway] = new SvgStyle("#2c3e50", 1.2),
        [OutputLayer.DrivewayCurb] = new SvgStyle("#7f8c8d", 2),
        [OutputLayer.Crossing] = new SvgStyle("#a04000", 1, "3 3"),
        [OutputLayer.Marking] = new SvgStyle("#ffffff", 1),
    };
}
