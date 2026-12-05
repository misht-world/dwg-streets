using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DwgStreets.Core.Geometry;
using DwgStreets.Core.Model;

namespace DwgStreets.Core.Generation;

/// <summary>
/// Генерация плана дороги по оси и шаблону (этап 1: постоянный поперечник по всей оси).
/// </summary>
public static class RoadGenerator
{
    /// <summary>Роли линий (для отладки и тестов).</summary>
    public static class Roles
    {
        public const string Edge = "edge";
        public const string CenterLine = "center";
        public const string LaneDivider = "lane";
        public const string TrackAxis = "track";
        public const string BikeCenter = "bike-center";
    }

    public static RoadGeometry Generate(Path2 axis, RoadTemplate template)
    {
        var warnings = new List<string>();
        foreach (var error in template.Validate())
        {
            warnings.Add(error);
        }

        var offsets = new OffsetCache(axis, warnings);
        var bands = Bands(template);
        var strips = new List<Strip>();
        var curves = new List<OutputCurve>();

        // Контуры элементов
        foreach (var band in bands.Where(b => b.Element.Type != ElementType.Gap))
        {
            var inner = offsets.Get(band.Inner);
            var outer = offsets.Get(band.Outer);
            if (inner is null || outer is null)
            {
                continue;
            }

            var contour = Contour(inner, outer);
            strips.Add(new Strip(band.Element.Type, band.Side, band.Index, band.Inner, band.Outer, inner, outer, contour));
        }

        // Границы: последовательность элементов справа налево, по одной линии на каждую границу.
        var ordered = bands.Where(b => b.Side == Side.Right).OrderBy(b => b.Outer)
            .Concat(bands.Where(b => b.Side == Side.Left).OrderBy(b => b.Inner))
            .ToList();
        for (var k = 0; k <= ordered.Count && ordered.Count > 0; k++)
        {
            var below = k > 0 ? ordered[k - 1] : null;
            var above = k < ordered.Count ? ordered[k] : null;
            var at = below?.Upper ?? above!.Lower;
            var line = Boundary(below, above);
            if (line is { } l && offsets.Get(at) is { } path)
            {
                curves.Add(new OutputCurve(path, l.Layer, l.Role));
            }
        }

        // Внутренняя разметка элементов
        foreach (var band in bands)
        {
            foreach (var (offset, layer, role) in InnerLines(band))
            {
                if (offsets.Get(offset) is { } path)
                {
                    curves.Add(new OutputCurve(path, layer, role));
                }
            }
        }

        return new RoadGeometry(strips, curves, warnings);
    }

    /// <summary>Контур: внутренняя граница, торец, внешняя в обратную сторону, торец.</summary>
    private static Path2 Contour(Path2 inner, Path2 outer)
    {
        var parts = new List<Segment>(inner.Segments);
        AddIfLong(parts, inner.End, outer.End);
        parts.AddRange(outer.Reversed().Segments);
        AddIfLong(parts, outer.Start, inner.Start);
        return new Path2(parts);
    }

    private static void AddIfLong(List<Segment> parts, Vec2 a, Vec2 b)
    {
        if (a.DistanceTo(b) > Tolerance.Eps)
        {
            parts.Add(new LineSeg(a, b));
        }
    }

    private static (OutputLayer Layer, string Role)? Boundary(Band? below, Band? above)
    {
        var a = below?.Element.Type;
        var b = above?.Element.Type;

        // Ось: одинаковые первые элементы слева и справа — это один элемент.
        if (below is not null && above is not null && below.Side != above.Side && a == b)
        {
            return a == ElementType.Carriageway ? (OutputLayer.Lane, Roles.CenterLine) : null;
        }

        var candidates = new[] { a, b }.Where(t => t is not null && t != ElementType.Gap).Select(t => t!.Value).ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        var winner = candidates.OrderByDescending(OutputLayers.Priority).First();
        return (OutputLayers.EdgeOf(winner), Roles.Edge);
    }

    private static IEnumerable<(double Offset, OutputLayer Layer, string Role)> InnerLines(Band band)
    {
        var e = band.Element;
        var sign = band.Side == Side.Left ? 1 : -1;
        switch (e.Type)
        {
            case ElementType.Carriageway:
                var position = Math.Abs(band.Inner);
                for (var i = 0; i < e.Lanes.Count; i++)
                {
                    var lane = e.Lanes[i];
                    if (lane.Usage == LaneUsage.TramShared)
                    {
                        yield return (sign * (position + (lane.Width / 2)), OutputLayer.Tram, Roles.TrackAxis);
                    }

                    position += lane.Width;
                    if (i < e.Lanes.Count - 1)
                    {
                        var bus = lane.Usage == LaneUsage.BusDedicated || e.Lanes[i + 1].Usage == LaneUsage.BusDedicated;
                        yield return (sign * position, bus ? OutputLayer.LaneBus : OutputLayer.Lane, Roles.LaneDivider);
                    }
                }

                break;

            case ElementType.TramBed:
                var center = sign * (Math.Abs(band.Inner) + (e.Width / 2));
                if (e.TrackSpacing > 0)
                {
                    yield return (center - (e.TrackSpacing / 2), OutputLayer.Tram, Roles.TrackAxis);
                    yield return (center + (e.TrackSpacing / 2), OutputLayer.Tram, Roles.TrackAxis);
                }
                else
                {
                    yield return (center, OutputLayer.Tram, Roles.TrackAxis);
                }

                break;

            case ElementType.Bike when e.Bidirectional:
                yield return (sign * (Math.Abs(band.Inner) + (e.Width / 2)), OutputLayer.Bike, Roles.BikeCenter);
                break;
        }
    }

    private static List<Band> Bands(RoadTemplate template)
    {
        var bands = new List<Band>();
        foreach (var side in new[] { Side.Left, Side.Right })
        {
            var sign = side == Side.Left ? 1 : -1;
            var position = 0.0;
            var elements = template.On(side);
            for (var i = 0; i < elements.Count; i++)
            {
                var width = elements[i].TotalWidth;
                if (!(width > 0))
                {
                    continue;
                }

                bands.Add(new Band(side, i, elements[i], sign * position, sign * (position + width)));
                position += width;
            }
        }

        return bands;
    }

    /// <summary>Полоса поперечника: элемент с абсолютными знаковыми смещениями границ.</summary>
    private sealed record Band(Side Side, int Index, TemplateElement Element, double Inner, double Outer)
    {
        public double Lower => Math.Min(Inner, Outer);

        public double Upper => Math.Max(Inner, Outer);
    }

    /// <summary>Эквидистанты оси с кешем; ошибки построения — в предупреждения.</summary>
    private sealed class OffsetCache
    {
        private readonly Path2 _axis;
        private readonly List<string> _warnings;
        private readonly Dictionary<long, Path2?> _cache = new();

        public OffsetCache(Path2 axis, List<string> warnings)
        {
            _axis = axis;
            _warnings = warnings;
        }

        public Path2? Get(double offset)
        {
            var key = (long)Math.Round(offset * 1e6);
            if (_cache.TryGetValue(key, out var cached))
            {
                return cached;
            }

            Path2? path;
            try
            {
                path = _axis.Offset(offset);
            }
            catch (GeometryException ex)
            {
                _warnings.Add(string.Format(CultureInfo.InvariantCulture, "Смещение {0:0.###} м: {1}", offset, ex.Message));
                path = null;
            }

            _cache[key] = path;
            return path;
        }
    }
}
