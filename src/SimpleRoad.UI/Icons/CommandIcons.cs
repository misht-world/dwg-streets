using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SimpleRoad.UI.Icons;

/// <summary>
/// Значки команд для ленты AutoCAD: векторные рисунки 32×32, растеризуются в нужный размер.
/// Цвета подобраны так, чтобы читаться и на светлой, и на тёмной теме ленты.
/// </summary>
public static class CommandIcons
{
    private static readonly Brush Road = Frozen(new SolidColorBrush(Color.FromRgb(0x8E, 0x99, 0xA4)));
    private static readonly Brush RoadDark = Frozen(new SolidColorBrush(Color.FromRgb(0x5D, 0x6D, 0x7E)));
    private static readonly Brush RoadLight = Frozen(new SolidColorBrush(Color.FromRgb(0xB3, 0xB6, 0xBA)));
    private static readonly Brush Green = Frozen(new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50)));
    private static readonly Brush Walk = Frozen(new SolidColorBrush(Color.FromRgb(0xE6, 0xA5, 0x5C)));
    private static readonly Brush Blue = Frozen(new SolidColorBrush(Color.FromRgb(0x3D, 0x8B, 0xFD)));
    private static readonly Brush Red = Frozen(new SolidColorBrush(Color.FromRgb(0xE7, 0x4C, 0x3C)));
    private static readonly Brush Orange = Frozen(new SolidColorBrush(Color.FromRgb(0xF3, 0x9C, 0x12)));
    private static readonly Brush White = Brushes.White;

    private static readonly Dictionary<string, Func<DrawingGroup>> Drawings = new()
    {
        ["SR_STREET"] = RoadIcon,
        ["SR_PALETTE"] = PaletteIcon,
        ["SR_REBUILD"] = RebuildIcon,
        ["SR_AXES"] = AxesIcon,
        ["SR_ADD"] = AddIcon,
        ["SR_LANE"] = AddIcon,
        ["SR_STOP"] = StopIcon,
        ["SR_CROSSING"] = CrossingIcon,
        ["SR_ARROWS"] = ArrowsIcon,
        ["SR_DRIVEWAY"] = CrossIcon,
        ["SR_RADII"] = AxisIcon,
        ["SR_JUNCTION"] = JunctionIcon,
        ["SR_AUTOJUNCTION"] = AutoJunctionIcon,
        ["SR_CHECK"] = CheckIcon,
        ["SR_CHECKCLEAR"] = CheckClearIcon,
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

    private static DrawingGroup AxesIcon() => Group(
        Fill(Road, "M 0,12 L 32,12 L 32,20 L 0,20 Z"),
        Stroke(RoadDark, 1.5, "M 0,16 L 32,16"),
        Stroke(Blue, 1.5, "M 0,6 L 10,6 L 16,3 L 32,3 M 0,26 L 32,26", dashed: true));

    /// <summary>Въезд: от кромки вниз, закругления, тротуар через въезд пунктиром.</summary>
    private static DrawingGroup CrossIcon() => Group(
        Fill(Road, "M 0,6 L 32,6 L 32,14 L 0,14 Z"),
        Fill(Walk, "M 0,18 L 32,18 L 32,23 L 0,23 Z"),
        Fill(RoadLight, "M 6,14 Q 11,14 11,19 L 11,32 L 21,32 L 21,19 Q 21,14 26,14 Z"),
        Stroke(White, 1.2, "M 1,10 L 31,10", dashed: true),
        Stroke(RoadDark, 1.2, "M 0,14 L 32,14 M 6,14 Q 11,14 11,18 M 11,23 L 11,32 M 26,14 Q 21,14 21,18 M 21,23 L 21,32"),
        Stroke(Walk, 1.2, "M 11,18 L 21,18 M 11,23 L 21,23", dashed: true));

    private static DrawingGroup AddIcon() => Group(
        Fill(Walk, "M 0,24 L 32,24 L 32,28 L 0,28 Z"),
        Fill(Road, "M 0,10 L 32,10 L 32,18 L 0,18 Z"),
        Fill(RoadLight, "M 4,18 L 10,23 L 22,23 L 27,18 Z"),
        Stroke(RoadDark, 1.2, "M 0,18 L 4,18 L 10,23 L 22,23 L 27,18 L 32,18"),
        Stroke(White, 1.2, "M 1,14 L 31,14", dashed: true),
        Stroke(Blue, 2.5, "M 16,1 L 16,9 M 12,5 L 20,5"));

    private static DrawingGroup AxisIcon() => Group(
        Stroke(Red, 2, "M 3,26 L 12,26 A 10,10 0 0 0 20,22 L 29,6"),
        Fill(Blue, Circle(12, 26, 2.5) + " " + Circle(20.2, 21.8, 2.5)),
        Stroke(RoadDark, 1, "M 12,26 L 22,26 L 29,6", dashed: true));

    private static DrawingGroup JunctionIcon() => Group(
        Fill(Walk, "M 0,7 L 7,7 A 7,7 0 0 0 7,0 L 25,0 A 7,7 0 0 0 25,7 L 32,7 L 32,25 L 25,25 A 7,7 0 0 0 25,32 L 7,32 A 7,7 0 0 0 7,25 L 0,25 Z"),
        Fill(Road, "M 0,10 L 6,10 A 4,4 0 0 0 10,6 L 10,0 L 22,0 L 22,6 A 4,4 0 0 0 26,10 L 32,10 L 32,22 L 26,22 A 4,4 0 0 0 22,26 L 22,32 L 10,32 L 10,26 A 4,4 0 0 0 6,22 L 0,22 Z"),
        Stroke(RoadDark, 1.5, "M 0,10 L 6,10 A 4,4 0 0 0 10,6 L 10,0 M 22,0 L 22,6 A 4,4 0 0 0 26,10 L 32,10 M 32,22 L 26,22 A 4,4 0 0 0 22,26 L 22,32 M 10,32 L 10,26 A 4,4 0 0 0 6,22 L 0,22"),
        Stroke(White, 1.2, "M 0,16 L 8,16 M 24,16 L 32,16 M 16,0 L 16,8 M 16,24 L 16,32", dashed: true));

    /// <summary>Остановка: карман у кромки, площадка за ним, знак остановки.</summary>
    private static DrawingGroup StopIcon() => Group(
        Fill(Road, "M 0,4 L 32,4 L 32,14 L 0,14 Z"),
        Fill(RoadLight, "M 2,14 L 8,19 L 24,19 L 30,14 Z"),
        Fill(Walk, "M 0,24 L 32,24 L 32,28 L 0,28 Z"),
        Fill(Blue, "M 8,19 L 24,19 L 24,23 L 8,23 Z"),
        Stroke(RoadDark, 1.2, "M 0,14 L 2,14 L 8,19 L 24,19 L 30,14 L 32,14"),
        Stroke(White, 1.2, "M 1,9 L 31,9", dashed: true),
        Fill(Orange, Circle(16, 9, 4)),
        Fill(White, "M 14.5,6.5 L 17.5,6.5 L 17.5,11.5 L 14.5,11.5 Z"));

    /// <summary>Переход: зебра поперёк проезжей части, тротуары по краям.</summary>
    private static DrawingGroup CrossingIcon() => Group(
        Fill(Walk, "M 0,3 L 32,3 L 32,7 L 0,7 Z M 0,25 L 32,25 L 32,29 L 0,29 Z"),
        Fill(Road, "M 0,7 L 32,7 L 32,25 L 0,25 Z"),
        Fill(White, "M 10,9 L 22,9 L 22,11 L 10,11 Z M 10,13 L 22,13 L 22,15 L 10,15 Z M 10,17 L 22,17 L 22,19 L 10,19 Z M 10,21 L 22,21 L 22,23 L 10,23 Z"),
        Stroke(RoadDark, 1.2, "M 0,7 L 32,7 M 0,25 L 32,25"));

    /// <summary>Стрелки манёвров: прямо и направо на полосе.</summary>
    private static DrawingGroup ArrowsIcon() => Group(
        Fill(Road, "M 0,2 L 32,2 L 32,30 L 0,30 Z"),
        Stroke(White, 1.2, "M 16,2 L 16,30", dashed: true),
        Stroke(White, 2, "M 8,28 L 8,10 M 24,28 L 24,16 Q 24,12 28,12"),
        Fill(White, "M 4,11 L 8,4 L 12,11 Z M 27,8 L 31,12 L 27,16 Z"));

    /// <summary>Автоматические перекрёстки: узел и искра.</summary>
    private static DrawingGroup AutoJunctionIcon() => Group(
        Fill(Road, "M 0,10 L 10,10 L 10,0 L 22,0 L 22,10 L 32,10 L 32,22 L 22,22 L 22,32 L 10,32 L 10,22 L 0,22 Z"),
        Stroke(White, 1.2, "M 0,16 L 8,16 M 24,16 L 32,16 M 16,0 L 16,8 M 16,24 L 16,32", dashed: true),
        Fill(Orange, Circle(23, 23, 8)),
        Fill(White, "M 24,16.5 L 19,24 L 23,24 L 22,29.5 L 27,22 L 23,22 Z"));

    /// <summary>Проверить: галочка в круге.</summary>
    private static DrawingGroup CheckIcon() => Group(
        Fill(Green, Circle(16, 16, 13)),
        Stroke(White, 3.5, "M 9,16.5 L 14,21.5 L 23.5,11"));

    /// <summary>Скрыть маркеры: маркер «!» перечёркнут.</summary>
    private static DrawingGroup CheckClearIcon() => Group(
        Stroke(Orange, 2.5, Circle(16, 16, 11)),
        Fill(Orange, "M 14.5,9 L 17.5,9 L 17,19 L 15,19 Z " + Circle(16, 22.5, 1.7)),
        Stroke(Red, 3, "M 5,27 L 27,5"));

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
