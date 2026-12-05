using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using DwgStreets.Acad.Convert;
using DwgStreets.Core.Geometry;

namespace DwgStreets.Acad.Display;

/// <summary>
/// Временная графика команды (не попадает в чертёж). Живёт до <see cref="Dispose"/> и переживает зум и регенерацию.
/// Размер маркеров задаётся от высоты текущего вида, чтобы они были видны при любом масштабе чертежа.
/// </summary>
internal sealed class TransientMarkers : IDisposable
{
    public const short Red = 1;
    public const short Yellow = 2;
    public const short Green = 3;
    public const short Cyan = 4;
    public const short Magenta = 6;

    private readonly List<Entity> _items = new();
    private readonly IntegerCollection _viewports = new();
    private readonly double _elevation;

    public TransientMarkers(Editor editor, double elevation)
    {
        _elevation = elevation;

        // Около 2% высоты экрана.
        Size = Math.Max(editor.GetCurrentView().Height * 0.02, 1e-3);
    }

    /// <summary>Базовый размер маркера в единицах чертежа.</summary>
    public double Size { get; }

    public void Line(Vec2 a, Vec2 b, short color) =>
        Add(new Line(a.ToPoint3d(_elevation), b.ToPoint3d(_elevation)) { ColorIndex = color });

    public void Circle(Vec2 center, double radius, short color) =>
        Add(new Circle(center.ToPoint3d(_elevation), Vector3d.ZAxis, radius) { ColorIndex = color });

    /// <summary>Крестик с кружком в точке.</summary>
    public void Point(Vec2 p, short color)
    {
        var s = Size / 2;
        Line(p + new Vec2(-s, -s), p + new Vec2(s, s), color);
        Line(p + new Vec2(-s, s), p + new Vec2(s, -s), color);
        Circle(p, s, color);
    }

    /// <summary>Стрелка от <paramref name="from"/> в направлении <paramref name="direction"/> длиной 3 размера.</summary>
    public void Arrow(Vec2 from, Vec2 direction, short color)
    {
        var d = direction.Normalized();
        var tip = from + (d * Size * 3);
        Line(from, tip, color);
        Line(tip, tip - (d * Size) + (d.PerpLeft * Size * 0.4), color);
        Line(tip, tip - (d * Size) - (d.PerpLeft * Size * 0.4), color);
    }

    public void Text(Vec2 at, string text, short color) =>
        Add(new DBText { Position = at.ToPoint3d(_elevation), TextString = text, Height = Size * 0.8, ColorIndex = color });

    /// <summary>Путь Core (отрезки и дуги).</summary>
    public void Path(Path2 path, short color)
    {
        foreach (var seg in path.Segments)
        {
            switch (seg)
            {
                case LineSeg line:
                    Line(line.Start, line.End, color);
                    break;
                case ArcSeg arc:
                    var start = arc.IsCcw ? arc.StartAngle : arc.EndAngle;
                    var end = start + Math.Abs(arc.Sweep);
                    Add(new Arc(arc.Center.ToPoint3d(_elevation), arc.Radius, start, end) { ColorIndex = color });
                    break;
            }
        }
    }

    /// <summary>Убрать всё нарисованное.</summary>
    public void Clear()
    {
        var tm = TransientManager.CurrentTransientManager;
        foreach (var item in _items)
        {
            tm.EraseTransient(item, _viewports);
            item.Dispose();
        }

        _items.Clear();
    }

    public void Dispose() => Clear();

    private void Add(Entity entity)
    {
        TransientManager.CurrentTransientManager.AddTransient(entity, TransientDrawingMode.DirectTopmost, 128, _viewports);
        _items.Add(entity);
    }
}
