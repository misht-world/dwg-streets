using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DwgStreets.UI.Icons;

/// <summary>
/// Значки команд для ленты AutoCAD: векторные рисунки 32×32, растеризуются в нужный размер.
/// Цвета подобраны так, чтобы читаться и на светлой, и на тёмной теме ленты.
/// </summary>
public static class CommandIcons
{
    private static readonly Brush Road = Frozen(new SolidColorBrush(Color.FromRgb(0x8E, 0x99, 0xA4)));
    private static readonly Brush RoadDark = Frozen(new SolidColorBrush(Color.FromRgb(0x5D, 0x6D, 0x7E)));
    private static readonly Brush Green = Frozen(new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50)));
    private static readonly Brush Walk = Frozen(new SolidColorBrush(Color.FromRgb(0xE6, 0xA5, 0x5C)));
    private static readonly Brush Blue = Frozen(new SolidColorBrush(Color.FromRgb(0x3D, 0x8B, 0xFD)));
    private static readonly Brush Red = Frozen(new SolidColorBrush(Color.FromRgb(0xE7, 0x4C, 0x3C)));
    private static readonly Brush Orange = Frozen(new SolidColorBrush(Color.FromRgb(0xF3, 0x9C, 0x12)));
    private static readonly Brush White = Brushes.White;

    private static readonly Dictionary<string, Func<DrawingGroup>> Drawings = new()
    {
        ["SF_ROAD"] = RoadIcon,
        ["SF_PALETTE"] = PaletteIcon,
        ["SF_REBUILD"] = RebuildIcon,
        ["SF_AXIS"] = AxisIcon,
        ["SF_STATION"] = StationIcon,
        ["SF_REGION"] = RegionIcon,
        ["SF_WIDEN"] = WidenIcon,
        ["SF_STOP"] = StopIcon,
        ["SF_SIDEROAD"] = SideRoadIcon,
        ["SF_DRIVEWAY"] = DrivewayIcon,
        ["SF_JUNCTION"] = JunctionIcon,
        ["SF_TURNLANE"] = TurnLaneIcon,
        ["SF_EVENTS"] = EventsIcon,
    };

    /// <summary>Команды, для которых есть значок.</summary>
    public static IEnumerable<string> Commands => Drawings.Keys;

    /// <summary>Значок команды размером <paramref name="size"/>×<paramref name="size"/> пикселей; <c>null</c> — значка нет.</summary>
    public static BitmapSource? Bitmap(string command, int size)
    {
        if (!Drawings.TryGetValue(command, out var make))
        {
            return null;
        }

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 32.0, size / 32.0));
            dc.DrawDrawing(make());
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // ---------------- рисунки (координаты 0…32, Y вниз) ----------------

    private static DrawingGroup RoadIcon() => Group(
        Fill(Green, "M 0,9 L 32,9 L 32,23 L 0,23 Z"),
        Fill(Road, "M 0,11 L 32,11 L 32,21 L 0,21 Z"),
        Stroke(White, 1.5, "M 1,16 L 31,16", dashed: true),
        Fill(Walk, "M 0,6 L 32,6 L 32,9 L 0,9 Z M 0,23 L 32,23 L 32,26 L 0,26 Z"));

    private static DrawingGroup PaletteIcon() => Group(
        Fill(Walk, "M 3,6 L 7,6 L 7,26 L 3,26 Z M 25,6 L 29,6 L 29,26 L 25,26 Z"),
        Fill(Green, "M 7,6 L 10,6 L 10,26 L 7,26 Z M 22,6 L 25,6 L 25,26 L 22,26 Z"),
        Fill(Road, "M 10,6 L 22,6 L 22,26 L 10,26 Z"),
        Stroke(White, 1.2, "M 16,7 L 16,25", dashed: true),
        Stroke(RoadDark, 1.2, "M 3,29 L 29,29 M 3,27.5 L 3,30.5 M 29,27.5 L 29,30.5"));

    private static DrawingGroup RebuildIcon() => Group(
        Stroke(Blue, 3, "M 25,11 A 10,10 0 1 0 26,19"),
        Fill(Blue, "M 20,11 L 28,11 L 28,3 Z"));

    private static DrawingGroup AxisIcon() => Group(
        Stroke(Red, 2, "M 3,26 L 12,26 A 10,10 0 0 0 20,22 L 29,6"),
        Fill(Blue, Circle(12, 26, 2.5) + " " + Circle(20.2, 21.8, 2.5)),
        Stroke(RoadDark, 1, "M 12,26 L 22,26 L 29,6", dashed: true));

    private static DrawingGroup StationIcon() => Group(
        Stroke(Red, 2, "M 2,22 L 30,22"),
        Stroke(RoadDark, 1.5, "M 8,18 L 8,26 M 16,18 L 16,26 M 24,18 L 24,26"),
        Fill(Blue, "M 16,17 L 11,9 A 5.5,5.5 0 1 1 21,9 Z"),
        Fill(White, Circle(16, 7.5, 2)));

    private static DrawingGroup RegionIcon() => Group(
        Fill(Green, "M 0,12 L 10,12 L 18,6 L 32,6 L 32,26 L 18,26 L 10,20 L 0,20 Z"),
        Fill(Road, "M 0,13.5 L 10,13.5 L 18,9 L 32,9 L 32,23 L 18,23 L 10,18.5 L 0,18.5 Z"),
        Stroke(White, 1.2, "M 1,16 L 31,16", dashed: true));

    private static DrawingGroup WidenIcon() => Group(
        Fill(Road, "M 0,8 L 32,8 L 32,18 L 26,18 L 26,24 L 12,24 L 6,18 L 0,18 Z"),
        Stroke(White, 1.2, "M 1,13 L 31,13", dashed: true),
        Stroke(Orange, 1.5, "M 8,18 L 31,18", dashed: true),
        Stroke(RoadDark, 1.5, "M 0,8 L 32,8"));

    private static DrawingGroup StopIcon() => Group(
        Fill(Green, "M 0,18 L 32,18 L 32,25 L 0,25 Z"),
        Fill(Road, "M 0,7 L 32,7 L 32,18 L 26,18 L 23,22 L 11,22 L 6,18 L 0,18 Z"),
        Stroke(White, 1.2, "M 1,12.5 L 31,12.5", dashed: true),
        Fill(Blue, "M 11,23 L 23,23 L 23,27 L 11,27 Z"),
        Fill(Walk, "M 0,27 L 32,27 L 32,30 L 0,30 Z"));

    private static DrawingGroup SideRoadIcon() => Group(
        Fill(Road, "M 0,4 L 32,4 L 32,15 L 0,15 Z"),
        Stroke(White, 1.2, "M 1,9.5 L 31,9.5", dashed: true),
        Fill(Green, "M 0,15 L 32,15 L 32,18 L 6,18 Z"),
        Fill(Road, "M 4,15 L 6,18 L 32,18 L 32,25 L 10,25 Z"),
        Fill(Walk, "M 0,25 L 32,25 L 32,28 L 0,28 Z"));

    private static DrawingGroup DrivewayIcon() => Group(
        Fill(Walk, "M 0,22 L 32,22 L 32,25 L 0,25 Z"),
        Fill(Green, "M 0,17 L 32,17 L 32,22 L 0,22 Z"),
        Fill(Road, "M 0,4 L 32,4 L 32,17 L 24,17 A 5,5 0 0 0 19,22 L 19,31 L 13,31 L 13,22 A 5,5 0 0 0 8,17 L 0,17 Z"),
        Stroke(White, 1.2, "M 1,10.5 L 31,10.5", dashed: true),
        Stroke(RoadDark, 1.5, "M 0,17 L 8,17 A 5,5 0 0 1 13,22 L 13,31 M 32,17 L 24,17 A 5,5 0 0 0 19,22 L 19,31"));

    private static DrawingGroup JunctionIcon() => Group(
        Fill(Walk, "M 0,7 L 7,7 A 7,7 0 0 0 7,0 L 25,0 A 7,7 0 0 0 25,7 L 32,7 L 32,25 L 25,25 A 7,7 0 0 0 25,32 L 7,32 A 7,7 0 0 0 7,25 L 0,25 Z"),
        Fill(Road, "M 0,10 L 6,10 A 4,4 0 0 0 10,6 L 10,0 L 22,0 L 22,6 A 4,4 0 0 0 26,10 L 32,10 L 32,22 L 26,22 A 4,4 0 0 0 22,26 L 22,32 L 10,32 L 10,26 A 4,4 0 0 0 6,22 L 0,22 Z"),
        Stroke(RoadDark, 1.5, "M 0,10 L 6,10 A 4,4 0 0 0 10,6 L 10,0 M 22,0 L 22,6 A 4,4 0 0 0 26,10 L 32,10 M 32,22 L 26,22 A 4,4 0 0 0 22,26 L 22,32 M 10,32 L 10,26 A 4,4 0 0 0 6,22 L 0,22"),
        Stroke(White, 1.2, "M 0,16 L 8,16 M 24,16 L 32,16 M 16,0 L 16,8 M 16,24 L 16,32", dashed: true));

    private static DrawingGroup TurnLaneIcon() => Group(
        Fill(Road, "M 0,6 L 32,6 L 32,20 L 24,20 L 12,26 L 0,26 Z"),
        Fill(Green, "M 12,26 L 24,20 L 32,20 L 32,26 Z"),
        Stroke(RoadDark, 1.5, "M 0,26 L 12,26 L 24,20 L 32,20"),
        Stroke(White, 1.2, "M 0,13 L 32,13", dashed: true),
        Stroke(Orange, 2, "M 4,20 L 20,20 Q 26,20 26,14"),
        Fill(Orange, "M 23,15 L 26,10 L 29,15 Z"));

    private static DrawingGroup EventsIcon() => Group(
        Fill(Blue, Circle(6, 8, 2.5) + " " + Circle(6, 16, 2.5) + " " + Circle(6, 24, 2.5)),
        Stroke(Road, 2.5, "M 12,8 L 28,8 M 12,16 L 28,16 M 12,24 L 24,24"));

    // ---------------- помощники ----------------

    private static string Circle(double x, double y, double r) =>
        FormattableString.Invariant($"M {x - r},{y} A {r},{r} 0 1 1 {x + r},{y} A {r},{r} 0 1 1 {x - r},{y} Z");

    private static DrawingGroup Group(params Drawing[] parts)
    {
        var group = new DrawingGroup();

        // Прозрачная рамка 32×32 — чтобы масштаб не зависел от рисунка.
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 32, 32))));
        foreach (var part in parts)
        {
            group.Children.Add(part);
        }

        group.Freeze();
        return group;
    }

    private static Drawing Fill(Brush brush, string path) => new GeometryDrawing(brush, null, Geometry.Parse(path));

    private static Drawing Stroke(Brush brush, double width, string path, bool dashed = false)
    {
        var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
        if (dashed)
        {
            pen.DashStyle = new DashStyle(new double[] { 2, 1.5 }, 0);
        }

        return new GeometryDrawing(null, pen, Geometry.Parse(path));
    }

    private static Brush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
