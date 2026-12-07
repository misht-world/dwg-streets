using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using SimpleRoad.Core.Geometry;
using AcTolerance = Autodesk.AutoCAD.Geometry.Tolerance;

namespace SimpleRoad.Acad.Convert;

/// <summary>Преобразование геометрии AutoCAD ↔ Core. Вся математика — в Core, здесь только перекладка данных.</summary>
internal static class GeometryConvert
{
    private static readonly AcTolerance NormalTolerance = new(1e-9, 1e-9);

    public static Vec2 ToVec2(this Point2d p) => new(p.X, p.Y);

    public static Vec2 ToVec2(this Point3d p) => new(p.X, p.Y);

    public static Point3d ToPoint3d(this Vec2 v, double z = 0) => new(v.X, v.Y, z);

    /// <summary>
    /// Полилиния (LWPOLYLINE) → путь Core. Полилиния должна лежать в плоскости, параллельной XY МСК
    /// (нормаль +Z), тогда её координаты (ОСК) совпадают с X, Y мировой системы.
    /// </summary>
    public static Path2 ToPath2(Polyline polyline)
    {
        if (!polyline.Normal.IsEqualTo(Vector3d.ZAxis, NormalTolerance))
        {
            throw new GeometryException("Полилиния не лежит в плоскости XY МСК (нормаль не +Z). Используйте плоскую полилинию в МСК.");
        }

        var vertices = new List<Vec2>(polyline.NumberOfVertices);
        var bulges = new List<double>(polyline.NumberOfVertices);
        for (var i = 0; i < polyline.NumberOfVertices; i++)
        {
            vertices.Add(polyline.GetPoint2dAt(i).ToVec2());
            bulges.Add(polyline.GetBulgeAt(i));
        }

        return Path2.FromBulgeVertices(vertices, bulges, polyline.Closed);
    }

    /// <summary>
    /// Записывает путь Core в существующую полилинию (открытую на запись) вместо её вершин.
    /// Слой, цвет, отметка и прочие свойства сохраняются; ширины существующих вершин не трогаются.
    /// </summary>
    public static void WritePath(Polyline polyline, Path2 path)
    {
        var (vertices, bulges) = path.ToBulgeVertices();
        while (polyline.NumberOfVertices > vertices.Count)
        {
            polyline.RemoveVertexAt(polyline.NumberOfVertices - 1);
        }

        for (var i = 0; i < vertices.Count; i++)
        {
            var point = new Point2d(vertices[i].X, vertices[i].Y);
            if (i < polyline.NumberOfVertices)
            {
                polyline.SetPointAt(i, point);
                polyline.SetBulgeAt(i, bulges[i]);
            }
            else
            {
                polyline.AddVertexAt(i, point, bulges[i], 0, 0);
            }
        }

        polyline.Closed = false;
    }
}
