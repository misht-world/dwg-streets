namespace DwgStreets.Core.Debug;

/// <summary>Стиль линии/заливки в SVG. Толщина и штрих — в пикселях экрана, не зависят от масштаба.</summary>
public sealed record SvgStyle(string Stroke, double StrokeWidth = 1, string? Dash = null, string Fill = "none")
{
    public static readonly SvgStyle Axis = new("#c0392b", 1.5, "12 4 2 4");
    public static readonly SvgStyle Edge = new("#2c3e50", 1);
    public static readonly SvgStyle Thin = new("#7f8c8d", 0.75);
    public static readonly SvgStyle Marker = new("#2980b9", 1, null, "#2980b9");
    public static readonly SvgStyle Text = new("none", 0, null, "#34495e");
}
