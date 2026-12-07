using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DwgStreets.Core.Geometry;

namespace DwgStreets.Core.Debug;

/// <summary>
/// Сцена для отладочного SVG: геометрия в метрах, ось Y вверх (как в чертеже).
/// Вывод детерминирован (инвариантная культура, фиксированное округление, LF) — годится для снапшотов.
/// </summary>
public sealed class SvgScene
{
    private readonly List<Item> _items = new();

    public SvgScene(string title)
    {
        Title = title;
    }

    public string Title { get; }

    public SvgScene Add(Segment segment, SvgStyle style)
    {
        _items.Add(new Item(segment.Bounds, k => PathData(new[] { segment }, k), style, null));
        return this;
    }

    public SvgScene Add(Path2 path, SvgStyle style)
    {
        _items.Add(new Item(path.Bounds, k => PathData(path.Segments, k), style, null));
        return this;
    }

    public SvgScene AddLine(Vec2 a, Vec2 b, SvgStyle style) => Add(new LineSeg(a, b), style);

    /// <summary>Замкнутая область с дырами (заливка по правилу чётности).</summary>
    public SvgScene AddArea(Path2 outer, IEnumerable<Path2> holes, SvgStyle style)
    {
        var loops = new[] { outer }.Concat(holes).ToList();
        _items.Add(new Item(outer.Bounds, k => "<path fill-rule=\"evenodd\" d=\"" + string.Join(" ", loops.Select(l => Moves(l.Segments, k) + " Z")) + "\"", style, null));
        return this;
    }

    /// <summary>Точка-маркер радиусом <paramref name="radiusPx"/> пикселей.</summary>
    public SvgScene AddPoint(Vec2 p, SvgStyle style, double radiusPx = 3)
    {
        _items.Add(new Item(BBox.Of(p, p), k =>
        {
            var (x, y) = k.Map(p);
            return $"<circle cx=\"{F(x)}\" cy=\"{F(y)}\" r=\"{F(radiusPx)}\"";
        }, style, null));
        return this;
    }

    /// <summary>Подпись: левый нижний угол текста в точке <paramref name="p"/>, размер в пикселях.</summary>
    public SvgScene AddText(Vec2 p, string text, double sizePx = 11, SvgStyle? style = null)
    {
        _items.Add(new Item(BBox.Of(p, p), k =>
        {
            var (x, y) = k.Map(p);
            return $"<text x=\"{F(x)}\" y=\"{F(y)}\" font-size=\"{F(sizePx)}\" font-family=\"Segoe UI, Arial, sans-serif\"";
        }, style ?? SvgStyle.Text, Escape(text)));
        return this;
    }

    /// <summary>SVG-документ; <paramref name="pixelsPerMeter"/> — масштаб.</summary>
    public string ToSvg(double pixelsPerMeter = 4, double marginPx = 30)
    {
        var bounds = _items.Aggregate(BBox.Empty, (box, item) => box.Union(item.Bounds));
        if (bounds.IsEmpty)
        {
            bounds = new BBox(0, 0, 1, 1);
        }

        var map = new Mapper(bounds, pixelsPerMeter, marginPx);
        var width = (bounds.Width * pixelsPerMeter) + (2 * marginPx);
        var height = (bounds.Height * pixelsPerMeter) + (2 * marginPx);

        var sb = new StringBuilder();
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"").Append(F(width)).Append("\" height=\"").Append(F(height))
          .Append("\" viewBox=\"0 0 ").Append(F(width)).Append(' ').Append(F(height)).Append("\">\n");
        sb.Append("<title>").Append(Escape(Title)).Append("</title>\n");
        sb.Append("<rect width=\"100%\" height=\"100%\" fill=\"#ffffff\"/>\n");
        sb.Append("<text x=\"8\" y=\"16\" font-size=\"12\" font-family=\"Segoe UI, Arial, sans-serif\" fill=\"#7f8c8d\">")
          .Append(Escape(Title)).Append(string.Format(CultureInfo.InvariantCulture, " · 1 м = {0} px", F(pixelsPerMeter)))
          .Append("</text>\n");

        foreach (var item in _items)
        {
            sb.Append(item.Render(map)).Append(StyleAttributes(item.Style));
            if (item.Text is null)
            {
                sb.Append("/>\n");
            }
            else
            {
                sb.Append('>').Append(item.Text).Append("</text>\n");
            }
        }

        sb.Append("</svg>\n");
        return sb.ToString();
    }

    internal static string F(double v)
    {
        var r = Math.Round(v, 3);
        if (r == 0)
        {
            r = 0; // убираем «-0»
        }

        return r.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string PathData(IEnumerable<Segment> segments, Mapper k) => "<path d=\"" + Moves(segments, k) + "\"";

    private static string Moves(IEnumerable<Segment> segments, Mapper k)
    {
        var sb = new StringBuilder();
        var first = true;
        foreach (var seg in segments)
        {
            if (first)
            {
                var (x0, y0) = k.Map(seg.Start);
                sb.Append("M ").Append(F(x0)).Append(' ').Append(F(y0));
                first = false;
            }

            switch (seg)
            {
                case LineSeg line:
                    var (x, y) = k.Map(line.End);
                    sb.Append(" L ").Append(F(x)).Append(' ').Append(F(y));
                    break;
                case ArcSeg arc:
                    // Дугу больше π делим пополам, чтобы флаг large-arc не был неоднозначным.
                    var parts = Math.Abs(arc.Sweep) > Math.PI ? 2 : 1;
                    for (var i = 1; i <= parts; i++)
                    {
                        var end = arc.PointAt(arc.Length * i / parts);
                        var (ex, ey) = k.Map(end);
                        var r = arc.Radius * k.Scale;

                        // Y экрана направлен вниз: дуга против часовой в мире — sweep-flag 0 в SVG.
                        var sweepFlag = arc.IsCcw ? 0 : 1;
                        sb.Append(" A ").Append(F(r)).Append(' ').Append(F(r)).Append(" 0 0 ").Append(sweepFlag)
                          .Append(' ').Append(F(ex)).Append(' ').Append(F(ey));
                    }

                    break;
                default:
                    throw new NotSupportedException(seg.GetType().Name);
            }
        }

        return sb.ToString();
    }

    private static string StyleAttributes(SvgStyle style)
    {
        var sb = new StringBuilder();
        sb.Append(" fill=\"").Append(style.Fill).Append('"');
        if (style.Stroke != "none")
        {
            sb.Append(" stroke=\"").Append(style.Stroke).Append("\" stroke-width=\"").Append(F(style.StrokeWidth)).Append('"');
        }

        if (style.Dash is not null)
        {
            sb.Append(" stroke-dasharray=\"").Append(style.Dash).Append('"');
        }

        return sb.ToString();
    }

    private static string Escape(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    /// <param name="Text">Текст подписи (уже экранированный); <c>null</c> — элемент без содержимого.</param>
    private sealed record Item(BBox Bounds, Func<Mapper, string> Render, SvgStyle Style, string? Text);

    /// <summary>Мир (м, Y вверх) → экран (px, Y вниз).</summary>
    private sealed class Mapper
    {
        private readonly BBox _bounds;
        private readonly double _margin;

        public Mapper(BBox bounds, double scale, double margin)
        {
            _bounds = bounds;
            Scale = scale;
            _margin = margin;
        }

        public double Scale { get; }

        public (double X, double Y) Map(Vec2 p) =>
            (((p.X - _bounds.MinX) * Scale) + _margin, ((_bounds.MaxY - p.Y) * Scale) + _margin);
    }
}
